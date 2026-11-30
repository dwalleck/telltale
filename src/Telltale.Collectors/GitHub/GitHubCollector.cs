using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Telltale.Collectors.Http;
using Telltale.Collectors.Jira;
using Telltale.Collectors.PullRequests;
using Telltale.Core;
using Telltale.Core.Configuration;
using Telltale.Core.Evidence;
using Telltale.Core.Identity;
using Telltale.Core.Storage;

namespace Telltale.Collectors.GitHub;

/// <summary>
/// Reads the pull requests of the configured GitHub repositories and their submitted reviews over the REST
/// API, read-only. Only selected fields are kept (ADR-0002): when a pull request was opened, merged and
/// closed, and for each review when it was submitted, what it said and what kind of actor it came from. The
/// author's account ID is hashed before anything leaves this class (ADR-0003), and a reviewer's identity never
/// leaves it at all: a review is classified here, by the Ops group's members as they are at this sync.
/// <para>
/// With the first-commit evidence turned on it also looks at each pull request's source branch name and
/// title for issue keys, in memory, and keeps only the keys found (owner decision D119); and of every pull
/// request it collects, whether or not anything names an issue for it, it reads the commit history and
/// keeps each commit's SHA and author time, nothing of who wrote or committed it and no message (D120,
/// D122): a commit Jira lists for an issue is looked for in every history the store holds. With the evidence
/// off neither is done, and nothing more is asked of GitHub than without it.
/// </para>
/// </summary>
public sealed class GitHubCollector : IPullRequestCollector
{
    // The most GitHub gives per page.
    private const int PageSize = 100;

    // The most pages read from one list: a million rows, far more than a repository's pull requests. A list
    // that names a next page beyond it, or the same page twice, is not one the tool can read to its end.
    private const int MaxPagesPerList = 10_000;

    // How many pull requests one after another may fail to give their reviews before the read of the host is
    // stopped as failed: the third such failure in a row stops it.
    private const int MaxUnreadHistoriesInARow = 3;

    // The most commits GitHub lists for one pull request ("Lists a maximum of 250 commits for a pull request").
    // A list of exactly this many cannot be shown to be whole, and is taken for truncated (owner decision D126).
    private const int MostCommitsListed = 250;

    private readonly HttpMessageHandler _handler;
    private readonly GitHubSettings _settings;
    private readonly string _token;
    private readonly string _salt;
    private readonly TimeProvider _clock;
    private readonly TextWriter _notices;
    private readonly IssueKeyMatcher? _issueKeys;

    /// <param name="handler">Carries every call: in production the one that uses the system proxy and certificate store.</param>
    /// <param name="token">The GitHub token, from the secret store.</param>
    /// <param name="salt">The salt authors are hashed with.</param>
    /// <param name="clock">Times the waits before a failed request is sent again (see <see cref="HostClient"/>).</param>
    /// <param name="notices">Where each such wait is announced: standard error.</param>
    /// <param name="issueKeys">Finds the issue keys of the configured projects in a branch name; null while the first-commit evidence is off, and then no branch name is looked at and no commit is asked for.</param>
    public GitHubCollector(HttpMessageHandler handler, GitHubSettings settings, string token, string salt, TimeProvider clock, TextWriter notices, IssueKeyMatcher? issueKeys = null)
    {
        _issueKeys = issueKeys;
        _handler = handler;
        _settings = settings;
        _token = token;
        _salt = salt;
        _clock = clock;
        _notices = notices;
    }

    public string Host => PullRequestHosts.GitHub;

    public PullRequestSource Source => _settings.Source;

