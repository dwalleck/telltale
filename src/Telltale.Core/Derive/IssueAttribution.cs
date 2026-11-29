using Telltale.Core.Storage;

namespace Telltale.Core.Derive;

/// <summary>
/// Which pull requests are an issue's (GLOSSARY: Issue; owner decision D119). A pull request is attributed to
/// an issue when the keys found for it, by every route taken together, are exactly one key, and that key is a
/// stored issue's. With two different keys the routes disagree and the pull request is attributed to neither
/// issue, also when only one of the keys names a stored issue. Attribution is rebuilt at every derive from the
/// stored keys and is never a raw fact.
/// </summary>
public static class IssueAttribution
{
    /// <summary>
    /// The attributed pull requests of the repositories in <paramref name="repositoriesByHost"/>, by the ID
    /// of the issue each is attributed to. A pull request of a repository that is no longer configured is
    /// attributed to nothing: only configured repositories are read and counted.
    /// </summary>
    public static ILookup<string, RawPullRequest> Of(RawData raw, IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost)
    {
        var issuesByKey = raw.Issues.Where(issue => issue.IssueKey is not null).ToLookup(issue => issue.IssueKey!, issue => issue.IssueId, StringComparer.Ordinal);
        var keysFound = raw.PullRequestIssueKeys.ToLookup(found => (found.Host, found.Repository, found.Number), found => found.IssueKey);
        return raw.PullRequests
            .Where(pullRequest => repositoriesByHost.TryGetValue(pullRequest.Host, out var repositories) && repositories.Contains(pullRequest.Repository, StringComparer.Ordinal))
            .Select(pullRequest => (PullRequest: pullRequest, Keys: keysFound[(pullRequest.Host, pullRequest.Repository, pullRequest.Number)].Distinct(StringComparer.Ordinal).ToList()))
            .Where(found => found.Keys.Count == 1)
            .Select(found => (found.PullRequest, Issues: issuesByKey[found.Keys[0]].ToList()))
            .Where(found => found.Issues.Count == 1)
            .ToLookup(found => found.Issues[0], found => found.PullRequest, StringComparer.Ordinal);
    }
}
