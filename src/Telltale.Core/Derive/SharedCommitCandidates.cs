using Telltale.Core.Storage;

namespace Telltale.Core.Derive;

/// <summary>
/// What a shared commit establishes (GLOSSARY: Issue; the spec's "Shared SHA"). Jira lists commits among an
/// issue's development links. Each is looked for, by its SHA alone, in the commit history of every pull
/// request of a configured repository that the store holds, on every host and whatever the pull request's
/// branch name, title and state: a commit keeps its SHA when its repository is moved to another host. A pull
/// request that holds such a commit is a candidate for the issue, and no more: the commit says that the two
/// share history, not that the pull request is the issue's, and one commit is often in several pull requests
/// (a release that gathers the work of many). So a candidate is attributed to nothing, gives no first commit
/// time, is never the issue's first pull request and takes no pull request from the issue it is attributed
/// to by a key or a link. Where a pull request that is the issue's by such a route holds the commit too, the
/// commit agrees with the route: that is kept, and the pull request is still one pull request of the issue.
/// It is rebuilt at every derive from the stored links and commits and is never a raw fact.
/// </summary>
public sealed class SharedCommitCandidates
{
    private readonly ILookup<string, RawPullRequest> _candidates;
    private readonly ILookup<string, string> _linked;
    private readonly IReadOnlyDictionary<string, RawIssueCommitRead> _commitReads;
    private readonly bool _everythingHeldWhole;

    private SharedCommitCandidates(ILookup<string, RawPullRequest> candidates, ILookup<string, string> linked, IReadOnlyDictionary<string, RawIssueCommitRead> commitReads, bool everythingHeldWhole)
    {
        _candidates = candidates;
        _linked = linked;
        _commitReads = commitReads;
        _everythingHeldWhole = everythingHeldWhole;
    }

    /// <summary>The pull requests that hold a commit Jira lists for the issue with this ID, each once however many such commits it holds; none when no history holds one.</summary>
    public IEnumerable<RawPullRequest> this[string issueId] => _candidates[issueId];

    /// <summary>How many commits the store holds as listed by Jira for the issue with this ID.</summary>
    public int LinkedCommits(string issueId) => _linked[issueId].Count();

    /// <summary>
    /// What the search for the issue's commits came to, in one of <see cref="CandidateLookups"/>; null when
    /// there was nothing to look for: the issue's commits are held as it is now and there are none.
    /// <list type="bullet">
    /// <item>A pull request found is found, whatever else was not read: one is a single candidate, more than
    /// one are multiple candidates (owner decision D144). That says what the histories the store holds have, and no more: whether
    /// another pull request holds the commit too is known only when the search was of everything
    /// (<see cref="SearchWasOfEverythingFor"/>).</item>
    /// <item>None found says that no pull request holds the commit only when everything that could was looked
    /// at: the commits Jira lists for the issue are held as the issue is now
    /// (<see cref="RawIssueCommitRead.IsCurrentFor"/>), every configured host was read whole and has no start
    /// date, and the history of every stored pull request of a configured repository was read whole
    /// (<see cref="PullRequestCommitStates.Read"/>). Otherwise the lookup is incomplete: a history that
    /// could not be read, was not read or cannot be shown to be whole may hold the commit, a pull request
    /// that is not in the store may, and commits that could not be read may be there.</item>
    /// </list>
    /// The read of the issue's pull request links does not matter here: it is another read, and can have
    /// failed while this one was read (owner decision D142).
    /// <para>
    /// A host's start date (<c>collectFrom</c>) counts whichever sprint the issue was delivered in. For an
    /// issue's own pull requests a sprint that began after the date has them all (owner decision D124);
    /// a commit Jira lists can sit in a pull request of any age, one closed long before the issue was
    /// worked on among them, and only its SHA is known. With a start date on any host the search is never
    /// of everything.
    /// </para>
    /// </summary>
    public string? LookupOf(RawIssue issue)
    {
        var found = _candidates[issue.IssueId].Count();
        return found > 1 ? CandidateLookups.MultipleCandidates
            : found == 1 ? CandidateLookups.SingleCandidate
            : !CommitsCurrentFor(issue) ? CandidateLookups.Incomplete
            : !_linked.Contains(issue.IssueId) ? null
            : _everythingHeldWhole ? CandidateLookups.NoCandidate
            : CandidateLookups.Incomplete;
    }

    /// <summary>
    /// Whether the search for the issue's commits was of everything that could hold one: its commits are
    /// held as the issue is now, every configured host is held whole, and every stored history was read
    /// whole. It is what makes "none found" mean none, and it is also what would make "one found" mean
    /// that no other pull request holds the commit: where it is false, more may.
    /// </summary>
    public bool SearchWasOfEverythingFor(RawIssue issue) => CommitsCurrentFor(issue) && _everythingHeldWhole;

    /// <summary>Whether the store holds the commits Jira lists for the issue as the issue is now: read, and not changed since.</summary>
    public bool CommitsCurrentFor(RawIssue issue) => _commitReads.TryGetValue(issue.IssueId, out var read) && read.IsCurrentFor(issue);

    /// <summary>
    /// Whether the store holds every pull request of every configured host: each host's last read ended,
    /// went through every configured repository with the evidence on
    /// (<see cref="FirstCommitEvidence.Sources"/> gives it as read), and no start date bounded what it
    /// brought in. Only then is a pull request that holds a commit certain to be among the stored ones.
    /// </summary>
    private static bool EveryHostHeldWhole(RawData raw, IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost) =>
        FirstCommitEvidence.Sources(raw, repositoriesByHost)
            .Where(source => repositoriesByHost.ContainsKey(source.Source))
            .All(source => source.State == PullRequestCoverageStates.Read && source.CollectFrom is null);

    /// <summary>
    /// The candidates among the pull requests of the repositories in <paramref name="repositoriesByHost"/>. A
    /// pull request of a repository that is no longer configured is no candidate, as it is attributed to
    /// nothing: only configured repositories are read and counted.
    /// </summary>
    public static SharedCommitCandidates Of(RawData raw, IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost)
    {
        var configured = raw.PullRequests
            .Where(pullRequest => repositoriesByHost.TryGetValue(pullRequest.Host, out var repositories) && repositories.Contains(pullRequest.Repository, StringComparer.Ordinal))
            .ToDictionary(pullRequest => (pullRequest.Host, pullRequest.Repository, pullRequest.Number));

        // Every stored commit by its SHA, with the pull requests whose history lists it. The commits of a
        // history that is not whole are searched too: what it lists, it holds.
        var holders = raw.PullRequestCommits
            .Where(commit => configured.ContainsKey((commit.Host, commit.Repository, commit.Number)))
            .ToLookup(commit => commit.Sha, commit => configured[(commit.Host, commit.Repository, commit.Number)], StringComparer.Ordinal);
        var candidates = raw.CommitLinks
            .SelectMany(link => holders[link.Sha].Select(pullRequest => (link.IssueId, PullRequest: pullRequest)))
            .Distinct()
            .ToLookup(one => one.IssueId, one => one.PullRequest, StringComparer.Ordinal);
        return new SharedCommitCandidates(
            candidates,
            raw.CommitLinks.ToLookup(link => link.IssueId, link => link.Sha, StringComparer.Ordinal),
            raw.IssueCommitReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal),
            EveryHostHeldWhole(raw, repositoriesByHost) && configured.Values.All(pullRequest => pullRequest.Commits == PullRequestCommitStates.Read));
    }
}