    public async Task<PullRequestBatch> FetchAsync(RawData stored, bool everything, CancellationToken cancellationToken)
    {
        using var github = new HostClient(_handler, "GitHub", _settings.ApiUrl, new AuthenticationHeaderValue("Bearer", _token), _clock, _notices, namesTheResetOfAUsedUpLimit: true);
        github.AddHeader("User-Agent", "telltale");
        github.AddHeader("X-GitHub-Api-Version", "2022-11-28");

        // The roster is read before any review is, so no review is classified without it. A roster that cannot
        // be read is never taken for an empty one: no review is read at all then, since a review is classified
        // once and keeps its class. The pull requests themselves are still read, because when one was opened
        // and merged does not depend on who reviewed it; each is marked as written without its reviews, which
        // has them asked for at the next sync and keeps the waits that rest on reviews from being stated.
        var opsMemberIds = new HashSet<long>();
        var rosterRead = true;
        if (_settings.OpsTeam is { } opsTeam)
        {
            try
            {
                await ForEachAsync(github, $"orgs/{opsTeam.Organization}/teams/{opsTeam.Slug}/members?per_page={PageSize}", "team members", member => opsMemberIds.Add(member.GetProperty("id").GetInt64()) || true, cancellationToken);
            }
            catch (UserFacingException exception) when (exception is not HostGaveUpException)
            {
                // Only a failure that is about the team: GitHub refused it (403, 404), or its list could not
                // be understood or read to an end. A client that gave up (no connection, the proxy, a rate
                // limit, a token GitHub does not take) says nothing of the team, and ends the read like any
                // other failed read, to be run again (owner decision D111).
                rosterRead = false;

                // The failure's own words may end by saying nothing was stored, which is true of a read that
                // stops there and not of this one: the pull requests are stored, without their reviews.
                await _notices.WriteLineAsync(
                    $"GitHub: the members of the Ops team could not be read ({exception.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal)}). "
                    + "No review was read, and no first code review or first code approval figure is given for GitHub until a sync reads the team.");
            }
        }

        var known = stored.PullRequests.Where(pullRequest => pullRequest.Host == Host).ToDictionary(pullRequest => (pullRequest.Repository, pullRequest.Number));
        var pullRequests = new Dictionary<(string Repository, long Number), Pending>();

        // What the store holds of the first-commit evidence of the host's pull requests: the keys found for
        // each, and the commits of those whose history was read. A pull request is written with both, so one
        // written again without its commits being asked for is given the stored ones back (see the batch).
        var keysKnown = stored.PullRequestIssueKeys.Where(found => found.Host == Host).ToLookup(found => (found.Repository, found.Number));
        var commitsKnown = stored.PullRequestCommits.Where(commit => commit.Host == Host).ToLookup(commit => (commit.Repository, commit.Number));

        // The one answer to whether a pull request's commit history is wanted: it is wanted of every
        // collected pull request while the first-commit evidence is on, and of none while it is off (owner
        // decision D122). A pull request need not name an issue: a commit Jira lists for an issue is looked
        // for in every history the store holds, an abandoned attempt's and an unnamed one's included. Only
        // a wanted history is asked for, and only then does a row written again keep the history the store holds.
        var historyWanted = _issueKeys is not null;

        // The stored pull requests the list gives without the closing the store holds, each with that closing.
        var reopened = new Dictionary<(string Repository, long Number), (GitHubRepository Repository, DateTimeOffset Closed)>();

        // Stopping at a page with nothing new is right only when the last read of the host ended: one that
        // failed may have stored some pull requests and not others (see below), in no order the list has, so
        // a page of stored ones says nothing about the pages after it. The read after a failed one, and the
        // first one, go through the whole list; that costs list pages only, never reviews already read.
        //
        // The same holds of one repository: the store may hold some of its pull requests and not others when
        // the last read that ended did not go through it. That is a repository listed for the first time,
        // and one listed again after it was taken out, whose earlier read may have stopped part-way. The
        // store records the repositories the last read that ended went through; the list of any other is
        // read whole. A store that records none (written before it recorded them) is taken to have gone
        // through none. A read that stops records what the store had, so it never adds a repository.
        var readInFull = stored.PullRequestHosts.Any(host => host.Host == Host && host.State == PullRequestHostStates.Read);
        var wentThrough = PullRequestCollection.RepositoriesRead(stored, Host)?.ToHashSet(StringComparer.Ordinal) ?? [];

        // With the first-commit evidence on, the same holds of the whole host while its last read that ended
        // did not look at branch names (it ran with the evidence off, or before there was any): a stored pull
        // request may then lack a key its branch holds, and a page of pull requests that are as stored says
        // nothing of that. Every list is read whole once, which costs list pages only.
        var keysReadBefore = stored.PullRequestHosts.Any(host => host.Host == Host && host.IssueKeysRead);
        bool WholeListOf(GitHubRepository repository) => everything || !readInFull || !wentThrough.Contains(repository.Key) || (_issueKeys is not null && !keysReadBefore);

        // The start date the store's pull requests are collected under after this read, which the store
        // records: derive marks a sprint that began before it as covered in part. A read of every whole list
        // brings in everything from the configured date on, so the date is then the configured one. A sync
        // that stops where nothing is new does not go back to older pull requests, so a date moved back, or
        // taken out, takes effect only at a backfill: until then the later of the two dates stands.
        var storedFrom = PullRequestCollection.CollectedFrom(stored, Host);
        var collectedFrom = _settings.Repositories.All(WholeListOf) || storedFrom is null || _settings.CollectFrom > storedFrom ? _settings.CollectFrom : storedFrom;
        foreach (var repository in _settings.Repositories)
        {
            // Every state: an old pull request can be reviewed, merged or reopened at any time. The most
            // recently updated come first, so a sync can stop at the first page on which nothing is new: every
            // pull request after it was updated earlier still, and the store has it as it is. A backfill reads
            // on to the end, which is what brings in older pull requests after the start date is moved back.
            // A pull request repeated on a later page, as happens when one changes while the list is read, is one.
            //
            // The stored pull requests of the repository that the list has not come to yet. While there is
            // one, a page of nothing but pull requests too old to collect does not end the list (see below).
            var storedNotListedYet = known.Keys.Where(key => key.Repository == repository.Key).ToHashSet();
            await ForEachAsync(
                github,
                $"repos/{repository.Owner}/{repository.Name}/pulls?state=all&sort=updated&direction=desc&per_page={PageSize}",
                "pull requests",
                pullRequest =>
                {
                    var (row, authorId) = Read(repository, pullRequest);
                    storedNotListedYet.Remove((row.Repository, row.Number));
                    known.TryGetValue((row.Repository, row.Number), out var before);

                    // Out of what is collected: last updated before the start date, and not in the store. One
                    // that does not say when it was last updated cannot be shown to be that old, and is
                    // collected. The date says only what is brought into the store: a pull request that is in
                    // it is compared and written like any other, whatever the date, because derive counts
                    // every stored pull request, and one stored as open that closed before a start date moved
                    // forward since would otherwise be counted as still waiting for good.
                    if (before is null && row.Updated < _settings.CollectFrom)
                    {
                        return null;
                    }

                    // The reviews are asked for only when the list entry says something may have happened
                    // that the store does not hold: the pull request is new to the store, or its merge, close
                    // or last update differs. An open one that names no last update is asked for every time.
                    // The store holds a pull request only with the reviews read for the entry it holds, since
                    // a batch is written whole or not at all, so an entry that is as stored needs no request.
                    // The exception is a row written while the roster could not be read: it says so itself.
                    if (before?.Closed is { } closedBefore && closedBefore != row.Closed)
                    {
                        // The store holds a closing the list no longer gives: the pull request was reopened.
                        reopened[(row.Repository, row.Number)] = (repository, closedBefore);
                    }

                    var entryChanged = before is null || before.Merged != row.Merged || before.Closed != row.Closed || before.Updated != row.Updated
                        || (row.Updated is null && row.Closed is null);
                    var readReviews = entryChanged || before!.History != PullRequestHistoryStates.Read;

                    // The first-commit evidence, only while it is on. The source branch name and the title are
                    // read here, in memory, and only the issue keys found in them are kept (owner decision
                    // D119). The commit history is asked for of every pull request (D122), by the rule for
                    // reviews: when the list entry says something
                    // may have happened that the store does not hold, or the store does not hold the history.
                    // One stored as truncated is not asked for again for that alone: the host would give the
                    // same list.
                    IReadOnlyList<RawPullRequestIssueKey> keys = KeysOf(row, pullRequest);
                    var readCommits = historyWanted && (entryChanged || before!.Commits is not (PullRequestCommitStates.Read or PullRequestCommitStates.Truncated));

                    // Until its commits are read the row says they are not: only a history that is wanted
                    // and is not asked for again keeps the state the store has.
                    row = row with { Commits = historyWanted && !readCommits ? before!.Commits : PullRequestCommitStates.NotRead };
                    if (!readReviews && !readCommits && before == row && keysKnown[(row.Repository, row.Number)].ToHashSet().SetEquals(keys))
                    {
                        return false;
                    }

                    pullRequests[(row.Repository, row.Number)] = new Pending(
                        readReviews && !rosterRead ? row with { History = PullRequestHistoryStates.NotRead } : row,
                        id => id == authorId,
                        readReviews && rosterRead,
                        keys,
                        readCommits);
                    return true;
                },
                cancellationToken,
                stopAtAPageWithNothingNew: !WholeListOf(repository),
                rowsToComeTo: () => storedNotListedYet.Count > 0);
        }

        // A stored pull request whose reviews were not read is read now, whether or not the list pass came to
        // it: it can lie beyond the page a sync stops at, or before the start date, and while it stays unread no
        // wait that rests on reviews is stated for the whole host. Its list entry is not needed for that. Its
        // author is known here only as the stored hash, which is what a reviewer is compared with.
        // One of a repository that is no longer configured is left as it is: nothing is asked of that repository.
        //
        // A row with no stored hash does not say who its author is: a backfill under a new salt cleared the
        // hash, or the pull request never named an author. Compared with no hash, the author's own review
        // would be stored as someone else's, and a stored review keeps its class. So the pull request itself
        // is asked for, which names its author, and the row is stored with the author hashed under the salt
        // of now. This is the only request for a single pull request, and a row that has its hash costs none.
        // When the answer is a failure of that pull request (GitHub refuses it, or it cannot be understood),
        // the row is left as it is, its reviews not read, and the read goes on; a client that gave up stops
        // the read, as everywhere.
        var storedWithoutReviews = new List<string>();
        if (rosterRead)
        {
            var configured = _settings.Repositories.ToDictionary(repository => repository.Key, StringComparer.Ordinal);
            foreach (var withoutReviews in known.Values.Where(pullRequest => pullRequest.History != PullRequestHistoryStates.Read
                && configured.ContainsKey(pullRequest.Repository)
                && !pullRequests.ContainsKey((pullRequest.Repository, pullRequest.Number))).OrderBy(pullRequest => pullRequest.Repository, StringComparer.Ordinal).ThenBy(pullRequest => pullRequest.Number).ToList())
            {
                var (carried, keys, readCommits) = WithoutItsListEntry(withoutReviews);
                var row = carried with { History = PullRequestHistoryStates.Read };
                Func<long, bool> isAuthor = id => AuthorHash(id) == withoutReviews.AuthorHash;
                if (withoutReviews.AuthorHash is null)
                {
                    long? authorId;
                    try
                    {
                        authorId = await AuthorOfAsync(github, configured[withoutReviews.Repository], withoutReviews.Number, cancellationToken);
                    }
                    catch (UserFacingException exception) when (exception is not HostGaveUpException)
                    {
                        storedWithoutReviews.Add(
                            $"GitHub: the author of a stored pull request could not be read ({exception.Message}). "
                            + "Its reviews were not read, since the author's own could not be told from a code review; it stays a pull request whose reviews were not read, and is asked for again at the next sync.");
                        continue;
                    }

                    row = row with { AuthorHash = authorId is { } named ? AuthorHash(named) : null };
                    isAuthor = id => id == authorId;
                }

                pullRequests[(withoutReviews.Repository, withoutReviews.Number)] = new Pending(row, isAuthor, ReadReviews: true, keys, readCommits);
            }
        }

        // The same for the commits, while the first-commit evidence is on: a stored pull request whose
        // commit history the store does not hold (it could not be read, a read stopped before it came to
        // it, or it was stored before every pull request's history was wanted) is asked for now, whether
        // or not the list pass came to it. Its reviews are as stored and are not asked for.
        if (_issueKeys is not null)
        {
            var configured = _settings.Repositories.Select(repository => repository.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var withoutCommits in known.Values.Where(pullRequest => configured.Contains(pullRequest.Repository)
                && !pullRequests.ContainsKey((pullRequest.Repository, pullRequest.Number))).ToList())
            {
                var (carried, keys, readCommits) = WithoutItsListEntry(withoutCommits);
                if (readCommits)
                {
                    pullRequests[(withoutCommits.Repository, withoutCommits.Number)] = new Pending(carried, _ => false, ReadReviews: false, keys, readCommits);
                }
            }
        }

        // A stored pull request that is written again without its list entry, as the first-commit evidence
        // has it: the keys the store holds for it (its branch name is not at hand), and whether its commits
        // are to be asked for, which they are when the store does not hold its history.
        // With the evidence off it has neither keys nor commits, as every row written then.
        (RawPullRequest Row, IReadOnlyList<RawPullRequestIssueKey> Keys, bool ReadCommits) WithoutItsListEntry(RawPullRequest row)
        {
            if (!historyWanted)
            {
                return (row with { Commits = PullRequestCommitStates.NotRead }, [], false);
            }

            var readCommits = row.Commits is not (PullRequestCommitStates.Read or PullRequestCommitStates.Truncated);
            return (readCommits ? row with { Commits = PullRequestCommitStates.NotRead } : row, keysKnown[(row.Repository, row.Number)].ToList(), readCommits);
        }

        // The reviews are read one pull request at a time, and a pull request counts as read only with all of
        // them. When a request fails after some pull requests were read whole, those are given to be stored
        // with the failure: a first read of a large repository can need more requests than GitHub allows in an
        // hour, and would start from nothing at every attempt if a failed read kept nothing. Those not reached
        // are left out, row and all, so the next read finds them new or changed and asks for them. The host is
        // recorded as failed then, never as read, and the read after a failed one goes through the whole list.
        //
        // One pull request whose own reviews GitHub refuses (403, 404), or whose reviews cannot be understood
        // or read to their end, does not stop the others from being read, as on Azure DevOps: its row says so
        // (PullRequestHistoryStates.Failed), none of its reviews is stored from this read, no wait that rests
        // on them alone is stated, and they are asked for again at every sync until they are read. A few such
        // pull requests one after another is the host failing, not a pull request: that stops the read, and
        // those before the last are stored as they are, without their reviews. One the store already holds as
        // failed is not counted among them: its failing again says nothing new about the host, and a few such
        // pull requests would otherwise stop every later read at the same place. A client that gave up
        // (HostGaveUpException) is never about one pull request, and stops the read at once.

        // A pull request found reopened: the list gives it with no closing time, or with another one, and
        // does not say when it was opened again. The store keeps the closing it held, ended by this read's
        // time (RawPullRequestPastClosure), but a review can have been made while the pull request was closed,
        // or soon after it was reopened, and both lie before this read. Its issue events tell them apart: they
        // give each closing and each reopening with its time. They are asked for here and nowhere else, so
        // only for a pull request seen reopened, once: the next read finds the closing as stored.
        // A failure that is about the pull request (GitHub refuses its events, or they cannot be understood
        // or read to their end) leaves the closing as the collections saw it, and the read goes on. A client
        // that gave up stops the read before anything is stored, so the next one finds the reopening again.
        // What is said of such a failure is held by pull request until that pull request is among those to
        // be stored: one a stopped read leaves out is not written, so no closing of it is kept by this read.
        var pastClosures = new List<RawPullRequestPastClosure>();
        var closingKeptAsSeen = new Dictionary<(string Repository, long Number), string>();
        foreach (var ((repositoryKey, number), (repository, closedBefore)) in reopened)
        {
            try
            {
                pastClosures.AddRange(await PastClosuresAsync(github, repository, number, closedBefore, cancellationToken));
            }
            catch (UserFacingException exception) when (exception is not HostGaveUpException)
            {
                closingKeptAsSeen[(repositoryKey, number)] =
                    $"GitHub: when a reopened pull request was closed and reopened could not be read ({exception.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal)}). "
                    + "Its closing is kept as the collections saw it: closed until this one, and a review made in that time is counted.";
            }
        }

        // The commit history of a pull request is read with its reviews, under the same rules (owner decision
        // D127): a pull request counts as read only with everything that was asked of it, one whose commits
        // GitHub refuses or gives in a shape the tool does not know is stored without them
        // (PullRequestCommitStates.Failed), keeps the reviews that were read, and has its commits asked for
        // again at every sync; and such a failure counts toward the failures in a row that stop the read.
        // Neither read waits for the other: a pull request whose reviews cannot be read still has its
        // commits asked for, and one whose commits cannot be read keeps its reviews.
        var events = new List<RawPullRequestEvent>();
        var commits = new List<RawPullRequestCommit>();
        var unread = pullRequests.Where(pullRequest => pullRequest.Value.ReadReviews || pullRequest.Value.ReadCommits).Select(pullRequest => pullRequest.Key).ToHashSet();
        var toRead = unread.Count;
        var (reviewsToRead, commitsToRead) = (pullRequests.Values.Count(pullRequest => pullRequest.ReadReviews), pullRequests.Values.Count(pullRequest => pullRequest.ReadCommits));

        // Of how many of the pull requests this read stores the reviews, and the commit history, were read
        // in it. A read that stops says both, each for itself: the commits of a pull request can be read in
        // a read that does not ask for its reviews, which an earlier read stored. A pull request the read
        // stops at and leaves out is in neither, whatever was read of it.
        var (reviewsReadOf, commitsReadOf) = (0, 0);
        var (unreadInARow, commitsAmongThem) = (0, false);

        // A reopened pull request of which nothing is left to read is stored as it is, whatever comes after.
        storedWithoutReviews.AddRange(closingKeptAsSeen.Where(said => !unread.Contains(said.Key)).Select(said => said.Value));

        // What is given to be stored of the pull requests that are not left unread: each with the keys found
        // for it and its commits. The commits are those read now, and for a pull request written without its
        // commits being asked for, those the store holds, since a pull request's stored commits are replaced
        // by what it is written with.
        PullRequestBatch Batch(RawPullRequestHost hostState)
        {
            var written = pullRequests.Where(pullRequest => !unread.Contains(pullRequest.Key)).ToList();
            return new PullRequestBatch([.. written.Select(pullRequest => pullRequest.Value.Row)], events, hostState, IdentityHash.SaltFingerprint(_salt), _clock.GetUtcNow())
            {
                // Only of the pull requests that are stored: one left out is found reopened again by the next read.
                PastClosures = [.. pastClosures.Where(closure => !unread.Contains((closure.Repository, closure.Number)))],
                IssueKeys = [.. written.SelectMany(pullRequest => pullRequest.Value.Keys)],
                Commits =
                [
                    .. commits,
                    .. written.Where(pullRequest => !pullRequest.Value.ReadCommits && pullRequest.Value.Row.Commits is PullRequestCommitStates.Read or PullRequestCommitStates.Truncated)
                        .SelectMany(pullRequest => commitsKnown[pullRequest.Key]),
                ],
            };
        }

        try
        {
            foreach (var repository in _settings.Repositories)
            {
                foreach (var pending in pullRequests.Values.Where(pullRequest => (pullRequest.ReadReviews || pullRequest.ReadCommits) && pullRequest.Row.Repository == repository.Key).OrderBy(pullRequest => pullRequest.Row.Number).ToList())
                {
                    var (row, isAuthor) = (pending.Row, pending.IsAuthor);
                    var key = (row.Repository, row.Number);
                    var itsEvents = new List<RawPullRequestEvent>();

                    // What the console is told of this pull request once it is among those to be stored. Until
                    // then nothing is said of it: a client that gives up at a later request of the same pull
                    // request leaves it out of what is stored, and "It is stored without them" would be untrue.
                    var storedWithout = new List<string>();
                    if (closingKeptAsSeen.TryGetValue(key, out var closingKept))
                    {
                        storedWithout.Add(closingKept);
                    }

                    // What became of this pull request's requests: whether one failed that had not failed at the
                    // last read (which is what counts toward the failures in a row, once for a pull request),
                    // and whether GitHub answered one.
                    var (newFailure, answered) = (false, false);
                    var (reviewsRead, commitsRead) = (false, false);

                    // The pull request is stored with what was read of it: the reviews when they were read, the
                    // commits when they were, and a row that says what was not.
                    void Store()
                    {
                        pullRequests[key] = pending with { Row = row };
                        events.AddRange(itsEvents);
                        unread.Remove(key);
                        storedWithoutReviews.AddRange(storedWithout);
                        (reviewsReadOf, commitsReadOf) = (reviewsReadOf + (reviewsRead ? 1 : 0), commitsReadOf + (commitsRead ? 1 : 0));
                    }

                    if (pending.ReadReviews)
                    {
                        var failedBefore = known.GetValueOrDefault(key)?.History == PullRequestHistoryStates.Failed;
                        try
                        {
                            await ForEachAsync(
                                github,
                                $"repos/{repository.Owner}/{repository.Name}/pulls/{row.Number.ToString(CultureInfo.InvariantCulture)}/reviews?per_page={PageSize}",
                                "pull request reviews",
                                review =>
                                {
                                    if (ReadReview(row, isAuthor, opsMemberIds, review) is { } submitted)
                                    {
                                        itsEvents.Add(submitted);
                                    }

                                    return true;
                                },
                                cancellationToken);
                            (answered, reviewsRead) = (true, true);
                        }
                        catch (UserFacingException exception) when (exception is not HostGaveUpException)
                        {
                            // The failure's own words may end by saying nothing was stored, which is not true of this pull request.
                            var said = exception.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal);
                            if (!failedBefore && ++unreadInARow >= MaxUnreadHistoriesInARow)
                            {
                                throw new UserFacingException($"{said} It was the third pull request in a row whose {(commitsAmongThem ? "reviews or commits" : "reviews")} could not be read, so the read was stopped.", exception);
                            }

                            // Reviews read in part are not this pull request's reviews: none of this read is stored.
                            newFailure = !failedBefore;
                            itsEvents.Clear();
                            row = row with { History = PullRequestHistoryStates.Failed };
                            storedWithout.Add(
                                $"GitHub: the reviews of a pull request could not be read ({said}). "
                                + "It is stored without them and counted as a pull request whose history was not read; its reviews are asked for again at the next sync.");
                        }
                    }

                    // The commits do not wait for the reviews: a pull request whose reviews GitHub refuses at
                    // every sync would otherwise never have its commits asked for, and its issue never a
                    // first commit time. A client that gave up above has left the loop and asks for nothing more.
                    if (pending.ReadCommits)
                    {
                        var failedBefore = known.GetValueOrDefault(key)?.Commits == PullRequestCommitStates.Failed;
                        try
                        {
                            var (itsCommits, state) = await CommitsAsync(github, repository, row, cancellationToken);
                            commits.AddRange(itsCommits);
                            row = row with { Commits = state };
                            (answered, commitsRead) = (true, true);
                        }
                        catch (UserFacingException exception) when (exception is not HostGaveUpException)
                        {
                            var said = exception.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal);

                            // A history the store held whole goes with this write (owner decision D132): the
                            // pull request has changed, so that history may no longer be its history, and
                            // nothing is given from one that cannot be shown to be whole.
                            row = row with { Commits = PullRequestCommitStates.Failed };
                            storedWithout.Add(
                                $"GitHub: the commits of a pull request could not be read ({said}). "
                                + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.");

                            // A pull request counts once among the failures in a row, whatever of it failed.
                            if (!failedBefore && !newFailure)
                            {
                                commitsAmongThem = true;
                                if (++unreadInARow >= MaxUnreadHistoriesInARow)
                                {
                                    // The read stops at this pull request. One the store already holds is
                                    // written all the same, as one whose commits could not be read (owner
                                    // decision D134): the next read then finds it failed before, which does
                                    // not count toward the three in a row. A pull request that is new to
                                    // the store is left out, row and all, and is found new again.
                                    if (known.ContainsKey(key))
                                    {
                                        Store();
                                    }

                                    throw new UserFacingException($"{said} It was the third pull request in a row whose reviews or commits could not be read, so the read was stopped.", exception);
                                }
                            }

                            newFailure = newFailure || !failedBefore;
                        }
                    }

                    Store();

                    // The failures in a row are ended by a pull request GitHub answered for without a new
                    // failure: one read whole, and also one of which something failed as it did at the last
                    // read while something else was read. One that only failed as before, with no answer,
                    // says nothing new about the host either way: it neither counts nor ends them.
                    if (!newFailure && answered)
                    {
                        (unreadInARow, commitsAmongThem) = (0, false);
                    }
                }
            }
        }
        catch (UserFacingException failure) when (unread.Count < toRead)
        {
            // The pull requests stored without their reviews are stored by a read that stops, too.
            await SayAsync(storedWithoutReviews);

            // The failure's own words may end by saying nothing was stored, which is not true of this read.
            // A read that stops does not say that every branch name was looked at: it keeps what the store
            // said of that, and only while the evidence is on, since a row written with it off has no keys.
            throw new PullRequestReadStoppedException(
                $"{failure.Message.Replace(" Nothing was stored.", "", StringComparison.Ordinal)} "
                + $"The {ReadBeforeThat(reviewsReadOf, reviewsToRead, commitsReadOf, commitsToRead)} read before that and are stored, and the next sync reads the rest. "
                + "Until a read of GitHub finishes, a report says that GitHub's figures rest on a read that failed.",
                Batch(new RawPullRequestHost(Host, PullRequestHostStates.Failed, PullRequestRosterStates.NotRead)
                {
                    CollectFrom = storedFrom,
                    Repositories = PullRequestCollection.RepositoriesRead(stored, Host),
                    IssueKeysRead = _issueKeys is not null && keysReadBefore,
                }),
                failure);
        }

