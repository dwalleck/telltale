using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Telltale.Collectors.Http;
using Telltale.Collectors.Jira;
using Telltale.Collectors.PullRequests;
using Telltale.Core;
using Telltale.Core.Configuration;
using Telltale.Core.Evidence;
using Telltale.Core.Identity;
using Telltale.Core.Storage;

namespace Telltale.Collectors.Ado;

/// <summary>
/// Reads the pull requests of the configured Azure DevOps repositories and their threads over the Git REST
/// API, read-only. Only selected fields are kept (ADR-0002): when a pull request was opened and closed and
/// whether it was completed, and for each vote and each text comment on a file its time, what it said (a vote
/// in favour or against, a comment) and what kind of actor it came from. The author's identity ID is hashed
/// before anything leaves this class (ADR-0003), and a reviewer's identity never leaves it at all: an event is
/// classified here, by the configured automation identities as they are at this sync. No comment text, file
/// path, title or branch name is kept.
/// <para>
/// With the first-commit evidence turned on it also looks at each pull request's source branch name and title
/// for issue keys, in memory, and keeps only the keys found, each with where it was found (owner decision
/// D119); and of every pull request it collects, whether or not anything names an issue for it, it reads
/// the commit history and keeps each commit's SHA and author time, nothing of who wrote or committed it and
/// no comment (D120, D122): a commit Jira lists for an issue is looked for in every history the store holds.
/// With the evidence off neither is done, and nothing more is asked of Azure DevOps than without it.
/// </para>
/// </summary>
public sealed class AdoCollector : IPullRequestCollector
{
    // The one version asked for, of every request. Azure DevOps Services has it, and Azure DevOps Server from
    // release 2022.1 on; an older Server refuses it. The README says so beside ado.apiUrl: there is no setting.
    private const string ApiVersion = "api-version=7.1";

    // How many pull requests one request of the list asks for. The list is asked again from where the last
    // answer ended, by the number of rows that came, so a host that gives fewer per answer is still read whole.
    private const int PageSize = 100;

    // How many commits one request of a pull request's commits asks for ($top). The vendor's documents give
    // neither the number the host gives when none is asked for nor the most it gives. An answer of this many
    // with no continuation token cannot be shown to be the end of the list (owner decision D126).
    private const int CommitsPerAnswer = 100;

    // The most answers read of one list: far more than a repository's pull requests or a pull request's threads.
    private const int MaxPagesPerList = 10_000;

    // The list is paged by position, so a pull request opened while it is read moves every later one down a
    // row and the next answer starts with a row already seen. A few answers of nothing but such rows can
    // happen; more of them in a row is a list that is not moving on.
    private const int MaxRepeatedPagesInARow = 3;

    // How many pull requests one after another may fail to give their threads, or their commits, before the
    // read of the host is given up as failed: the third such failure in a row stops it. What was read before
    // that is kept when some pull request was read whole by then (see FetchAsync).
    private const int MaxUnreadHistoriesInARow = 3;

    private readonly HttpMessageHandler _handler;
    private readonly AdoSettings _settings;
    private readonly string _token;
    private readonly string _salt;
    private readonly TimeProvider _clock;
    private readonly TextWriter _notices;
    private readonly IssueKeyMatcher? _issueKeys;

    /// <param name="handler">Carries every call: in production the one that uses the system proxy and certificate store.</param>
    /// <param name="token">The personal access token, from the secret store.</param>
    /// <param name="salt">The salt authors are hashed with.</param>
    /// <param name="clock">Times the waits before a failed request is sent again (see <see cref="HostClient"/>).</param>
    /// <param name="notices">Where each such wait is announced: standard error.</param>
    /// <param name="issueKeys">Finds the issue keys of the configured projects in a branch name or a title; null while the first-commit evidence is off, and then neither is looked at and no commit is asked for.</param>
    public AdoCollector(HttpMessageHandler handler, AdoSettings settings, string token, string salt, TimeProvider clock, TextWriter notices, IssueKeyMatcher? issueKeys = null)
    {
        _issueKeys = issueKeys;
        _handler = handler;
        _settings = settings;
        _token = token;
        _salt = salt;
        _clock = clock;
        _notices = notices;
    }

    public string Host => PullRequestHosts.Ado;

    public PullRequestSource Source => _settings.Source;

