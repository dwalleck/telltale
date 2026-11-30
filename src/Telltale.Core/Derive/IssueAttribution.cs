using Telltale.Core.Storage;

namespace Telltale.Core.Derive;

/// <summary>
/// Which pull requests are an issue's (GLOSSARY: Issue; owner decision D119). Three routes name an issue for
/// a pull request: an issue key in its source branch name, an issue key in its title, and a link to it among
/// an issue's development links in Jira, which stands for that issue's key. A pull request is attributed to
/// an issue when the keys found for it, by every route taken together, are exactly one key, and that key is a
/// stored issue's. Routes that agree are one attribution of one pull request. With two different keys the
/// routes disagree and the pull request is attributed to neither issue, also when only one of the keys names
/// a stored issue. Attribution is rebuilt at every derive from the stored keys and links and is never a raw fact.
/// </summary>
public sealed class IssueAttribution
{
    private readonly ILookup<string, RawPullRequest> _attributed;
    private readonly IReadOnlySet<string> _namedInAConflict;
    private readonly IReadOnlySet<string> _linkedOutsideScope;
    private readonly IReadOnlySet<string> _linkedToOneNotHeld;
    private readonly ILookup<(string Host, string Repository, long Number), string> _routes;
    private readonly ILookup<string, string> _routesNaming;

    private IssueAttribution(
        ILookup<string, RawPullRequest> attributed,
        IReadOnlySet<string> namedInAConflict,
        IReadOnlySet<string> linkedOutsideScope,
        IReadOnlySet<string> linkedToOneNotHeld,
        ILookup<(string Host, string Repository, long Number), string> routes,
        ILookup<string, string> routesNaming)
    {
        _linkedToOneNotHeld = linkedToOneNotHeld;
        _attributed = attributed;
        _namedInAConflict = namedInAConflict;
        _linkedOutsideScope = linkedOutsideScope;
        _routes = routes;
        _routesNaming = routesNaming;
    }

    /// <summary>The pull requests attributed to the issue with this ID; none when nothing is.</summary>
    public IEnumerable<RawPullRequest> this[string issueId] => _attributed[issueId];

    /// <summary>The routes by which an issue is named for a pull request. For an attributed one they all name its issue.</summary>
    public PullRequestRoutes RoutesOf(RawPullRequest pullRequest)
    {
        var routes = _routes[(pullRequest.Host, pullRequest.Repository, pullRequest.Number)].ToHashSet(StringComparer.Ordinal);
        return new PullRequestRoutes(routes.Contains(IssueKeyRoutes.Branch), routes.Contains(IssueKeyRoutes.Title), routes.Contains(IssueKeyRoutes.JiraLink));
    }

    /// <summary>
    /// The routes by which a pull request of a configured repository names the issue with this ID, each
    /// once, in the order of <see cref="IssueKeyRoutes"/>: its key in a stored pull request's source branch
    /// name, its key in a stored pull request's title, and a pull request Jira lists among its development
    /// links, held by the store or not. A route counts an issue it names whether or not the pull request is
    /// attributed to it (owner decision D146). Naming is not attributing: a pull request that holds another issue's
    /// key as well names both issues and is neither's, and one the store does not hold is the issue's
    /// missing history. So the issues named by some route are those with an attributed pull request and,
    /// beside them, the ones a conflict or a pull request that is not held leaves without one.
    /// </summary>
    public IReadOnlyList<string> RoutesNaming(string issueId)
    {
        var naming = _routesNaming[issueId].ToHashSet(StringComparer.Ordinal);
        return [.. new[] { IssueKeyRoutes.Branch, IssueKeyRoutes.Title, IssueKeyRoutes.JiraLink }.Where(naming.Contains)];
    }

    /// <summary>
    /// Whether Jira lists for the issue a pull request of a configured repository that the store does not
    /// hold: one last active before the host's start date, or one a read has not come to. The issue then has
    /// a pull request of which neither the opening nor the commit history is known, and it may be the one
    /// opened first. Through a key in a branch name or a title the store cannot know of such a pull request;
    /// through a link it does, since it holds the row that names it. Such an issue has no first commit time
    /// (owner decision D136). Only a pull request Jira lists for this issue alone counts: one it lists for two
    /// or more issues is attributed to none of them and is no one's first (owner decision D149).
    /// </summary>
    public bool LinkedToAPullRequestNotHeld(string issueId) => _linkedToOneNotHeld.Contains(issueId);

    /// <summary>
    /// Why an issue that no pull request is attributed to has none, in one of <see cref="FirstCommitReasons"/>.
    /// The reason that says the most stands: a pull request that names the issue and another issue as well is
    /// the issue's evidence all the same, and is shown as conflicting, not assigned; failing that, a pull
    /// request Jira lists for the issue outside the configured repositories, which the tool does not read;
    /// and only then no match at all.
    /// </summary>
    public string ReasonWithout(string issueId) =>
        _namedInAConflict.Contains(issueId) ? FirstCommitReasons.ConflictingAttribution
        : _linkedOutsideScope.Contains(issueId) ? FirstCommitReasons.OutsideScope
        : FirstCommitReasons.NoMatch;