        await SayAsync(storedWithoutReviews);

        // A read that ended with the evidence on looked at the branch name of every pull request it listed,
        // and went through every whole list unless an earlier such read had.
        return Batch(new RawPullRequestHost(
            Host,
            PullRequestHostStates.Read,
            _settings.OpsTeam is null ? PullRequestRosterStates.NotConfigured : rosterRead ? PullRequestRosterStates.Read : PullRequestRosterStates.Failed)
        { CollectFrom = collectedFrom, Repositories = [.. _settings.Repositories.Select(repository => repository.Key)], IssueKeysRead = _issueKeys is not null });
    }

    /// <summary>
    /// A pull request that this read writes: its row, who its author is (for classifying its reviews), whether
    /// its reviews and its commits are to be asked for, and the issue keys found for it.
    /// </summary>
    private sealed record Pending(RawPullRequest Row, Func<long, bool> IsAuthor, bool ReadReviews, IReadOnlyList<RawPullRequestIssueKey> Keys, bool ReadCommits);

    /// <summary>
    /// The commits GitHub lists for a pull request, and what the list is: read, or truncated when it is as
    /// long as GitHub's lists ever get, so that commits may be missing from it (owner decision D126). Of a
    /// commit only its SHA and its author date are read (<c>commit.author.date</c>, when the change was
    /// written): not the committer date, which a rebase moves, not a name, an address or an account, and not
    /// the message (D120). A commit GitHub gives without an author date is kept without one.
    /// </summary>
    private async Task<(IReadOnlyList<RawPullRequestCommit> Commits, string State)> CommitsAsync(HostClient github, GitHubRepository repository, RawPullRequest row, CancellationToken cancellationToken)
    {
        var commits = new List<RawPullRequestCommit>();
        await ForEachAsync(
            github,
            $"repos/{repository.Owner}/{repository.Name}/pulls/{row.Number.ToString(CultureInfo.InvariantCulture)}/commits?per_page={PageSize}",
            "pull request commits",
            commit =>
            {
                // A SHA is stored as it is, so nothing but hexadecimal digits may travel in it.
                var sha = JiraJson.Text(commit, "sha");
                if (sha.Length == 0 || !sha.All(char.IsAsciiHexDigit))
                {
                    throw new FormatException("The commit SHA is not hexadecimal digits.");
                }

                var authored = JiraJson.Optional(commit.GetProperty("commit"), "author") is { } author && JiraJson.Optional(author, "date") is { } date
                    ? StoredTime.AsStored(JiraTime.Parse(date))
                    : (DateTimeOffset?)null;
                commits.Add(new RawPullRequestCommit(Host, row.Repository, row.Number, sha.ToLowerInvariant(), authored));
                return true;
            },
            cancellationToken);
        return (commits, commits.Count == MostCommitsListed ? PullRequestCommitStates.Truncated : PullRequestCommitStates.Read);
    }

    /// <summary>
    /// The closings of a pull request that were ended by a reopening, each with the time of that reopening,
    /// from its issue events: GitHub records a <c>closed</c> and a <c>reopened</c> event with the time of
    /// each (<c>created_at</c>). A closing with no reopening after it is the one that stands, and is not
    /// given. <paramref name="closedBefore"/>, the closing the store holds, is given with the first reopening
    /// after it even if no <c>closed</c> event has exactly its time, so that the store's row gets its end.
    /// Nothing else of an event is read: not who closed or reopened it.
    /// </summary>
    private async Task<IReadOnlyList<RawPullRequestPastClosure>> PastClosuresAsync(HostClient github, GitHubRepository repository, long number, DateTimeOffset closedBefore, CancellationToken cancellationToken)
    {
        var happened = new List<(bool Closed, DateTimeOffset At)>();
        await ForEachAsync(
            github,
            $"repos/{repository.Owner}/{repository.Name}/issues/{number.ToString(CultureInfo.InvariantCulture)}/events?per_page={PageSize}",
            "pull request events",
            issueEvent =>
            {
                var kind = JiraJson.Text(issueEvent, "event");
                if (kind is "closed" or "reopened")
                {
                    happened.Add((kind == "closed", StoredTime.AsStored(JiraTime.Parse(issueEvent.GetProperty("created_at")))));
                }

                return true;
            },
            cancellationToken);

        // In the order they happened; at the same instant a closing comes before a reopening.
        happened = [.. happened.OrderBy(one => one.At).ThenByDescending(one => one.Closed)];
        var ended = new Dictionary<DateTimeOffset, DateTimeOffset>();
        DateTimeOffset? closed = null;
        foreach (var (isClosing, at) in happened)
        {
            if (isClosing)
            {
                closed ??= at;
            }
            else if (closed is { } closing)
            {
                ended[closing] = at;
                closed = null;
            }
        }

        if (!ended.ContainsKey(closedBefore) && happened.Where(one => !one.Closed && one.At >= closedBefore).Select(one => (DateTimeOffset?)one.At).FirstOrDefault() is { } reopenedAt)
        {
            ended[closedBefore] = reopenedAt;
        }

        // ReopenedBy is the store's to set: the time of the read that gives these.
        var collectedAt = _clock.GetUtcNow();
        return [.. ended.Select(closure => new RawPullRequestPastClosure(Host, repository.Key, number, closure.Key, collectedAt) { Reopened = closure.Value })];
    }

    /// <summary>
    /// The account ID of a pull request's author, from the pull request asked for by itself; null when it
    /// names none. Nothing else of the answer is read, and the ID goes no further than classifying the
    /// pull request's reviews and the hash.
    /// </summary>
    private static async Task<long?> AuthorOfAsync(HostClient github, GitHubRepository repository, long number, CancellationToken cancellationToken)
    {
        using var answer = await github.GetAsync($"repos/{repository.Owner}/{repository.Name}/pulls/{number.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
        try
        {
            // An answer that is not this pull request says nothing of its author.
            if (answer.RootElement.GetProperty("number").GetInt64() != number)
            {
                throw new FormatException();
            }

            return JiraJson.Optional(answer.RootElement, "user")?.GetProperty("id").GetInt64();
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // Names only the kind of failure, never a value from the answer.
            throw new UserFacingException($"GitHub's pull request answered in a shape this tool does not understand ({exception.GetType().Name}).", exception);
        }
    }

    /// <summary>
    /// What a read that stops had read by then, as the subject of its sentence: the reviews of so many of
    /// the pull requests whose reviews were to be read, the commits of so many of those whose commits were,
    /// or both, each counted for itself. A pull request whose commits alone were asked for is not said to
    /// have had its reviews read. With the first-commit evidence off no commit is asked for, and the
    /// sentence is what it is without it.
    /// </summary>
    private static string ReadBeforeThat(int reviewsReadOf, int reviewsToRead, int commitsReadOf, int commitsToRead)
    {
        static string Of(int read, int toRead) => $"{read.ToString(CultureInfo.InvariantCulture)} of {toRead.ToString(CultureInfo.InvariantCulture)}";
        return (reviewsToRead, commitsToRead) switch
        {
            ( > 0, > 0) => $"reviews of {Of(reviewsReadOf, reviewsToRead)} pull requests and the commits of {Of(commitsReadOf, commitsToRead)} were",
            (_, > 0) => $"commits of {Of(commitsReadOf, commitsToRead)} pull requests were",
            _ => $"reviews of {Of(reviewsReadOf, reviewsToRead)} pull requests were",
        };
    }

    private async Task SayAsync(IEnumerable<string> notices)
    {
        foreach (var notice in notices)
        {
            await _notices.WriteLineAsync(notice);
        }
    }

    /// <summary>The kept fields of one pull request of the list, and its author's account ID, which is used to classify its reviews and goes no further.</summary>
    private (RawPullRequest Row, long? AuthorId) Read(GitHubRepository repository, JsonElement pullRequest)
    {
        var authorId = JiraJson.Optional(pullRequest, "user")?.GetProperty("id").GetInt64();

        // Times are in the form the store keeps (StoredTime), since a row is compared with the stored one.
        // GitHub gives times to the second today, so this changes nothing unless a host gives more.
        var merged = JiraJson.Optional(pullRequest, "merged_at") is { } mergedAt ? StoredTime.AsStored(JiraTime.Parse(mergedAt)) : (DateTimeOffset?)null;
        var closed = JiraJson.Optional(pullRequest, "closed_at") is { } closedAt ? StoredTime.AsStored(JiraTime.Parse(closedAt)) : (DateTimeOffset?)null;
        return (new RawPullRequest
        {
            Host = Host,
            Repository = repository.Key,
            Number = pullRequest.GetProperty("number").GetInt64(),

            // created_at is the first opening: it does not move when a draft is marked ready or a pull request is reopened.
            Opened = StoredTime.AsStored(JiraTime.Parse(pullRequest.GetProperty("created_at"))),

            // merged_at and never closed_at: a pull request closed without a merge has no merge time.
            Merged = merged,
            Closed = closed ?? merged,
            Updated = JiraJson.Optional(pullRequest, "updated_at") is { } updatedAt ? StoredTime.AsStored(JiraTime.Parse(updatedAt)) : null,
            AuthorHash = authorId is { } id ? AuthorHash(id) : null,
        }, authorId);
    }

    /// <summary>The host's name is part of what is hashed, so an account of another host with the same number is not the same person.</summary>
    private string AuthorHash(long accountId) =>
        IdentityHash.Of($"{PullRequestHosts.GitHub}:{accountId.ToString(CultureInfo.InvariantCulture)}", _salt);

    /// <summary>
    /// One review as an event, classified, or null for one that was not submitted (a pending review has no
    /// submission time and is not a review yet). Nothing of the reviewer is kept but the class.
    /// </summary>
    private static RawPullRequestEvent? ReadReview(RawPullRequest pullRequest, Func<long, bool> isAuthor, HashSet<long> opsMemberIds, JsonElement review)
    {
        if (JiraJson.Optional(review, "submitted_at") is not { } submittedAt)
        {
            return null;
        }

        var reviewer = JiraJson.Optional(review, "user");
        var reviewerId = reviewer?.GetProperty("id").GetInt64();
        var type = reviewer is { } named ? JiraJson.Text(named, "type") : null;
        return new RawPullRequestEvent
        {
            Host = pullRequest.Host,
            Repository = pullRequest.Repository,
            Number = pullRequest.Number,
            Kind = PullRequestEventKinds.Review,
            EventId = review.GetProperty("id").GetInt64().ToString(CultureInfo.InvariantCulture),
            Outcome = JiraJson.Text(review, "state") switch
            {
                "APPROVED" => PullRequestEventOutcomes.Approved,
                "CHANGES_REQUESTED" => PullRequestEventOutcomes.ChangesRequested,
                "COMMENTED" => PullRequestEventOutcomes.Commented,
                "DISMISSED" => PullRequestEventOutcomes.Dismissed,
                _ => PullRequestEventOutcomes.Unknown,
            },

            // GitHub's account type tells its own automation apart ("Bot"); it cannot show that a "User" is a
            // person, and an account of any other type, or none, is not guessed at.
            Actor = (type, reviewerId) switch
            {
                ("Bot", _) => PullRequestEventActors.Automation,
                (_, null) => PullRequestEventActors.Unknown,
                (_, { } id) when isAuthor(id) => PullRequestEventActors.Author,
                (_, { } id) when opsMemberIds.Contains(id) => PullRequestEventActors.Ops,
                ("User", _) => PullRequestEventActors.Human,
                _ => PullRequestEventActors.Unknown,
            },
            At = JiraTime.Parse(submittedAt),
        };
    }

    /// <summary>
    /// Reads a list to its end, following the next page each answer names and never asking past the last one
    /// named: a list is over when an answer names no next page, not when a page comes back empty.
    /// <paramref name="read"/> says of each row whether it brought anything new (false for a row that is as
    /// the store has it), or null for a row older than what is collected that the store does not hold.
    /// </summary>
    /// <remarks>
    /// Two things end the reading before the list does, both for a list that gives the most recently updated first.
    /// <list type="bullet">
    /// <item>A page of only rows too old to collect, since the rows after it are older still and would not be
    /// collected either. That holds only for rows the store does not have: one it has is kept up to date
    /// whatever its age, and it can lie further down, so such a page ends the reading only when
    /// <paramref name="rowsToComeTo"/> says that no stored row is left that the list has not given yet.</item>
    /// <item>With <paramref name="stopAtAPageWithNothingNew"/>, a page with no new row and at least one row
    /// that is as stored. That row is what makes the stop right: it was last updated before the store read
    /// it, every row after it was updated earlier still, so the store has those as they are. A page of only
    /// too-old rows has no such row and says nothing of the stored rows after it; it is the case above.</item>
    /// </list>
    /// </remarks>
    private static async Task ForEachAsync(
        HostClient github, string firstPage, string what, Func<JsonElement, bool?> read, CancellationToken cancellationToken, bool stopAtAPageWithNothingNew = false, Func<bool>? rowsToComeTo = null)
    {
        var asked = new HashSet<string>(StringComparer.Ordinal);
        for (var next = firstPage; next is not null;)
        {
            var (rows, fresh, tooOld) = (0, 0, 0);
            if (!asked.Add(next) || asked.Count > MaxPagesPerList)
            {
                throw new UserFacingException($"GitHub's list of {what} did not come to an end: it named a page it had already given, or more than {MaxPagesPerList} pages. Nothing was stored.");
            }

            using var page = await github.GetPageAsync(next, cancellationToken);
            try
            {
                foreach (var item in page.Body.RootElement.EnumerateArray())
                {
                    rows++;
                    var brought = read(item);
                    fresh += brought == true ? 1 : 0;
                    tooOld += brought is null ? 1 : 0;
                }
            }
            catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
            {
                // Names only the kind of failure, never a value from the answer.
                throw new UserFacingException($"GitHub's {what} answered in a shape this tool does not understand ({exception.GetType().Name}). Nothing was stored.", exception);
            }

            var ended = tooOld == rows
                ? rows > 0 && rowsToComeTo?.Invoke() != true
                : stopAtAPageWithNothingNew && fresh == 0;
            next = ended ? null : page.Next;
        }
    }

    /// <summary>
    /// The issue keys in a list entry's source branch name and title, while the first-commit evidence is on;
    /// none while it is off, when neither is read. GitHub's schema gives both as text. A member that is not
    /// there or is not text gives no key by its route, and the entry is read like any other, as on Azure
    /// DevOps (<c>AdoCollector.KeysOf</c>): an entry in that shape is no reason to fail the read of the host,
    /// which without the evidence reads neither member.
    /// </summary>
    private IReadOnlyList<RawPullRequestIssueKey> KeysOf(RawPullRequest row, JsonElement pullRequest)
    {
        if (_issueKeys is null)
        {
            return [];
        }

        IEnumerable<RawPullRequestIssueKey> FoundIn(JsonElement? member, string route) =>
            member is { ValueKind: JsonValueKind.String } text
                ? _issueKeys.FoundIn(text.GetString()!).Select(key => new RawPullRequestIssueKey(Host, row.Repository, row.Number, route, key))
                : [];
        var branch = JiraJson.Optional(pullRequest, "head") is { ValueKind: JsonValueKind.Object } head ? JiraJson.Optional(head, "ref") : null;
        return [.. FoundIn(branch, IssueKeyRoutes.Branch), .. FoundIn(JiraJson.Optional(pullRequest, "title"), IssueKeyRoutes.Title)];
    }
}
