using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Telltale.Pipeline.Tests.Harness;

/// <summary>
/// One thing an issue's Development panel lists, as a synthetic link: a pull request, a branch, or a commit
/// in a repository, from one connected tool (<see cref="InstanceType"/>). <see cref="Url"/> is the address
/// Jira gives for it; for a commit it is the address of the repository the commit is in. The title, the
/// branch names, the people a pull request's or a commit's record names, a commit's message and the paths of
/// the files it changed are text that may never be stored.
/// </summary>
public sealed record FakeDevelopmentLink(string Kind, string Url, string InstanceType)
{
    public const string PullRequest = "pullrequest";
    public const string Branch = "branch";
    public const string Repository = "repository";

    public const string AuthorName = "Fake Link Author";
    public const string ReviewerName = "Fake Link Reviewer";

    /// <summary>The addresses of the pictures of the people a record names, as Jira repeats them.</summary>
    public const string AuthorAvatar = "https://avatars.example.invalid/fake-link-author";
    public const string ReviewerAvatar = "https://avatars.example.invalid/fake-link-reviewer";

    /// <summary>The name Jira gives the repository a linked branch or commit is in.</summary>
    public const string RepositoryName = "fake-linked-repository";

    /// <summary>The message of every linked commit, as Jira repeats it.</summary>
    public const string CommitMessage = "Synthetic message of a linked commit that must never be stored";

    /// <summary>The path of the file every linked commit changed, as Jira repeats it.</summary>
    public const string CommitFilePath = "src/fake-linked-file-that-must-never-be-stored.cs";

    /// <summary>The commit a repository is listed for when a test names none: forty hexadecimal digits no pull request of a fixture has.</summary>
    public const string CommitOfALinkedRepository = "5ad0000000000000000000000000000000000fff";

    /// <summary>The SHA of the commit that names the issue, for a link of the kind <see cref="Repository"/>.</summary>
    public string Sha { get; init; } = CommitOfALinkedRepository;

    /// <summary>The pull request's title as Jira repeats it.</summary>
    public string Title => $"Synthetic title of the linked pull request at {Url} that must never be stored";

    /// <summary>The pull request's source branch, or the linked branch, as Jira repeats it.</summary>
    public string BranchName => $"fake-linked-branch-{Url.Split('/')[^1]}-that-must-never-be-stored";
}

/// <summary>
/// The development links of an issue, as the endpoint behind Jira's Development panel serves them
/// (<c>rest/dev-status/latest/issue/summary</c> and <c>.../detail</c>; owner decision D121). Atlassian treats
/// the endpoint as internal and publishes no description of it. The shapes here are written from three
/// sources, and nothing else confirms them:
/// <list type="bullet">
/// <item>the names in Atlassian's own issue JRACLOUD-86769: <c>errors</c>, <c>configErrors</c> and
/// <c>summary</c>, with a kind's <c>overall</c> count and its <c>byInstanceType</c>, and in a detail answer
/// <c>detail</c> with <c>branches</c>, <c>pullRequests</c>, <c>repositories</c> and <c>_instance</c>;</item>
/// <item>the fields of a pull request record that the research ticket of this spec lists as observed;</item>
/// <item>its observation that a detail request under an <c>applicationType</c> the issue's summary does not
/// name is answered with an empty list, HTTP 200 and no error;</item>
/// <item>for the commits Jira lists (<c>dataType=repository</c>), the example answer in Atlassian's knowledge
/// base article "Access Git Repo Commit Data via Jira REST API in Development Panel", which is written for
/// Data Center: <c>detail[].repositories[]</c> with <c>name</c>, <c>url</c> and <c>commits[]</c>, and a
/// commit with <c>id</c> (the whole SHA), <c>displayId</c> (its first seven digits), <c>authorTimestamp</c>,
/// <c>url</c>, <c>author</c> (<c>name</c>, <c>avatar</c>), <c>fileCount</c>, <c>merge</c>, <c>message</c>
/// and <c>files[]</c> (<c>path</c>, <c>url</c>, <c>changeType</c>, <c>linesAdded</c>,
/// <c>linesRemoved</c>). JRACLOUD-86769 shows the same members on a branch's <c>lastCommit</c> in Cloud and
/// says of <c>dataType=repository</c> only that it "returns repository and commits". What the summary's
/// count of the kind <c>repository</c> counts is not said anywhere: here it is the commits.</item>
/// </list>
/// An issue without links answers with counts of zero.
/// </summary>
public sealed partial class FakeJira
{
    /// <summary>The instance type the summary names for the connected GitHub: an identifier of an app, with the dots and the hyphen such identifiers have.</summary>
    public const string GitHubInstanceType = "fake-oAuth.github.integration.synthetic";

