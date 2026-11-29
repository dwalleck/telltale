using Telltale.Core.Storage;

namespace Telltale.Core.Derive;

/// <summary>
/// Which pull requests are an issue's (GLOSSARY: Issue; owner decision D119). A pull request is attributed to
/// an issue when the keys found for it, by every route taken together, are exactly one key, and that key is a
/// stored issue's. With two different keys the routes disagree and the pull request is attributed to neither
/// issue, also when only one of the keys names a stored issue. Attribution is rebuilt at every derive from the
/// stored keys and is never a raw fact.
/// </summary>
public sealed class IssueAttribution
{
    private readonly ILookup<string, RawPullRequest> _attributed;
    private readonly IReadOnlySet<string> _namedInAConflict;
    private readonly ILookup<(string Host, string Repository, long Number), string> _routes;

    private IssueAttribution(ILookup<string, RawPullRequest> attributed, IReadOnlySet<string> namedInAConflict, ILookup<(string Host, string Repository, long Number), string> routes)
    {
        _attributed = attributed;
        _namedInAConflict = namedInAConflict;
        _routes = routes;
    }

    /// <summary>The pull requests attributed to the issue with this ID; none when nothing is.</summary>
    public IEnumerable<RawPullRequest> this[string issueId] => _attributed[issueId];

    /// <summary>The routes by which keys were found for a pull request. For an attributed one they all name its issue.</summary>
    public PullRequestRoutes RoutesOf(RawPullRequest pullRequest)
    {
        var routes = _routes[(pullRequest.Host, pullRequest.Repository, pullRequest.Number)].ToHashSet(StringComparer.Ordinal);
        return new PullRequestRoutes(routes.Contains(IssueKeyRoutes.Branch), routes.Contains(IssueKeyRoutes.Title), JiraLink: false);
    }

    /// <summary>
    /// Why an issue that no pull request is attributed to has none, in one of <see cref="FirstCommitReasons"/>.
    /// A pull request that names the issue and another issue as well is the issue's evidence all the same,
    /// and is shown as conflicting: it is not assigned, and the issue is not one without any pull request.
    /// </summary>
    public string ReasonWithout(string issueId) =>
        _namedInAConflict.Contains(issueId) ? FirstCommitReasons.ConflictingAttribution : FirstCommitReasons.NoMatch;

    /// <summary>
    /// The attribution of the pull requests of the repositories in <paramref name="repositoriesByHost"/>. A
    /// pull request of a repository that is no longer configured is attributed to nothing: only configured
    /// repositories are read and counted.
    /// </summary>
    public static IssueAttribution Of(RawData raw, IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost)
    {
        var issuesByKey = raw.Issues.Where(issue => issue.IssueKey is not null).ToLookup(issue => issue.IssueKey!, issue => issue.IssueId, StringComparer.Ordinal);
        var keysFound = raw.PullRequestIssueKeys.ToLookup(found => (found.Host, found.Repository, found.Number), found => found.IssueKey);
        var named = raw.PullRequests
            .Where(pullRequest => repositoriesByHost.TryGetValue(pullRequest.Host, out var repositories) && repositories.Contains(pullRequest.Repository, StringComparer.Ordinal))
            .Select(pullRequest => (PullRequest: pullRequest, Keys: keysFound[(pullRequest.Host, pullRequest.Repository, pullRequest.Number)].Distinct(StringComparer.Ordinal).ToList()))
            .ToList();
        var attributed = named
            .Where(found => found.Keys.Count == 1)
            .Select(found => (found.PullRequest, Issues: issuesByKey[found.Keys[0]].ToList()))
            .Where(found => found.Issues.Count == 1)
            .ToLookup(found => found.Issues[0], found => found.PullRequest, StringComparer.Ordinal);

        // More than one key: the routes disagree. Every stored issue one of the keys names is named in a conflict.
        var namedInAConflict = named
            .Where(found => found.Keys.Count > 1)
            .SelectMany(found => found.Keys.SelectMany(key => issuesByKey[key]))
            .ToHashSet(StringComparer.Ordinal);
        return new IssueAttribution(attributed, namedInAConflict, raw.PullRequestIssueKeys.ToLookup(found => (found.Host, found.Repository, found.Number), found => found.Route));
    }
}
