using Telltale.Core.Configuration;
using Telltale.Core.Storage;

namespace Telltale.Core.Derive;

/// <summary>
/// The first-commit evidence (GLOSSARY: First attributed PR commit): for each delivered issue, the earliest
/// commit author time on the pull request that was opened first among its attributed pull requests opened by
/// the delivery moment, set beside the issue's first entry into a work status. It is a second reading beside
/// the board's: nothing here changes a Jira timestamp, a treatment or a cycle time, and nothing above in
/// derive reads it.
/// </summary>
/// <remarks>
/// Which pull requests are an issue's is <see cref="IssueAttribution"/>'s. Which of them is the first, what
/// its history gives and why an issue has no first commit time are decided here. The population is every
/// delivered issue whose type the setting does not leave out, whether or not anything is attributed to it.
/// </remarks>
public static class FirstCommitEvidence
{
    /// <summary>A delivered issue as derive hands it over: when it was delivered, and its first entry into a work status before any treatment (null when it never entered one).</summary>
    public sealed record DeliveredIssue(RawIssue Issue, DateTimeOffset DeliveredAt, DateTimeOffset? FirstWorkEntry);

    /// <summary>
    /// Stops while an issue in the store has no key (owner decision D123): it was fetched before the evidence
    /// was turned on, no branch name can be matched to it, and it would be counted as an issue without a pull
    /// request. A sync does not fetch an old issue again, so only a backfill gives it its key.
    /// </summary>
    public static void RequireIssueKeys(IReadOnlyList<RawIssue> issues)
    {
        var withoutKey = IssuesWithoutKey(issues);
        if (withoutKey > 0)
        {
            throw new UserFacingException(withoutKey == 1
                ? $"{FetchedWithoutKey(withoutKey)} and no pull request can be matched to it. Run backfill to fetch it again. No figures were derived."
                : $"{FetchedWithoutKey(withoutKey)} and no pull request can be matched to them. Run backfill to fetch them again. No figures were derived.");
        }
    }

    /// <summary>How many of <paramref name="issues"/> have no key: with the evidence on, derive stops while there is one (<see cref="RequireIssueKeys"/>).</summary>
    public static int IssuesWithoutKey(IReadOnlyList<RawIssue> issues) => issues.Count(issue => issue.IssueKey is null);

    /// <summary>
    /// What a command that tells the owner to run derive adds while <paramref name="withoutKey"/> issues have
    /// no key and the evidence is on: derive would stop, so the backfill comes first. It follows a refusal
    /// that ends by naming derive, and makes that advice true on this path.
    /// </summary>
    public static string BackfillBeforeDerive(int withoutKey) =>
        $"Before derive, run backfill: {FetchedWithoutKey(withoutKey)}, and derive stops until a backfill has fetched {(withoutKey == 1 ? "it" : "them")}.";

    /// <summary>The start of both messages: how many issues have no key and why.</summary>
    private static string FetchedWithoutKey(int withoutKey) => withoutKey == 1
        ? $"1 issue in the store was fetched before {FirstCommitEvidenceSettings.Name} was turned on, so its key is not stored"
        : $"{withoutKey} issues in the store were fetched before {FirstCommitEvidenceSettings.Name} was turned on, so their keys are not stored";

    /// <summary>
    /// The evidence of every issue in <paramref name="delivered"/> that is not of a type
    /// <paramref name="settings"/> leaves out, and of every pull request attributed to one of them.
    /// </summary>
    public static (IReadOnlyList<FirstCommitIssue> Issues, IReadOnlyList<FirstCommitPullRequest> PullRequests) Of(
        RawData raw,
        FirstCommitEvidenceSettings settings,
        IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost,
        IReadOnlyList<DeliveredIssue> delivered)
    {
        var attributed = IssueAttribution.Of(raw, repositoriesByHost);
        var commits = raw.PullRequestCommits.ToLookup(commit => (commit.Host, commit.Repository, commit.Number));
        var issues = new List<FirstCommitIssue>();
        var pullRequests = new List<FirstCommitPullRequest>();
        foreach (var (issue, deliveredAt, firstWorkEntry) in delivered.Where(one => !settings.ExcludedIssueTypeIds.Contains(one.Issue.IssueTypeId)))
        {
            var its = attributed[issue.IssueId].ToList();

            // Opened by the delivery: at that very moment counts. The first pull request is chosen by when
            // it was opened and by nothing else: not by its commits, its state or its number.
            var openedByDelivery = its.Where(pullRequest => pullRequest.Opened <= deliveredAt).ToList();
            var firstOpened = openedByDelivery.Count == 0 ? [] : openedByDelivery.Where(pullRequest => pullRequest.Opened == openedByDelivery.Min(other => other.Opened)).ToList();
            var first = firstOpened is [var only] ? only : null;

            DateTimeOffset? firstCommit = null;
            string? reason;
            if (its.Count == 0)
            {
                reason = attributed.ReasonWithout(issue.IssueId);
            }
            else if (openedByDelivery.Count == 0)
            {
                reason = FirstCommitReasons.PostDeliveryOnly;
            }
            else if (first is null)
            {
                reason = FirstCommitReasons.AmbiguousFirstPullRequest;
            }
            else if (first.Commits != PullRequestCommitStates.Read)
            {
                reason = FirstCommitReasons.MissingHistory;
            }
            else
            {
                firstCommit = EarliestCommit(first, commits);
                reason = firstCommit is null ? FirstCommitReasons.UnusableDate : null;
            }

            issues.Add(new FirstCommitIssue(
                issue.IssueId,
                firstWorkEntry,
                AttributedPullRequests: its.Count,
                OpenedByDelivery: openedByDelivery.Count,
                firstCommit,
                reason,

                // Kept as it is and flagged: a commit written before the issue existed is not moved to its creation.
                CommitPredatesCreation: firstCommit < issue.Created,

                // Only a pair is compared: neither side is ever filled in from the other.
                OffsetDays: firstCommit is { } commit && firstWorkEntry is { } entry ? (commit - entry) / TimeSpan.FromDays(1) : null));

            pullRequests.AddRange(its.Select(pullRequest => new FirstCommitPullRequest(
                pullRequest.Host,
                pullRequest.Repository,
                pullRequest.Number,
                issue.IssueId,
                pullRequest.Opened,
                OpenedAfterDelivery: pullRequest.Opened > deliveredAt,
                pullRequest.Commits,
                EarliestCommit(pullRequest, commits),
                Selected: ReferenceEquals(pullRequest, first))
            { Routes = attributed.RoutesOf(pullRequest) }));
        }

        return (issues, pullRequests);
    }