    /// <summary>The instance type of another connected tool, whose pull requests are of no configured repository.</summary>
    public const string OtherInstanceType = "fake-other-tool";

    public const string DevelopmentSummaryPath = "/rest/dev-status/latest/issue/summary";
    public const string DevelopmentDetailPath = "/rest/dev-status/latest/issue/detail";

    private readonly Dictionary<string, List<FakeDevelopmentLink>> _developmentLinks = [];

    /// <summary>The issue's Development panel lists the pull request at <paramref name="url"/>, from the connected GitHub unless another tool is named.</summary>
    public FakeDevelopmentLink LinkPullRequest(string issueKey, string url, string instanceType = GitHubInstanceType) =>
        Link(issueKey, new FakeDevelopmentLink(FakeDevelopmentLink.PullRequest, url, instanceType));

    /// <summary>The issue's Development panel lists a branch: no pull request.</summary>
    public FakeDevelopmentLink LinkBranch(string issueKey, string url, string instanceType = GitHubInstanceType) =>
        Link(issueKey, new FakeDevelopmentLink(FakeDevelopmentLink.Branch, url, instanceType));

    /// <summary>The issue's Development panel lists a repository (a commit in it names the issue, <see cref="FakeDevelopmentLink.CommitOfALinkedRepository"/>): no pull request.</summary>
    public FakeDevelopmentLink LinkRepository(string issueKey, string url, string instanceType = GitHubInstanceType) =>
        Link(issueKey, new FakeDevelopmentLink(FakeDevelopmentLink.Repository, url, instanceType));

    /// <summary>
    /// The issue's Development panel lists the commit <paramref name="sha"/>, in the repository at
    /// <paramref name="repositoryUrl"/>: the synthetic GitHub's own unless another is named. Commits of one
    /// repository and one tool are one repository record with several commits.
    /// </summary>
    public FakeDevelopmentLink LinkCommit(string issueKey, string sha, string repositoryUrl = FakeGitHub.RepositoryWebUrl, string instanceType = GitHubInstanceType) =>
        Link(issueKey, new FakeDevelopmentLink(FakeDevelopmentLink.Repository, repositoryUrl, instanceType) { Sha = sha });

    /// <summary>Takes every development link off the issue, as when its pull requests are unlinked.</summary>
    public void Unlink(string issueKey)
    {
        lock (_gate)
        {
            _developmentLinks.Remove(IdOf(issueKey));
        }
    }

    private FakeDevelopmentLink Link(string issueKey, FakeDevelopmentLink link)
    {
        lock (_gate)
        {
            var id = _idsByKey[issueKey];
            if (!_developmentLinks.TryGetValue(id, out var links))
            {
                _developmentLinks[id] = links = [];
            }

            links.Add(link);
            return link;
        }
    }

    /// <summary>Every development link served, of every issue.</summary>
    public IReadOnlyList<FakeDevelopmentLink> DevelopmentLinks
    {
        get
        {
            lock (_gate)
            {
                return [.. _developmentLinks.Values.SelectMany(links => links)];
            }
        }
    }

    /// <summary>The IDs of the issues whose development summary was asked for, in the order asked, once for each request.</summary>
    public IReadOnlyList<string> DevelopmentSummariesAskedFor =>
        [.. Handler.Requests.Where(request => request.Path == DevelopmentSummaryPath).Select(request => request.Query["issueId"])];

    /// <summary>The detail requests made, each as issue ID, application type and data type, in the order asked.</summary>
    public IReadOnlyList<string> DevelopmentDetailsAskedFor =>
        [.. Handler.Requests.Where(request => request.Path == DevelopmentDetailPath).Select(request => $"{request.Query["issueId"]} {request.Query["applicationType"]} {request.Query["dataType"]}")];

    /// <summary>
    /// Whether the run asking has the first-commit evidence turned on. The endpoint behind the Development
    /// panel is answered only then: with the setting off nothing may be asked of it (owner decision D117), so
    /// a request for it then has no route and fails the test. The harness says it for each run
    /// (<see cref="PipelineHarness.FirstCommitEvidenceOn"/>); a site made without one never answers it.
    /// </summary>
    public Func<bool> ServesFirstCommitEvidence { get; set; } = () => false;