    /// <summary>
    /// The attribution of the pull requests of the repositories in <paramref name="repositoriesByHost"/>. A
    /// pull request of a repository that is no longer configured is attributed to nothing: only configured
    /// repositories are read and counted. A link to such a pull request is a link outside what is read.
    /// </summary>
    public static IssueAttribution Of(RawData raw, IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost)
    {
        bool Configured(string host, string repository) => repositoriesByHost.TryGetValue(host, out var repositories) && repositories.Contains(repository, StringComparer.Ordinal);

        var issuesByKey = raw.Issues.Where(issue => issue.IssueKey is not null).ToLookup(issue => issue.IssueKey!, issue => issue.IssueId, StringComparer.Ordinal);
        var keyOfIssue = raw.Issues.Where(issue => issue.IssueKey is not null).ToDictionary(issue => issue.IssueId, issue => issue.IssueKey!, StringComparer.Ordinal);

        // Every key found for a pull request with the route that found it. A link stands for the key of the
        // issue whose links hold it, so it agrees or disagrees with a branch name or a title like any key.
        var found = raw.PullRequestIssueKeys.Select(key => (PullRequest: (key.Host, key.Repository, key.Number), key.Route, key.IssueKey))
            .Concat(raw.PullRequestLinks.Where(link => keyOfIssue.ContainsKey(link.IssueId)).Select(link => (PullRequest: (link.Host, link.Repository, link.Number), Route: IssueKeyRoutes.JiraLink, IssueKey: keyOfIssue[link.IssueId])))
            .ToLookup(one => one.PullRequest);
        var named = raw.PullRequests
            .Where(pullRequest => Configured(pullRequest.Host, pullRequest.Repository))
            .Select(pullRequest => (PullRequest: pullRequest, Keys: found[(pullRequest.Host, pullRequest.Repository, pullRequest.Number)].Select(one => one.IssueKey).Distinct(StringComparer.Ordinal).ToList()))
            .ToList();
        var attributed = named
            .Where(one => one.Keys.Count == 1)
            .Select(one => (one.PullRequest, Issues: issuesByKey[one.Keys[0]].ToList()))
            .Where(one => one.Issues.Count == 1)
            .ToLookup(one => one.Issues[0], one => one.PullRequest, StringComparer.Ordinal);

        // Jira lists for an issue a pull request of a configured repository, and the store has no such pull
        // request. Listed for one issue, it is that issue's, and its opening and its history are not known
        // (owner decision D136). Listed for two or more, the keys found for it disagree, as they would if the
        // store held it: it is attributed to none of them (owner decisions D119 and D149), so it is no one's
        // first pull request, and each issue it is listed for is named in a conflict.
        var held = raw.PullRequests.Select(pullRequest => (pullRequest.Host, pullRequest.Repository, pullRequest.Number)).ToHashSet();
        var notHeld = raw.PullRequestLinks
            .Where(link => Configured(link.Host, link.Repository) && !held.Contains((link.Host, link.Repository, link.Number)))
            .GroupBy(link => (link.Host, link.Repository, link.Number), link => link.IssueId)
            .Select(listed => listed.Distinct(StringComparer.Ordinal).ToList())
            .ToList();
        var linkedToOneNotHeld = notHeld.Where(issues => issues.Count == 1).SelectMany(issues => issues).ToHashSet(StringComparer.Ordinal);

        // More than one key: the routes disagree. Every stored issue one of the keys names is named in a conflict.
        var namedInAConflict = named
            .Where(one => one.Keys.Count > 1)
            .SelectMany(one => one.Keys.SelectMany(key => issuesByKey[key]))
            .Concat(notHeld.Where(issues => issues.Count > 1).SelectMany(issues => issues))
            .ToHashSet(StringComparer.Ordinal);

        // Jira lists for the issue a pull request of no configured repository: the read of the links found
        // one, or a link it stored is to a repository that was configured then and is not now.
        var linkedOutsideScope = raw.IssueLinkReads.Where(read => read.PullRequestOutsideScope).Select(read => read.IssueId)
            .Concat(raw.PullRequestLinks.Where(link => !Configured(link.Host, link.Repository)).Select(link => link.IssueId))
            .ToHashSet(StringComparer.Ordinal);


        // Which routes name which issue, attributed or not. A key names an issue when it is one stored
        // issue's key: by every route that found it for a stored pull request of a configured repository.
        // A link names its issue also when the store does not hold the pull request, since the row that
        // names it is there; it stands for the issue's key, so it names the issue under the same condition
        // as a key does. A key two stored issues share names neither, by any route, as it attributes to
        // neither: an issue is never named by a route and without a match at once.
        bool NamesOneIssue(string issueId) => keyOfIssue.TryGetValue(issueId, out var key) && issuesByKey[key].Count() == 1;
        var routesNaming = named
            .SelectMany(one => found[(one.PullRequest.Host, one.PullRequest.Repository, one.PullRequest.Number)])
            .Where(one => issuesByKey[one.IssueKey].Count() == 1)
            .Select(one => (IssueId: issuesByKey[one.IssueKey].Single(), one.Route))
            .Concat(raw.PullRequestLinks.Where(link => Configured(link.Host, link.Repository) && NamesOneIssue(link.IssueId)).Select(link => (link.IssueId, Route: IssueKeyRoutes.JiraLink)))
            .ToLookup(one => one.IssueId, one => one.Route, StringComparer.Ordinal);
        return new IssueAttribution(
            attributed,
            namedInAConflict,
            linkedOutsideScope,
            linkedToOneNotHeld,
            found.SelectMany(routes => routes.Select(one => (routes.Key, one.Route))).ToLookup(one => one.Key, one => one.Route),
            routesNaming);
    }
}