    public async Task<PullRequestBatch> FetchAsync(RawData stored, bool everything, CancellationToken cancellationToken)
    {
        // A personal access token is sent as the password of basic authentication, with no user name.
        using var ado = new HostClient(
            _handler, "Azure DevOps", _settings.OrganizationUrl,
            new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($":{_token}"))), _clock, _notices);

        var known = stored.PullRequests.Where(pullRequest => pullRequest.Host == Host).ToDictionary(pullRequest => (pullRequest.Repository, pullRequest.Number));

        // What the store holds of the first-commit evidence of the host's pull requests: the keys found for
        // each, and the commits of those whose history was read. A pull request is written with both, so one
        // written again without its commits being asked for is given the stored ones back.
        var keysKnown = stored.PullRequestIssueKeys.Where(found => found.Host == Host).ToLookup(found => (found.Repository, found.Number));
        var commitsKnown = stored.PullRequestCommits.Where(commit => commit.Host == Host).ToLookup(commit => (commit.Repository, commit.Number));

        var rows = new List<RawPullRequest>();
        var events = new List<RawPullRequestEvent>();
        var keys = new List<RawPullRequestIssueKey>();
        var commits = new List<RawPullRequestCommit>();
        // threadsReadOf and commitsReadOf: of how many of the pull requests this read stores the threads,
        // and the commit history, were read in it. A read that stops says both, each for itself: the commits
        // of a pull request can be read in a read that does not ask for its threads, which an earlier read
        // stored. A pull request the read stops at and leaves out is in neither, whatever was read of it.
        var (unreadInARow, commitsAmongThem, threadsReadOf, commitsReadOf) = (0, false, 0, 0);
        var storedWithoutThreads = new List<string>();

        // Whether the last read of the host that ended looked at branch names and titles for issue keys.
        var keysReadBefore = stored.PullRequestHosts.Any(host => host.Host == Host && host.IssueKeysRead);

        // The threads are read one pull request at a time, and a pull request counts as read only with all of
        // them. When the read stops after the threads of some pull requests were read, what was read by then
        // is given to be stored with the failure, as on GitHub: a first read of a large repository would
        // otherwise start from nothing every time it stopped late. Three things stop a read that way: the
        // third pull request in a row whose threads cannot be read, a client that gave up on a thread
        // request, and the list of a later repository that cannot be read. The pull requests not reached are
        // left out, row and all, so the next read finds them new or changed and asks for them; those stored
        // closed with their threads cost it no request. The host is recorded as failed then, never as read.
        // A read that stops before the threads of any pull request were read gives nothing: it fails as it is.
        // With the first-commit evidence on, the same holds of the commits that are asked for with the
        // threads: a pull request counts as read whole only with everything that was asked of it.
        var readWhole = 0;

        // The pull requests whose commits were refused in this read for the first time, each as it is
        // written: ones the store already holds and ones new to it alike. When the read stops after three
        // failures in a row before any pull request was read whole, these are stored all the same, with what
        // was read of them, and nothing else of the read is (owner decisions D134 and D148): the next read
        // then finds them failed before, which does not count toward the three in a row, so repeated syncs
        // get past pull requests whose commits cannot be read. Over a filled store, or at a first read, they
        // would otherwise stop every read at the same place and store nothing of the host, its PR timing
        // included, since the oldest pull requests come first. A pull request whose threads alone were
        // refused is not among them: the evidence must not change what a read without it stores.
        var withCommitsRefused = new List<(RawPullRequest Row, IReadOnlyList<RawPullRequestEvent> Events, IReadOnlyList<RawPullRequestIssueKey> Keys, IReadOnlyList<string> Said)>();

        // What a read that stops hands over. Without onlyRefused it is everything written so far, which takes a
        // pull request read whole; with it, the pull requests of withCommitsRefused alone.
        async Task<PullRequestReadStoppedException> StoppedAsync(UserFacingException failure, bool onlyRefused = false)
        {
            // The pull requests stored without their threads, or their commits, are stored by a read that
            // stops, too: of those that are stored, and of no other, that is said.
            await SayAsync(onlyRefused ? withCommitsRefused.SelectMany(refused => refused.Said) : storedWithoutThreads);
            var refused = withCommitsRefused.Count;
            var kept = onlyRefused
                ? "No pull request was read whole before that. "
                    + (refused == 1
                        ? "1 pull request whose commits could not be read is stored with what was read of it and without them, so that the next sync does not stop at it again; "
                        : $"{refused.ToString(CultureInfo.InvariantCulture)} pull requests whose commits could not be read are stored with what was read of them and without those, so that the next sync does not stop at them again; ")
                    + "nothing else of this read is stored. "
                : $"The {ReadBeforeThat(threadsReadOf, commitsReadOf)} read before that and are stored, and the next sync reads the rest. ";

            // The failure's own words may end by saying nothing was stored, which is not true of this read.
            // What the store recorded of the host stays as it was, as after any failed read: the start date
            // its pull requests were collected under and the repositories the last read that ended went
            // through. The source is recorded by what writes the batch (PullRequestCollection).
            return new PullRequestReadStoppedException(
                $"{failure.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal)} {kept}"
                + "Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.",
                new PullRequestBatch(
                    onlyRefused ? [.. withCommitsRefused.Select(refused => refused.Row)] : rows,
                    onlyRefused ? [.. withCommitsRefused.SelectMany(refused => refused.Events)] : events,
                    new RawPullRequestHost(Host, PullRequestHostStates.Failed, PullRequestRosterStates.NotRead)
                    {
                        CollectFrom = PullRequestCollection.CollectedFrom(stored, Host),
                        Repositories = PullRequestCollection.RepositoriesRead(stored, Host),

                        // A read that stops does not say that every branch name and title was looked at: it
                        // keeps what the store said of that, and only while the evidence is on.
                        IssueKeysRead = _issueKeys is not null && keysReadBefore,
                    },
                    IdentityHash.SaltFingerprint(_salt),
                    _clock.GetUtcNow())
                {
                    // A pull request whose commits were refused is written with none.
                    IssueKeys = onlyRefused ? [.. withCommitsRefused.SelectMany(refused => refused.Keys)] : keys,
                    Commits = onlyRefused ? [] : commits,
                },
                failure);
        }

        // The read stops after three failures in a row. What was read whole before that is kept, as when a
        // client gives up; when nothing was, the pull requests whose commits were refused are still written,
        // held or new (D134, D148); and with neither, the read fails as it is and stores nothing.
        async Task<UserFacingException> ThirdInARowAsync(UserFacingException failure) =>
            readWhole > 0 ? await StoppedAsync(failure)
            : withCommitsRefused.Count > 0 ? await StoppedAsync(failure, onlyRefused: true)
            : failure;

        foreach (var repository in _settings.Repositories)
        {
            // Every state: an old pull request can be reviewed, completed or reactivated at any time. The list
            // does not say when a pull request last changed and cannot be asked for the most recently changed
            // first, so it is read whole at every sync, a backfill or not.
            var listed = new Dictionary<long, (RawPullRequest Row, string? AuthorId, IReadOnlyList<RawPullRequestIssueKey> Keys)>();
            try
            {
                await ForEachPullRequestAsync(ado, repository, pullRequest =>
                {
                    var (read, authorId) = Read(repository, pullRequest);
                    return listed.TryAdd(read.Number, (read, authorId, KeysOf(read, pullRequest)));
                }, cancellationToken);
            }
            catch (UserFacingException failure) when (readWhole > 0)
            {
                throw await StoppedAsync(failure);
            }

            foreach (var (listedRow, authorId, itsKeys) in listed.Values.OrderBy(pullRequest => pullRequest.Row.Number))
            {
                var row = listedRow;

                // Out of what is collected: closed before the start date, and not in the store. An open one
                // cannot be shown to have been without activity since then, and is collected. The date says
                // only what is brought into the store: a pull request that is in it is compared and written
                // like any other, whatever the date, because derive counts every stored pull request. One
                // stored as open that closed before a start date moved forward since would otherwise be
                // counted as still waiting for good, and one stored without its threads never asked for again.
                known.TryGetValue((row.Repository, row.Number), out var before);
                if (before is null && row.Closed < _settings.CollectFrom)
                {
                    continue;
                }

                // The threads are asked for when something may have happened that the store does not hold: the
                // pull request is new to the store, its closing or completion differs, or it is open, since
                // nothing in the list says whether an open pull request changed. A closed one that is stored
                // as closed was read after it closed, since a batch is written whole or not at all: what comes
                // after the closing ends no wait, and it costs no request again. The exception is a row that says its
                // threads were not read: they are asked for until they are.
                var readThreads = before is null || before.Merged != row.Merged || before.Closed != row.Closed || row.Closed is null
                    || before.History != PullRequestHistoryStates.Read;

                // The first-commit evidence, only while it is on. Whether the commit history of this pull
                // request is wanted is said here and nowhere else: it is wanted of every collected pull
                // request, whether or not anything names an issue for it (owner decision D122), since a
                // commit Jira lists for an issue is looked for in every history the store holds. A wanted
                // history is asked for by the rule for threads: when the
                // pull request is new to the store, its closing or completion differs, or it is open, since
                // nothing in the list says whether an open pull request got a commit, so the commits of an
                // open one are asked for at every sync (owner decisions D135 and D143: of every open pull
                // request, with or without a key); and when the store does not
                // hold the history. A closed one stored as truncated is not asked for again for that
                // alone: the host would give the same list.
                var historyWanted = _issueKeys is not null;
                var readCommits = historyWanted
                    && (before is null || before.Merged != row.Merged || before.Closed != row.Closed || row.Closed is null
                        || before.Commits is not (PullRequestCommitStates.Read or PullRequestCommitStates.Truncated));

                // Until its commits are read the row says they are not: only a history that is still wanted
                // and is not asked for again keeps the state the store has.
                row = row with { Commits = historyWanted && !readCommits ? before!.Commits : PullRequestCommitStates.NotRead };
                if (!readThreads && !readCommits && before == row && keysKnown[(row.Repository, row.Number)].ToHashSet().SetEquals(itsKeys))
                {
                    continue;
                }

                // The commits a pull request is written with when they are not asked for now: those the
                // store holds, since a pull request's stored commits are replaced by what it is written with.
                var storedCommits = row.Commits is PullRequestCommitStates.Read or PullRequestCommitStates.Truncated ? commitsKnown[(row.Repository, row.Number)] : [];
                if (!readThreads && !readCommits)
                {
                    rows.Add(row);
                    keys.AddRange(itsKeys);
                    commits.AddRange(storedCommits);
                    continue;
                }

                // One pull request whose threads cannot be read, or cannot be read to their end or understood,
                // does not stop the others from being read: its row says so, none of its threads is stored
                // from this read, and no wait that rests on them is stated until a sync reads them. A few such
                // pull requests one after another is the host failing, not a pull request: that stops the read.
                // One that the store already holds as not read for this reason is not counted among them: it
                // failed at an earlier sync too, so its failing again says nothing new about the host, and a
                // few such pull requests would otherwise fail every later read of the host, where those
                // between them are closed and no longer asked for.
                //
                // Only a failure that is about the pull request counts here: Azure DevOps refused its threads
                // (403, 404), or they could not be understood or read to an end. A client that gave up
                // (HostGaveUpException: retries used up, the time allowed for failures spent, a throttle, the
                // proxy, a token the host does not take) is never about one pull request, and stops the read
                // at once, as on GitHub. Passed over, a host that has stopped answering would be asked once
                // more for every pull request left, each request waiting out its timeout, long past the time
                // a command may spend on failures, and the host would then be recorded as read.
                //
                // The commit history is read with the threads, under the same rules (owner decision D127): a
                // pull request counts as read only with everything that was asked of it, one whose commits
                // Azure DevOps refuses or gives in a shape the tool does not know is stored without them
                // (PullRequestCommitStates.Failed), keeps the threads that were read, and has its commits
                // asked for again at every sync; and such a failure counts toward the failures in a row that
                // stop the read. Neither read waits for the other: a pull request whose threads cannot be
                // read still has its commits asked for, and one whose commits cannot be read keeps its threads.
                var itsEvents = new List<RawPullRequestEvent>();
                var itsCommits = new List<RawPullRequestCommit>(readCommits ? [] : storedCommits);

                // What is said of this pull request once it is stored. A read that stops at one of its
                // requests leaves it out, row and all, and then says none of it.
                var storedWithout = new List<string>();

                // What became of this pull request's requests: whether one failed that had not failed at the
                // last read (which is what counts toward the failures in a row, once for a pull request),
                // whether any failed at all, and whether Azure DevOps answered one.
                var (newFailure, failed, answered) = (false, false, false);
                var (threadsRead, commitsRead) = (false, false);
                try
                {
                    if (readThreads)
                    {
                        var failedBefore = before?.History == PullRequestHistoryStates.Failed;
                        try
                        {
                            await ForEachThreadAsync(ado, repository, row.Number, thread => itsEvents.AddRange(ReadThread(row, authorId, thread)), cancellationToken);
                            (answered, threadsRead) = (true, true);
                        }
                        catch (UserFacingException exception) when (exception is not HostGaveUpException)
                        {
                            if (!failedBefore && ++unreadInARow >= MaxUnreadHistoriesInARow)
                            {
                                // The third pull request in a row, which the failure's own words do not say.
                                throw await ThirdInARowAsync(new UserFacingException($"{exception.Message} It was the third pull request in a row whose {(commitsAmongThem ? "threads or commits" : "threads")} could not be read, so the read was stopped.", exception));
                            }

                            // Threads read in part are not this pull request's threads: none of this read is stored.
                            (newFailure, failed) = (!failedBefore, true);
                            itsEvents.Clear();
                            row = row with { History = PullRequestHistoryStates.Failed };

                            // The failure's own words end by saying nothing was stored, which is true of a read that
                            // stops there and not of this one: the pull request is stored, without its threads. That
                            // is said only once the read has ended or stopped, since a failure that stops it before
                            // the threads of any pull request were read leaves this pull request out as well.
                            storedWithout.Add(
                                $"Azure DevOps: the threads of a pull request could not be read ({exception.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal)}). "
                                + "It is stored without them and counted as a pull request whose history was not read; its threads are asked for again at the next sync.");
                        }
                    }

                    // The commits do not wait for the threads: a pull request whose threads Azure DevOps
                    // refuses at every sync would otherwise never have its commits asked for, and its issue
                    // never a first commit time. A client that gave up above has left the loop and asks for nothing more.
                    if (readCommits)
                    {
                        var failedBefore = before?.Commits == PullRequestCommitStates.Failed;
                        try
                        {
                            var (listedCommits, state) = await CommitsAsync(ado, repository, row, cancellationToken);
                            itsCommits.AddRange(listedCommits);
                            row = row with { Commits = state };
                            (answered, commitsRead) = (true, true);
                        }
                        catch (UserFacingException exception) when (exception is not HostGaveUpException)
                        {
                            // The commits the store held of it are not kept either (owner decision D132): after
                            // a change nothing says the stored history is still the pull request's.
                            row = row with { Commits = PullRequestCommitStates.Failed };
                            storedWithout.Add(
                                $"Azure DevOps: the commits of a pull request could not be read ({exception.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal)}). "
                                + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.");

                            // One refused for the first time, held or new, is written as failed also by a read
                            // that stops after three failures in a row (D134, D148).
                            if (!failedBefore)
                            {
                                withCommitsRefused.Add((row, [.. itsEvents], itsKeys, [.. storedWithout]));
                            }

                            // A pull request counts once among the failures in a row, whatever of it failed.
                            if (!failedBefore && !newFailure)
                            {
                                commitsAmongThem = true;
                                if (++unreadInARow >= MaxUnreadHistoriesInARow)
                                {
                                    // The read stops at this pull request. It is among what such a read
                                    // writes, held or new (D134, D148), so it is stored, as failed, before the stop.
                                    Store();

                                    throw await ThirdInARowAsync(new UserFacingException($"{exception.Message} It was the third pull request in a row whose threads or commits could not be read, so the read was stopped.", exception));
                                }
                            }

                            (newFailure, failed) = (newFailure || !failedBefore, true);
                        }
                    }
                }
                catch (HostGaveUpException failure) when (readWhole > 0)
                {
                    // The read stops here: the client gave up. What was read whole before it is kept. (The
                    // third failure in a row has said what it keeps where it was thrown.)
                    throw await StoppedAsync(failure);
                }

                // The pull request is stored with what was read of it: the threads when they were read, the
                // commits when they were, and a row that says what was not.
                void Store()
                {
                    rows.Add(row);
                    events.AddRange(itsEvents);
                    keys.AddRange(itsKeys);
                    commits.AddRange(itsCommits);
                    storedWithoutThreads.AddRange(storedWithout);
                    (threadsReadOf, commitsReadOf) = (threadsReadOf + (threadsRead ? 1 : 0), commitsReadOf + (commitsRead ? 1 : 0));
                }

                Store();

                // The failures in a row are ended by a pull request Azure DevOps answered for without a new
                // failure: one read whole, and also one of which something failed as it did at the last
                // read while something else was read. One that only failed as before, with no answer, says
                // nothing new about the host either way: it neither counts nor ends them.
                if (!newFailure && answered)
                {
                    (unreadInARow, commitsAmongThem) = (0, false);
                }

                readWhole += failed ? 0 : 1;
            }
        }

        await SayAsync(storedWithoutThreads);

        // The list is read whole at every read, so what the store holds afterwards is everything from the
        // configured start date on: that date is recorded with it, for derive to mark the sprints before it.
        return new PullRequestBatch(
            rows,
            events,
            new RawPullRequestHost(Host, PullRequestHostStates.Read, PullRequestRosterStates.NotConfigured) { CollectFrom = _settings.CollectFrom, Repositories = [.. _settings.Repositories.Select(repository => repository.Key)], IssueKeysRead = _issueKeys is not null },
            IdentityHash.SaltFingerprint(_salt),
            _clock.GetUtcNow())
        { IssueKeys = keys, Commits = commits };
    }

    /// <summary>
    /// The issue keys found for one pull request of the list, each with where it was found; none while the
    /// first-commit evidence is off. The source branch (<c>sourceRefName</c>, the ref the branch is) and the
    /// title are read here, in memory, and only the keys found in them leave this method (owner decision
    /// D119). A key found in both is kept once for each: whether the keys of a pull request agree is derive's
    /// to say, over every route together.
    /// <para>
    /// An entry that has no title or no source branch, or has one that is not text, gives no key by that
    /// route and is read like any other. The vendor's documents do not say that every entry has both, and
    /// the list is read without either while the evidence is off: the evidence must not fail a read that
    /// does not fail without it.
    /// </para>
    /// </summary>
    private IReadOnlyList<RawPullRequestIssueKey> KeysOf(RawPullRequest row, JsonElement pullRequest)
    {
        if (_issueKeys is null)
        {
            return [];
        }

        IEnumerable<RawPullRequestIssueKey> FoundIn(string member, string route) =>
            JiraJson.Optional(pullRequest, member) is { ValueKind: JsonValueKind.String } text
                ? _issueKeys.FoundIn(text.GetString()!).Select(key => new RawPullRequestIssueKey(Host, row.Repository, row.Number, route, key))
                : [];
        return [.. FoundIn("sourceRefName", IssueKeyRoutes.Branch), .. FoundIn("title", IssueKeyRoutes.Title)];
    }

    /// <summary>
    /// The commits Azure DevOps lists for a pull request, and what the list is: read, or truncated when its
    /// last answer is as long as an answer was asked to be and carries no continuation token, so that it
    /// cannot be shown to be the end (owner decision D126; the vendor's documents do not say what the host
    /// does with more commits than one answer holds). Of a commit only its ID (the SHA) and its author
    /// date are read (<c>author.date</c>, when the change was written): not the committer date, which a
    /// rebase moves, not a name or an address, and not the comment (owner decision D120). A commit the host
    /// gives without an author date is kept without one.
    /// </summary>
    private async Task<(IReadOnlyList<RawPullRequestCommit> Commits, string State)> CommitsAsync(HostClient ado, AdoRepository repository, RawPullRequest row, CancellationToken cancellationToken)
    {
        var commits = new List<RawPullRequestCommit>();
        var inTheLastAnswer = await ForEachContinuedAsync(
            ado,
            $"{repository.ApiPath}/pullRequests/{row.Number.ToString(CultureInfo.InvariantCulture)}/commits?$top={CommitsPerAnswer}&{ApiVersion}",
            "pull request commits",
            commit =>
            {
                // A SHA is stored as it is, so nothing but hexadecimal digits may travel in it.
                var sha = JiraJson.Text(commit, "commitId");
                if (sha.Length == 0 || !sha.All(char.IsAsciiHexDigit))
                {
                    throw new FormatException("The commit ID is not hexadecimal digits.");
                }

                var authored = JiraJson.Optional(commit, "author") is { } author && JiraJson.Optional(author, "date") is { } date
                    ? StoredTime.AsStored(JiraTime.Parse(date))
                    : (DateTimeOffset?)null;
                commits.Add(new RawPullRequestCommit(Host, row.Repository, row.Number, sha.ToLowerInvariant(), authored));
            },
            cancellationToken);
        return (commits, inTheLastAnswer >= CommitsPerAnswer ? PullRequestCommitStates.Truncated : PullRequestCommitStates.Read);
    }

    /// <summary>
    /// What a read that stops had read by then, as the subject of its sentence: the threads of so many pull
    /// requests, the commits of so many, or both, each counted for itself. A pull request whose commits
    /// alone were asked for is not said to have had its threads read. At least one of the two is not 0
    /// wherever this is said: the read had read a pull request whole.
    /// </summary>
    private static string ReadBeforeThat(int threadsReadOf, int commitsReadOf)
    {
        static string Counted(int pullRequests) => pullRequests == 1 ? "1 pull request" : $"{pullRequests.ToString(CultureInfo.InvariantCulture)} pull requests";
        return (threadsReadOf, commitsReadOf) switch
        {
            ( > 0, > 0) => $"threads of {Counted(threadsReadOf)} and the commits of {Counted(commitsReadOf)} were",
            (_, > 0) => $"commits of {Counted(commitsReadOf)} were",
            _ => $"threads of {Counted(threadsReadOf)} were",
        };
    }

    private async Task SayAsync(IEnumerable<string> notices)
    {
        foreach (var notice in notices)
        {
            await _notices.WriteLineAsync(notice);
        }
    }

    /// <summary>The kept fields of one pull request of the list, and its author's identity ID, which is used to classify its events and goes no further.</summary>
    private (RawPullRequest Row, string? AuthorId) Read(AdoRepository repository, JsonElement pullRequest)
    {
        var authorId = IdentityOf(JiraJson.Optional(pullRequest, "createdBy"));
        var status = JiraJson.Text(pullRequest, "status");

        // The closing time is taken only from a pull request that says it is closed: completed or abandoned.
        // One of those without a closing time is an answer in a shape the tool does not know.
        // Times are cut to what the store keeps (StoredTime): Azure DevOps gives seven digits of a second, and a
        // row is compared with the stored one to tell whether anything changed.
        DateTimeOffset? closed = status == "active" ? null
            : (status is "completed" or "abandoned") ? StoredTime.AsStored(JiraTime.Parse(pullRequest.GetProperty("closedDate")))
            : JiraJson.Optional(pullRequest, "closedDate") is { } closedDate ? StoredTime.AsStored(JiraTime.Parse(closedDate))
            : null;
        return (new RawPullRequest
        {
            Host = Host,
            Repository = repository.Key,
            Number = pullRequest.GetProperty("pullRequestId").GetInt64(),

            // creationDate is the first opening: it does not move when a draft is published or a pull request is reactivated.
            Opened = StoredTime.AsStored(JiraTime.Parse(pullRequest.GetProperty("creationDate"))),

            // Only completion is a merge: an abandoned pull request has a closing time too, and no merge time.
            Merged = status == "completed" ? closed : null,
            Closed = closed,

            // Azure DevOps's list does not say when a pull request last changed.
            Updated = null,
            AuthorHash = authorId is null ? null : IdentityHash.Of($"{PullRequestHosts.Ado}:{authorId}", _salt),
        }, authorId);
    }

    /// <summary>
    /// The events of one thread, classified. A thread that records a vote gives one event, unless the vote is a
    /// reset to no vote; a thread on a file gives one for each of its text comments; any other thread (general
    /// conversation, the host's own notes on pushes and policies) gives none. Nothing of an actor is kept but
    /// the class, and nothing of a comment but its time.
    /// </summary>
    private IEnumerable<RawPullRequestEvent> ReadThread(RawPullRequest pullRequest, string? authorId, JsonElement thread)
    {
        if (IsDeleted(thread))
        {
            yield break;
        }

        var threadId = thread.GetProperty("id").GetInt64().ToString(CultureInfo.InvariantCulture);
        var properties = JiraJson.Optional(thread, "properties");
        if (properties is { } recorded && PropertyText(recorded, "CodeReviewThreadType") == "VoteUpdate")
        {
            // The vote's value is the thread's own. Zero is a reset to no vote, which is no review. A value
            // that cannot be read is kept as unknown: it could have been a vote.
            int? vote = int.TryParse(PropertyText(recorded, "CodeReviewVoteResult"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;
            if (vote == 0)
            {
                yield break;
            }

            // Who voted is the identity the thread names as the voter, never the author of the thread's
            // comment: that is whoever, or whatever, wrote the system note. A voter the thread does not name
            // is not guessed at.
            var voterId = PropertyText(recorded, "CodeReviewVotedByIdentity") is { } key && JiraJson.Optional(thread, "identities") is { } identities
                ? IdentityOf(JiraJson.Optional(identities, key))
                : null;
            yield return Event(
                pullRequest, PullRequestEventKinds.Vote, threadId,
                vote switch { > 0 => PullRequestEventOutcomes.Approved, < 0 => PullRequestEventOutcomes.ChangesRequested, _ => PullRequestEventOutcomes.Unknown },
                ActorOf(voterId, authorId),
                JiraTime.Parse(thread.GetProperty("publishedDate")));
            yield break;
        }

        // A thread on a file names the file; one on the pull request as a whole has no such context.
        if (JiraJson.Optional(thread, "threadContext") is not { } context || JiraJson.Optional(context, "filePath") is null)
        {
            yield break;
        }

        foreach (var comment in thread.GetProperty("comments").EnumerateArray())
        {
            // Text comments only: the host's own notes in a thread are of another type. A deleted comment no
            // longer says what it was, and is passed over.
            if (IsDeleted(comment) || JiraJson.Optional(comment, "commentType")?.GetString() != "text")
            {
                continue;
            }

            yield return Event(
                pullRequest, PullRequestEventKinds.FileComment,
                $"{threadId}:{comment.GetProperty("id").GetInt64().ToString(CultureInfo.InvariantCulture)}",
                PullRequestEventOutcomes.Commented,
                ActorOf(IdentityOf(JiraJson.Optional(comment, "author")), authorId),
                JiraTime.Parse(comment.GetProperty("publishedDate")));
        }
    }

    private static RawPullRequestEvent Event(RawPullRequest pullRequest, string kind, string eventId, string outcome, string actor, DateTimeOffset at) => new()
    {
        Host = pullRequest.Host,
        Repository = pullRequest.Repository,
        Number = pullRequest.Number,
        Kind = kind,
        EventId = eventId,
        Outcome = outcome,
        Actor = actor,
        At = at,
    };

    /// <summary>
    /// What kind of actor an identity is. Azure DevOps does not mark automation, so only the configured
    /// identities are automation, and any other identity that is not the author is taken for a person. There
    /// is no Ops group here.
    /// </summary>
    private string ActorOf(string? identityId, string? authorId) =>
        identityId is null ? PullRequestEventActors.Unknown
        : identityId == authorId ? PullRequestEventActors.Author
        : _settings.AutomationIdentities.Contains(identityId) ? PullRequestEventActors.Automation
        : PullRequestEventActors.Human;

    /// <summary>An identity's ID in the form IDs are compared in, or null when there is no identity or its ID is not one.</summary>
    private static string? IdentityOf(JsonElement? identity) =>
        identity is { ValueKind: JsonValueKind.Object } named && JiraJson.Optional(named, "id") is { ValueKind: JsonValueKind.String } id
            ? AdoSettings.IdentityId(id.GetString())
            : null;

    private static bool IsDeleted(JsonElement item) => JiraJson.Optional(item, "isDeleted") is { ValueKind: JsonValueKind.True };

    /// <summary>
    /// A thread property's value as text, or null when the thread has no such property. Azure DevOps wraps a
    /// value as <c>{"$type": ..., "$value": ...}</c>; a bare value is read too.
    /// </summary>
    private static string? PropertyText(JsonElement properties, string name)
    {
        if (JiraJson.Optional(properties, name) is not { } property)
        {
            return null;
        }

        var value = property.ValueKind == JsonValueKind.Object ? JiraJson.Optional(property, "$value") : property;
        return value switch
        {
            { ValueKind: JsonValueKind.String } text => text.GetString(),
            { ValueKind: JsonValueKind.Number } number => number.GetRawText(),
            _ => null,
        };
    }

    /// <summary>
    /// Reads a repository's list of pull requests to its end. The list is paged by position: each request asks
    /// for the rows after those already given, and the list is over when an answer has no row. An answer with
    /// fewer rows than asked for is not taken for the last one, because a host may give fewer than it is asked
    /// for. <paramref name="read"/> says of each row whether it was new to this reading.
    /// </summary>
    private static async Task ForEachPullRequestAsync(HostClient ado, AdoRepository repository, Func<JsonElement, bool> read, CancellationToken cancellationToken)
    {
        var (skip, pages, repeatedPages) = (0, 0, 0);
        while (true)
        {
            if (++pages > MaxPagesPerList || repeatedPages > MaxRepeatedPagesInARow)
            {
                throw new UserFacingException($"Azure DevOps's list of pull requests did not come to an end: it gave the same pull requests again and again, or more than {MaxPagesPerList} pages. Nothing was stored.");
            }

            using var page = await ado.GetAsync($"{repository.ApiPath}/pullrequests?searchCriteria.status=all&$top={PageSize}&$skip={skip.ToString(CultureInfo.InvariantCulture)}&{ApiVersion}", cancellationToken);
            var (rows, fresh) = (0, 0);
            Read("pull requests", () =>
            {
                foreach (var pullRequest in page.RootElement.GetProperty("value").EnumerateArray())
                {
                    rows++;
                    fresh += read(pullRequest) ? 1 : 0;
                }
            });

            if (rows == 0)
            {
                return;
            }

            skip += rows;
            repeatedPages = fresh == 0 ? repeatedPages + 1 : 0;
        }
    }

    /// <summary>
    /// Reads every thread of a pull request. Azure DevOps gives them in one answer; should an answer say there
    /// is more (a continuation token), the rest is asked for with it, so a history is never taken for whole
    /// when the host says it is not.
    /// </summary>
    private static Task<int> ForEachThreadAsync(HostClient ado, AdoRepository repository, long number, Action<JsonElement> read, CancellationToken cancellationToken) =>
        ForEachContinuedAsync(ado, $"{repository.ApiPath}/pullRequests/{number.ToString(CultureInfo.InvariantCulture)}/threads?{ApiVersion}", "pull request threads", read, cancellationToken);

    /// <summary>
    /// Reads a list that says there is more in a continuation token, from the answer <paramref name="first"/>
    /// asks for to the answer that carries no token: each token is sent back for the rest.
    /// <paramref name="what"/> names the list in a message. Gives the number of rows in that last answer.
    /// </summary>
    private static async Task<int> ForEachContinuedAsync(HostClient ado, string first, string what, Action<JsonElement> read, CancellationToken cancellationToken)
    {
        // The token of the answer before, sent back for the rest. A message about a request never holds it
        // (HostClient.GetContinuedPageAsync): its form is the host's, and it may name a commit.
        var given = new HashSet<string>(StringComparer.Ordinal);
        for (string? continuation = null; ;)
        {
            using var page = await ado.GetContinuedPageAsync(first, continuation, cancellationToken);
            var rows = 0;
            Read(what, () =>
            {
                foreach (var item in page.Body.RootElement.GetProperty("value").EnumerateArray())
                {
                    rows++;
                    read(item);
                }
            });

            if (page.Continuation is not { } token)
            {
                return rows;
            }

            if (!given.Add(token) || given.Count > MaxPagesPerList)
            {
                throw new UserFacingException($"Azure DevOps's list of {what} did not come to an end: it gave a continuation token it had already given, or more than {MaxPagesPerList} pages. Nothing was stored.");
            }

            continuation = token;
        }
    }

    /// <summary>Reads an answer; one in a shape the tool does not know stops the command, naming only the kind of failure, never a value from the answer.</summary>
    private static void Read(string what, Action parse)
    {
        try
        {
            parse();
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new UserFacingException($"Azure DevOps's {what} answered in a shape this tool does not understand ({exception.GetType().Name}). Nothing was stored.", exception);
        }
    }
}