    private void AddDevelopmentRoutes() => Handler
        .On(HttpMethod.Get, DevelopmentSummaryPath, _ => ServesFirstCommitEvidence(), request => DevelopmentAnswer(request, DevelopmentSummary))
        .On(HttpMethod.Get, DevelopmentDetailPath, _ => ServesFirstCommitEvidence(), request => DevelopmentAnswer(request, links => DevelopmentDetail(request, links)));

    /// <summary>Answers for the issue the request names by its ID; an ID the site does not have is not found.</summary>
    private HttpResponseMessage DevelopmentAnswer(StubRequest request, Func<IReadOnlyList<FakeDevelopmentLink>, JsonObject> answer)
    {
        var issueId = request.Query.GetValueOrDefault("issueId");
        IReadOnlyList<FakeDevelopmentLink> links;
        lock (_gate)
        {
            if (_issues.All(issue => issue.Id != issueId))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent("""{"errorMessages":["Synthetic message that the issue does not exist"],"errors":{}}""", Encoding.UTF8, "application/json"),
                };
            }

            links = [.. _developmentLinks.GetValueOrDefault(issueId!, [])];
        }

        return Respond(answer(links));
    }

    private static JsonObject DevelopmentSummary(IReadOnlyList<FakeDevelopmentLink> links)
    {
        JsonObject Kind(string kind, JsonObject overall)
        {
            var ofKind = links.Where(link => link.Kind == kind).ToList();
            overall["count"] = ofKind.Count;
            overall["lastUpdated"] = ofKind.Count == 0 ? null : "2026-01-08T23:00:00.000+0000";
            overall["dataType"] = kind;
            return new JsonObject
            {
                ["overall"] = overall,
                ["byInstanceType"] = new JsonObject(ofKind.GroupBy(link => link.InstanceType, StringComparer.Ordinal)
                    .Select(type => KeyValuePair.Create(type.Key, (JsonNode?)new JsonObject { ["count"] = type.Count(), ["name"] = $"Fake {type.Key}" }))),
            };
        }

        var pullRequests = links.Count(link => link.Kind == FakeDevelopmentLink.PullRequest);
        return new JsonObject
        {
            ["errors"] = new JsonArray(),
            ["configErrors"] = new JsonArray(),
            ["summary"] = new JsonObject
            {
                [FakeDevelopmentLink.PullRequest] = Kind(FakeDevelopmentLink.PullRequest, new JsonObject { ["stateCount"] = pullRequests, ["state"] = pullRequests == 0 ? null : "MERGED", ["open"] = false }),
                ["build"] = Kind("build", new JsonObject { ["failedBuildCount"] = 0, ["successfulBuildCount"] = 0, ["unknownBuildCount"] = 0 }),
                ["review"] = Kind("review", new JsonObject { ["stateCount"] = 0, ["state"] = null, ["completed"] = false }),
                ["deployment-environment"] = Kind("deployment-environment", new JsonObject { ["topEnvironments"] = new JsonArray(), ["showProjects"] = false, ["successfulCount"] = 0 }),
                [FakeDevelopmentLink.Repository] = Kind(FakeDevelopmentLink.Repository, []),
                [FakeDevelopmentLink.Branch] = Kind(FakeDevelopmentLink.Branch, []),
            },
        };
    }

    /// <summary>
    /// The records of one kind from one connected tool. An application type the issue's summary does not name
    /// for that kind is answered with an empty list and no error, as the real site is said to: it is the
    /// summary that says which type to ask under.
    /// </summary>
    private static JsonObject DevelopmentDetail(StubRequest request, IReadOnlyList<FakeDevelopmentLink> links)
    {
        var type = request.Query.GetValueOrDefault("applicationType");
        var kind = request.Query.GetValueOrDefault("dataType");
        var asked = links.Where(link => link.InstanceType == type && link.Kind == kind).ToList();
        var detail = new JsonArray();
        if (asked.Count > 0)
        {
            detail.Add(new JsonObject
            {
                // A pull request's own branch is listed beside it, and a linked branch when branches are asked for.
                ["branches"] = new JsonArray([.. asked.Where(link => link.Kind != FakeDevelopmentLink.Repository).Select(BranchRecord)]),
                ["pullRequests"] = new JsonArray([.. asked.Where(link => link.Kind == FakeDevelopmentLink.PullRequest).Select(PullRequestRecord)]),
                ["repositories"] = new JsonArray([.. asked.Where(link => link.Kind == FakeDevelopmentLink.Repository).GroupBy(link => link.Url, StringComparer.Ordinal).Select(RepositoryRecord)]),
                ["_instance"] = new JsonObject { ["name"] = $"Fake {type}", ["baseUrl"] = "https://tool.example.invalid", ["type"] = type, ["id"] = type, ["typeName"] = $"Fake {type}", ["singleInstance"] = true },
            });
        }

        return new JsonObject { ["errors"] = new JsonArray(), ["detail"] = detail };
    }

    private static JsonNode? PullRequestRecord(FakeDevelopmentLink link) => new JsonObject
    {
        ["author"] = new JsonObject { ["name"] = FakeDevelopmentLink.AuthorName, ["avatar"] = FakeDevelopmentLink.AuthorAvatar },
        ["id"] = "#" + link.Url.Split('/')[^1],
        ["name"] = link.Title,
        ["commentCount"] = 2,
        ["source"] = new JsonObject { ["branch"] = link.BranchName, ["url"] = $"{RepositoryUrl(link)}/tree/{link.BranchName}" },
        ["destination"] = new JsonObject { ["branch"] = "main", ["url"] = $"{RepositoryUrl(link)}/tree/main" },
        ["reviewers"] = new JsonArray(new JsonObject { ["name"] = FakeDevelopmentLink.ReviewerName, ["avatar"] = FakeDevelopmentLink.ReviewerAvatar, ["approved"] = true }),
        ["status"] = "MERGED",
        ["url"] = link.Url,
        ["lastUpdate"] = "2026-01-08T23:00:00.000+0000",
        ["repositoryId"] = "880011",
        ["repositoryName"] = string.Join('/', new Uri(RepositoryUrl(link)).Segments.Skip(1)).Trim('/'),
        ["repositoryUrl"] = RepositoryUrl(link),
    };

    private static JsonNode? BranchRecord(FakeDevelopmentLink link) => new JsonObject
    {
        ["name"] = link.BranchName,
        ["url"] = link.Kind == FakeDevelopmentLink.Branch ? link.Url : $"{RepositoryUrl(link)}/tree/{link.BranchName}",
        ["createPullRequestUrl"] = $"{RepositoryUrl(link)}/compare/{link.BranchName}",
        ["repository"] = new JsonObject { ["name"] = FakeDevelopmentLink.RepositoryName, ["url"] = RepositoryUrl(link) },
        ["lastCommit"] = CommitRecord(RepositoryUrl(link), FakeDevelopmentLink.CommitOfALinkedRepository),
    };

    /// <summary>One repository with the commits in it that name the issue, as the knowledge base article's example gives a repository.</summary>
    private static JsonNode? RepositoryRecord(IGrouping<string, FakeDevelopmentLink> commits) => new JsonObject
    {
        ["name"] = FakeDevelopmentLink.RepositoryName,
        ["url"] = commits.Key,
        ["commits"] = new JsonArray([.. commits.Select(link => CommitRecord(commits.Key, link.Sha))]),
    };

    private static JsonObject CommitRecord(string repositoryUrl, string sha) => new()
    {
        ["id"] = sha,
        ["displayId"] = sha[..Math.Min(7, sha.Length)],
        ["authorTimestamp"] = "2026-01-06T16:00:00.000+0000",
        ["url"] = $"{repositoryUrl}/commit/{sha}",
        ["author"] = new JsonObject { ["name"] = FakeDevelopmentLink.AuthorName, ["avatar"] = FakeDevelopmentLink.AuthorAvatar },
        ["fileCount"] = 1,
        ["merge"] = false,
        ["message"] = FakeDevelopmentLink.CommitMessage,
        ["files"] = new JsonArray(new JsonObject
        {
            ["path"] = FakeDevelopmentLink.CommitFilePath,
            ["url"] = $"{repositoryUrl}/blob/{sha}/{FakeDevelopmentLink.CommitFilePath}",
            ["changeType"] = "MODIFIED",
            ["linesAdded"] = 3,
            ["linesRemoved"] = 1,
        }),
    };

    /// <summary>The address of the repository a link is in: a pull request's address without its last two steps, any other link's as it is.</summary>
    private static string RepositoryUrl(FakeDevelopmentLink link) =>
        link.Kind == FakeDevelopmentLink.PullRequest ? string.Join('/', link.Url.Split('/')[..^2]) : link.Url.Split("/tree/")[0];
}