    /// <summary>
    /// The earliest author time of a pull request's commits, or null when its history does not give one: it
    /// was not read whole (<see cref="PullRequestCommitStates"/>), it lists no commit, or a commit has no
    /// author time, and then none is taken over the rest (owner decision D127).
    /// </summary>
    private static DateTimeOffset? EarliestCommit(RawPullRequest pullRequest, ILookup<(string Host, string Repository, long Number), RawPullRequestCommit> commits)
    {
        var its = commits[(pullRequest.Host, pullRequest.Repository, pullRequest.Number)].ToList();
        return pullRequest.Commits == PullRequestCommitStates.Read && its.Count > 0 && its.All(commit => commit.Authored is not null)
            ? its.Min(commit => commit.Authored)
            : null;
    }

    /// <summary>
    /// What the store holds of each source of the evidence: one row per configured pull request host, in the
    /// order they are configured, and after them one for Jira's development links
    /// (<see cref="FirstCommitSources.JiraDevelopmentLinks"/>). A host's last collection decides first (never
    /// read, or failed). A host that was read is read in part while a configured repository is not among
    /// those that read went through, or while that read did not look at branch names for issue keys
    /// (<see cref="RawPullRequestHost.IssueKeysRead"/>). Each host's row carries the start date its pull
    /// requests were collected under, which is a matter of the sprint and is applied by the view.
    /// <para>
    /// Jira's links are likewise never read, or failed at their last read; and read in part while the store
    /// does not hold some issue's links as they are now (<see cref="RawIssueLinkRead.IsCurrentFor"/>): they
    /// could not be read for that issue, or the issue was fetched or changed since they were.
    /// </para>
    /// </summary>
    public static IReadOnlyList<FirstCommitSource> Sources(RawData raw, IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost)
    {
        var hosts = raw.PullRequestHosts.ToDictionary(host => host.Host, StringComparer.Ordinal);
        var linkReads = raw.IssueLinkReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);
        return
        [
            .. repositoriesByHost.Keys.Select((host, index) => new FirstCommitSource(
                host,
                index + 1,
                hosts.GetValueOrDefault(host) switch
                {
                    null => PullRequestCoverageStates.NotRead,
                    { State: not PullRequestHostStates.Read } => PullRequestCoverageStates.FailedRead,
                    { IssueKeysRead: false } => PullRequestCoverageStates.Partial,
                    { Repositories: { } read } when repositoriesByHost[host].Except(read, StringComparer.Ordinal).Any() => PullRequestCoverageStates.Partial,
                    _ => PullRequestCoverageStates.Read,
                },
                hosts.GetValueOrDefault(host)?.CollectFrom)),
            new FirstCommitSource(
                FirstCommitSources.JiraDevelopmentLinks,
                repositoriesByHost.Count + 1,
                raw.DevelopmentLinkSource switch
                {
                    null => PullRequestCoverageStates.NotRead,
                    { State: not LinkReadStates.Read } => PullRequestCoverageStates.FailedRead,
                    _ when raw.Issues.Any(issue => !linkReads.TryGetValue(issue.IssueId, out var read) || !read.IsCurrentFor(issue)) => PullRequestCoverageStates.Partial,
                    _ => PullRequestCoverageStates.Read,
                },
                CollectFrom: null),
        ];
    }
}
