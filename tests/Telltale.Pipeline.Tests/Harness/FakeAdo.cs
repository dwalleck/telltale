using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Telltale.Pipeline.Tests.Harness;

/// <summary>A synthetic Azure DevOps identity. Its ID and names may never reach the database, a report or a log.</summary>
public sealed record FakeAdoIdentity(string Id, string DisplayName, string UniqueName);

/// <summary>Synthetic Azure DevOps identities: invented people, a scanner account that only ever acts as a bot, and the service identity that writes system threads.</summary>
public static class AdoIdentities
{
    public static readonly FakeAdoIdentity AuthorOne = new("a0000001-0000-4000-8000-00000000f001", "Fake Ado Author One", "fake.ado.author.one@example.invalid");
    public static readonly FakeAdoIdentity AuthorTwo = new("a0000002-0000-4000-8000-00000000f002", "Fake Ado Author Two", "fake.ado.author.two@example.invalid");
    public static readonly FakeAdoIdentity AuthorThree = new("a0000003-0000-4000-8000-00000000f003", "Fake Ado Author Three", "fake.ado.author.three@example.invalid");
    public static readonly FakeAdoIdentity AuthorFour = new("a0000004-0000-4000-8000-00000000f004", "Fake Ado Author Four", "fake.ado.author.four@example.invalid");
    public static readonly FakeAdoIdentity AuthorFive = new("a0000005-0000-4000-8000-00000000f005", "Fake Ado Author Five", "fake.ado.author.five@example.invalid");
    public static readonly FakeAdoIdentity Reviewer = new("a0000011-0000-4000-8000-00000000f011", "Fake Ado Reviewer One", "fake.ado.reviewer.one@example.invalid");

    /// <summary>The account the configuration designates as automation, by its ID.</summary>
    public static readonly FakeAdoIdentity Scanner = new("a0000031-0000-4000-8000-00000000f031", "Fake Ado Scanner", "fake.ado.scanner@example.invalid");

    /// <summary>The identity system threads are written under when the fixture does not say otherwise.</summary>
    public static readonly FakeAdoIdentity Service = new("a0000041-0000-4000-8000-00000000f041", "Fake Ado Service", "fake.ado.service@example.invalid");

    public static IReadOnlyList<FakeAdoIdentity> Authors { get; } = [AuthorOne, AuthorTwo, AuthorThree, AuthorFour, AuthorFive];

    public static IReadOnlyList<FakeAdoIdentity> All { get; } = [.. Authors, Reviewer, Scanner, Service];
}

/// <summary>One comment of a synthetic thread. <see cref="Type"/> is Azure DevOps's comment type: <c>text</c> or <c>system</c>.</summary>
public sealed record FakeAdoComment(int Id, FakeAdoIdentity? By, DateTimeOffset At, string Type, string Content, bool Deleted = false);

/// <summary>
/// One thread of a synthetic pull request: comments on a file (<see cref="FilePath"/> set), general
/// conversation (neither set), or a system thread that records a vote (<see cref="Vote"/> set, with
/// <see cref="VotedBy"/> the reviewer who voted).
/// </summary>
public sealed record FakeAdoThread(int Id, DateTimeOffset At, string? FilePath, IReadOnlyList<FakeAdoComment> Comments, string? Vote = null, FakeAdoIdentity? VotedBy = null);

/// <summary>
/// One commit of a synthetic Azure DevOps pull request, as the list of a pull request's commits gives it
/// (<c>GitCommitRef</c>). Git keeps two times for a commit: <see cref="Authored"/>, when the change was
/// written, and <see cref="Committed"/>, when the commit object was made (a rebase or an amend moves it).
/// <see cref="Authored"/> is null for a commit the host gives without an author date: an author that has no
/// date, or, with <see cref="WithoutAuthor"/>, no author at all (the member is left out). The names, the
/// addresses and the comment (Azure DevOps's word for the message) are text that may never be stored.
/// </summary>
public sealed record FakeAdoCommit(string Sha, DateTimeOffset? Authored, DateTimeOffset Committed, string Comment)
{
    /// <summary>The host leaves the commit's Git author out, as it leaves out other members that are not set.</summary>
    public bool WithoutAuthor { get; init; }

    public const string AuthorName = "Fake Ado Commit Author";
    public const string AuthorEmail = "fake.ado.commit.author@example.invalid";
    public const string CommitterName = "Fake Ado Committer";
    public const string CommitterEmail = "fake.ado.committer@example.invalid";
}

/// <summary>A synthetic Azure DevOps pull request, built fluently. Its title, branch, description, file paths and comment texts may never be stored.</summary>
public sealed class FakeAdoPullRequest(FakeAdo ado, int number, FakeAdoIdentity? author, DateTimeOffset opened, string repository = FakeAdo.Repository)
{
    private string? _title;
    private string? _branch;

    public int Number => number;

    /// <summary>The repository the pull request is of, as the configuration names it: project and repository.</summary>
    public string Repository => repository;

    public FakeAdoIdentity? Author => author;

    public DateTimeOffset Opened => opened;

    /// <summary>Azure DevOps's status: <c>active</c>, <c>completed</c> or <c>abandoned</c>.</summary>
    public string Status { get; private set; } = "active";

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>The title: a fixed text that holds no issue key, unless the test gives one (<see cref="Titled"/>).</summary>
    public string Title => _title ?? $"Synthetic title of Azure DevOps pull request {number} that must never be stored";

    /// <summary>The source branch as the list gives it (<c>sourceRefName</c>): a ref, <c>refs/heads/</c> and the branch's name.</summary>
    public string Branch => $"refs/heads/{BranchName}";

    /// <summary>The source branch's name: a fixed name that holds no issue key, unless the test gives one (<see cref="OnBranch"/>).</summary>
    public string BranchName => _branch ?? $"fake-ado-branch-{number}-that-must-never-be-stored";

    /// <summary>The commits the host lists for the pull request, in the order they were added.</summary>
    public List<FakeAdoCommit> Commits { get; } = [];

    public string FilePath => $"/src/fake-ado-file-{number}-that-must-never-be-stored.cs";

    public List<FakeAdoThread> Threads { get; } = [];

    /// <summary>The reviewer records of the pull request itself: each reviewer's current vote, which has no time.</summary>
    public Dictionary<FakeAdoIdentity, int> CurrentVotes { get; } = [];

    /// <summary>The pull request's source branch is named <paramref name="branch"/> (the host gives it as <c>refs/heads/</c> and the name), for a test about what a branch name holds.</summary>
    public FakeAdoPullRequest OnBranch(string branch)
    {
        _branch = branch;
        return this;
    }

    /// <summary>The pull request's title is <paramref name="title"/>, for a test about what a title holds.</summary>
    public FakeAdoPullRequest Titled(string title)
    {
        _title = title;
        return this;
    }

    /// <summary>
    /// A commit of the pull request, written at <paramref name="authored"/> and committed at
    /// <paramref name="committed"/> (the same moment when left out). Nothing in the list of pull requests
    /// says that a commit arrived.
    /// </summary>
    public FakeAdoPullRequest Commit(string sha, DateTimeOffset? authored, DateTimeOffset? committed = null)
    {
        Commits.Add(new FakeAdoCommit(sha, authored, committed ?? authored ?? opened, $"Synthetic comment {Commits.Count + 1} of Azure DevOps pull request {number} that must never be stored"));
        return this;
    }

    /// <summary>A commit of the pull request that the host gives with no Git author at all, committed at <paramref name="committed"/>.</summary>
    public FakeAdoPullRequest CommitWithoutAuthor(string sha, DateTimeOffset committed)
    {
        Commits.Add(new FakeAdoCommit(sha, null, committed, $"Synthetic comment {Commits.Count + 1} of Azure DevOps pull request {number} that must never be stored") { WithoutAuthor = true });
        return this;
    }

    /// <summary>Completed: Azure DevOps's word for merged.</summary>
    public FakeAdoPullRequest Completed(DateTimeOffset at)
    {
        (Status, ClosedAt) = ("completed", at);
        return this;
    }

    /// <summary>Abandoned: closed without a merge.</summary>
    public FakeAdoPullRequest Abandoned(DateTimeOffset at)
    {
        (Status, ClosedAt) = ("abandoned", at);
        return this;
    }

    /// <summary>An abandoned pull request made active again: the list gives it no closing time any more, and does not say when it was reactivated.</summary>
    public FakeAdoPullRequest Reactivated()
    {
        (Status, ClosedAt) = ("active", null);
        return this;
    }

    /// <summary>A text comment on a file, in a thread of its own.</summary>
    public FakeAdoPullRequest FileComment(FakeAdoIdentity? by, DateTimeOffset at, bool deleted = false)
    {
        var id = ado.NextThreadId();
        Threads.Add(new FakeAdoThread(id, at, FilePath, [new FakeAdoComment(1, by, at, "text", Content(id), deleted)]));
        return this;
    }

    /// <summary>A text comment on the pull request as a whole: general conversation, on no file.</summary>
    public FakeAdoPullRequest Comment(FakeAdoIdentity by, DateTimeOffset at)
    {
        var id = ado.NextThreadId();
        Threads.Add(new FakeAdoThread(id, at, null, [new FakeAdoComment(1, by, at, "text", Content(id))]));
        return this;
    }

    /// <summary>
    /// A vote: 10 approved, 5 approved with suggestions, 0 reset, -5 waiting for the author, -10 rejected. It is
    /// a system thread that names the voter apart from the thread's own author (<paramref name="threadWrittenBy"/>,
    /// the service identity unless given), and it becomes the reviewer's current vote.
    /// </summary>
    public FakeAdoPullRequest Voted(FakeAdoIdentity? by, int vote, DateTimeOffset at, FakeAdoIdentity? threadWrittenBy = null, string? result = null)
    {
        var id = ado.NextThreadId();
        Threads.Add(new FakeAdoThread(
            id, at, null,
            [new FakeAdoComment(1, threadWrittenBy ?? AdoIdentities.Service, at, "system", Content(id))],
            result ?? vote.ToString(CultureInfo.InvariantCulture),
            by));
        if (by is not null)
        {
            CurrentVotes[by] = vote;
        }

        return this;
    }

    /// <summary>A reviewer's current vote with no thread that says when it was cast.</summary>
    public FakeAdoPullRequest CurrentVote(FakeAdoIdentity by, int vote)
    {
        CurrentVotes[by] = vote;
        return this;
    }

    private static string Content(int threadId) => $"Synthetic text of Azure DevOps thread {threadId} that must never be stored";
}

/// <summary>
/// A synthetic Azure DevOps behind the harness's HTTP stub: one repository's pull requests, their threads and
/// their commits, served as the Git REST API serves them. The list is paged by <c>$top</c> and <c>$skip</c>,
/// newest first; the threads of a pull request come in one answer, or, with <see cref="ThreadsPerAnswer"/>,
/// in several joined by an <c>x-ms-continuationtoken</c> header. The commits of a pull request come as many
/// to an answer as <c>$top</c> asks for, the rest under a continuation token (see <see cref="CommitsPerAnswer"/>
/// and <see cref="GivesNoTokenForMoreCommits"/>). A second repository is served once a test adds it
/// (<see cref="AddOtherRepository"/>). Nothing here names a real organization, project, repository or
/// person. Make one with <see cref="For"/>, which also writes the <c>ado</c> setting.
/// </summary>
public sealed class FakeAdo
{
    /// <summary>The address in the configuration: a name that cannot resolve.</summary>
    public const string ApiUrl = "https://ado.example.invalid/";

    public const string Organization = "fake-ado-org";

    /// <summary>A project name with a space in it, as Azure DevOps allows.</summary>
    public const string Repository = "Fake Project/fake-ado-sample";

    /// <summary>The repository as the store names it.</summary>
    public const string RepositoryKey = "fake project/fake-ado-sample";

    /// <summary>A second repository of the same project, served once a test adds it (<see cref="AddOtherRepository"/>).</summary>
    public const string OtherRepository = "Fake Project/fake-ado-other";

    /// <summary>The second repository as the store names it.</summary>
    public const string OtherRepositoryKey = "fake project/fake-ado-other";

    private const string Prefix = "/" + Organization + "/";
    private const string RepositoryPath = Prefix + "Fake%20Project/_apis/git/repositories/fake-ado-sample";

    /// <summary>The path of the list of pull requests.</summary>
    public const string ListPath = RepositoryPath + "/pullrequests";

    /// <summary>The path of the threads of the pull request with this number: what a test overrides to make one history unreadable.</summary>
    public static string ThreadsPath(int number) => $"{RepositoryPath}/pullRequests/{number}/threads";

    /// <summary>The path of the commits of the pull request with this number: what a test overrides to make them unreadable.</summary>
    public static string CommitsPath(int number, string repository = Repository) => $"{PathOf(repository)}/pullRequests/{number}/commits";

    /// <summary>The address of a pull request on the organization's web pages, as a link to it is written: under the same address the API is asked under.</summary>
    public static string PullRequestWebUrl(int number, string repository = Repository) =>
        repository.Split('/') is [var project, var name]
            ? $"{ApiUrl}{Organization}/{Uri.EscapeDataString(project)}/_git/{Uri.EscapeDataString(name)}/pullrequest/{number}"
            : throw new ArgumentException("A repository is a project and a name.", nameof(repository));

    /// <summary>The path of a repository's part of the Git API: the project and the repository, each escaped as an address needs.</summary>
    private static string PathOf(string repository) =>
        repository.Split('/') is [var project, var name] ? $"{Prefix}{Uri.EscapeDataString(project)}/_apis/git/repositories/{Uri.EscapeDataString(name)}" : throw new ArgumentException("A repository is a project and a name.", nameof(repository));

    private readonly StubHttpHandler _handler;
    private readonly JsonObject _setting;
    private readonly Func<bool> _servesFirstCommitEvidence;
    private int _threadId = 4400;

    /// <param name="servesFirstCommitEvidence">Whether the run asking has the evidence on: a pull request's commits are answered only then (owner decision D117).</param>
    private FakeAdo(StubHttpHandler handler, JsonObject setting, Func<bool> servesFirstCommitEvidence)
    {
        _handler = handler;
        _setting = setting;
        _servesFirstCommitEvidence = servesFirstCommitEvidence;
        ServeListOf(Repository);
    }

    /// <summary>The list of one repository's pull requests, paged by <c>$top</c> and <c>$skip</c>, newest first.</summary>
    private void ServeListOf(string repository) =>
        _handler.On(HttpMethod.Get, $"{PathOf(repository)}/pullrequests", request =>
        {
            var skip = int.Parse(request.Query.GetValueOrDefault("$skip", "0"), CultureInfo.InvariantCulture);
            var top = Math.Min(PageSize, int.Parse(request.Query.GetValueOrDefault("$top", "101"), CultureInfo.InvariantCulture));
            return Json(List(PullRequests.Where(pullRequest => pullRequest.Repository == repository)
                .OrderByDescending(pullRequest => pullRequest.Opened).ThenByDescending(pullRequest => pullRequest.Number).Skip(skip).Take(top).Select(PullRequestJson)));
        });

    /// <summary>A synthetic Azure DevOps on the harness's stub, and the <c>ado</c> setting that points the run at it.</summary>
    public static FakeAdo For(PipelineHarness pipeline)
    {
        var setting = new JsonObject
        {
            ["apiUrl"] = ApiUrl,
            ["organization"] = Organization,
            ["repositories"] = new JsonArray(Repository),
            ["automationIdentities"] = new JsonArray(AdoIdentities.Scanner.Id.ToUpperInvariant()),
        };
        pipeline.Config["ado"] = setting;
        return new FakeAdo(pipeline.Jira.Handler, setting, () => pipeline.FirstCommitEvidenceOn);
    }

    /// <summary>
    /// Serves <see cref="OtherRepository"/> too and lists it in the setting, after the first: a pull request
    /// is added to it by naming it (<see cref="AddPullRequest"/>). Its pull requests are numbered on their
    /// own, so a number can be in both repositories.
    /// </summary>
    public FakeAdo AddOtherRepository()
    {
        ((JsonArray)_setting["repositories"]!).Add(OtherRepository);
        ServeListOf(OtherRepository);
        return this;
    }

    public List<FakeAdoPullRequest> PullRequests { get; } = [];

    /// <summary>The most rows the list gives per answer, whatever the request asks for.</summary>
    public int PageSize { get; set; } = 1000;

    /// <summary>When set, the most threads one answer gives: the rest follow under a continuation token.</summary>
    public int? ThreadsPerAnswer { get; set; }

    /// <summary>
    /// When set, the most commits one answer gives, whatever the request asks for with <c>$top</c>: the rest
    /// follow under a continuation token.
    /// </summary>
    public int? CommitsPerAnswer { get; set; }

    /// <summary>
    /// The host cuts a list of commits at one answer and names no continuation token for the rest. The
    /// vendor's documents do not say what the host does with more commits than one answer holds, and do not
    /// rule this out (owner decision D126).
    /// </summary>
    public bool GivesNoTokenForMoreCommits { get; set; }

    /// <summary>Every request that reached this host.</summary>
    public IReadOnlyList<StubRequest> Requests => [.. _handler.Requests.Where(request => request.Path.StartsWith(Prefix, StringComparison.Ordinal))];

    /// <summary>The requests for the list of pull requests, by the number of rows each asked to skip.</summary>
    public IReadOnlyList<string> ListRowsSkipped => [.. Requests.Where(request => request.Path == ListPath).Select(request => request.Query.GetValueOrDefault("$skip", "0"))];

    /// <summary>The numbers of the pull requests whose threads were asked for, in the order asked, once for each request.</summary>
    public IReadOnlyList<int> ThreadsAskedFor =>
        [.. Requests.Where(request => request.Path.EndsWith("/threads", StringComparison.Ordinal)).Select(request => int.Parse(request.Path.Split('/')[^2], CultureInfo.InvariantCulture))];

    /// <summary>The numbers of the pull requests whose commits were asked for, in the order asked, once for each request.</summary>
    public IReadOnlyList<int> CommitsAskedFor =>
        [.. Requests.Where(request => request.Path.EndsWith("/commits", StringComparison.Ordinal)).Select(request => int.Parse(request.Path.Split('/')[^2], CultureInfo.InvariantCulture))];

    /// <summary>
    /// Text this host serves that may never be written anywhere: identity IDs and names, titles, branch names
    /// (as the ref the host gives and as the name alone), file paths and comment texts, and of a commit the
    /// names and addresses of who wrote and committed it and its comment. A branch or a title is forbidden
    /// whole: a test's own may hold an issue key, which the store may keep. The scanner's ID is not in it:
    /// the configuration file names it, by design.
    /// </summary>
    public IReadOnlyList<string> ForbiddenText =>
    [
        .. AdoIdentities.All.SelectMany(identity => new[] { identity.DisplayName, identity.UniqueName }),
        .. AdoIdentities.All.Where(identity => identity != AdoIdentities.Scanner).Select(identity => identity.Id),
        .. PullRequests.SelectMany(pullRequest => new[] { pullRequest.Title, pullRequest.Branch, pullRequest.BranchName, pullRequest.FilePath }),
        .. PullRequests.SelectMany(pullRequest => pullRequest.Threads.SelectMany(thread => thread.Comments.Select(comment => comment.Content))),
        .. PullRequests.SelectMany(pullRequest => pullRequest.Commits.Select(commit => commit.Comment)),
        FakeAdoCommit.AuthorName, FakeAdoCommit.AuthorEmail, FakeAdoCommit.CommitterName, FakeAdoCommit.CommitterEmail,
    ];

    /// <summary>
    /// The SHA of every commit this host serves. The store may keep one (owner decision D120), so it is not in
    /// <see cref="ForbiddenText"/>; a report and what <c>query</c> prints may hold none.
    /// </summary>
    public IReadOnlyList<string> Shas => [.. PullRequests.SelectMany(pullRequest => pullRequest.Commits.Select(commit => commit.Sha))];

    /// <summary>A pull request of <paramref name="repository"/>: the first repository, or <see cref="OtherRepository"/> once it is added.</summary>
    public FakeAdoPullRequest AddPullRequest(int number, FakeAdoIdentity? author, DateTimeOffset opened, string repository = Repository)
    {
        var pullRequest = new FakeAdoPullRequest(this, number, author, opened, repository);
        PullRequests.Add(pullRequest);

        // The threads and the commits are those of the pull request that has the number when they are asked
        // for: a test that empties PullRequests and adds the number again is another organization's pull
        // request with that number.
        FakeAdoPullRequest Current() => PullRequests.Last(listed => listed.Number == number && listed.Repository == repository);
        _handler.On(HttpMethod.Get, $"{PathOf(repository)}/pullRequests/{number}/threads", request =>
        {
            var threads = Current().Threads;
            var from = int.Parse(request.Query.GetValueOrDefault("continuationToken", "0"), CultureInfo.InvariantCulture);
            var size = ThreadsPerAnswer ?? int.MaxValue;
            var response = Json(List(threads.Skip(from).Take(size).Select(ThreadJson)));
            if (threads.Count - from > size)
            {
                response.Headers.TryAddWithoutValidation("x-ms-continuationtoken", (from + size).ToString(CultureInfo.InvariantCulture));
            }

            return response;
        });

        // The commits: as many to an answer as $top asks for, and never more than the host gives. While
        // there are more, the answer carries a continuation token, unless the host is one that gives none.
        // Only the first-commit evidence asks for them, so without it the request has no route.
        _handler.On(HttpMethod.Get, CommitsPath(number, repository), _ => _servesFirstCommitEvidence(), request =>
        {
            var commits = Current().Commits;
            var from = int.Parse(request.Query.GetValueOrDefault("continuationToken", "0"), CultureInfo.InvariantCulture);
            var size = Math.Min(CommitsPerAnswer ?? int.MaxValue, int.Parse(request.Query.GetValueOrDefault("$top", "100"), CultureInfo.InvariantCulture));
            var response = Json(List(commits.Skip(from).Take(size).Select(CommitJson)));
            if (commits.Count - from > size && !GivesNoTokenForMoreCommits)
            {
                response.Headers.TryAddWithoutValidation("x-ms-continuationtoken", (from + size).ToString(CultureInfo.InvariantCulture));
            }

            return response;
        });
        return pullRequest;
    }

    internal int NextThreadId() => ++_threadId;

    private static HttpResponseMessage Json(JsonObject body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    /// <summary>A list as Azure DevOps wraps one: the rows and their number.</summary>
    private static JsonObject List(IEnumerable<JsonObject> rows)
    {
        var value = new JsonArray([.. rows]);
        return new JsonObject { ["count"] = value.Count, ["value"] = value };
    }

    private static JsonObject IdentityJson(FakeAdoIdentity identity) => new()
    {
        ["id"] = identity.Id,
        ["displayName"] = identity.DisplayName,
        ["uniqueName"] = identity.UniqueName,
        ["url"] = $"https://ado.example.invalid/{Organization}/_apis/Identities/{identity.Id}",
    };

    private static JsonObject PullRequestJson(FakeAdoPullRequest pullRequest)
    {
        var json = new JsonObject
        {
            ["pullRequestId"] = pullRequest.Number,
            ["status"] = pullRequest.Status,
            ["createdBy"] = pullRequest.Author is { } author ? IdentityJson(author) : null,
            ["creationDate"] = Time(pullRequest.Opened),
            ["title"] = pullRequest.Title,
            ["description"] = $"Synthetic description of Azure DevOps pull request {pullRequest.Number}",
            ["sourceRefName"] = pullRequest.Branch,
            ["targetRefName"] = "refs/heads/main",
            ["isDraft"] = false,
            ["reviewers"] = new JsonArray([.. pullRequest.CurrentVotes.Select(vote =>
            {
                var reviewer = IdentityJson(vote.Key);
                reviewer["vote"] = vote.Value;
                return reviewer;
            })]),
        };

        // Azure DevOps leaves the closing time out of a pull request that is not closed.
        if (pullRequest.ClosedAt is { } closed)
        {
            json["closedDate"] = Time(closed);
        }

        return json;
    }

    /// <summary>
    /// A commit as Azure DevOps gives one in a list (<c>GitCommitRef</c>, in the form of the vendor's example
    /// for "Commits - Get Commits"): its ID, the Git author and committer, each with a name, an address and a
    /// date, the comment and two addresses. A commit without an author date is given with an author that has
    /// none, or with no author, as the fixture says.
    /// </summary>
    private static JsonObject CommitJson(FakeAdoCommit commit)
    {
        var json = new JsonObject { ["commitId"] = commit.Sha };
        if (!commit.WithoutAuthor)
        {
            var author = new JsonObject { ["name"] = FakeAdoCommit.AuthorName, ["email"] = FakeAdoCommit.AuthorEmail };
            if (commit.Authored is { } authored)
            {
                author["date"] = CommitTime(authored);
            }

            json["author"] = author;
        }

        json["committer"] = new JsonObject { ["name"] = FakeAdoCommit.CommitterName, ["email"] = FakeAdoCommit.CommitterEmail, ["date"] = CommitTime(commit.Committed) };
        json["comment"] = commit.Comment;
        json["url"] = $"https://ado.example.invalid/{Organization}/_apis/git/repositories/fake-ado-sample/commits/{commit.Sha}";
        json["remoteUrl"] = $"https://ado.example.invalid/{Organization}/Fake%20Project/_git/fake-ado-sample/commit/{commit.Sha}";
        return json;
    }

    private static JsonObject ThreadJson(FakeAdoThread thread)
    {
        var json = new JsonObject
        {
            ["id"] = thread.Id,
            ["publishedDate"] = Time(thread.At),
            ["lastUpdatedDate"] = Time(thread.At),
            ["isDeleted"] = false,
            ["threadContext"] = thread.FilePath is { } path ? new JsonObject { ["filePath"] = path, ["rightFileStart"] = new JsonObject { ["line"] = 3, ["offset"] = 1 } } : null,
            ["comments"] = new JsonArray([.. thread.Comments.Select(comment => new JsonObject
            {
                ["id"] = comment.Id,
                ["parentCommentId"] = 0,
                ["author"] = comment.By is { } by ? IdentityJson(by) : null,
                ["content"] = comment.Deleted ? null : comment.Content,
                ["publishedDate"] = Time(comment.At),
                ["commentType"] = comment.Type,
                ["isDeleted"] = comment.Deleted,
            })]),
        };

        if (thread.Vote is { } vote)
        {
            // The voter is named by a key into the thread's identities, never by the thread's own author.
            var properties = new JsonObject
            {
                ["CodeReviewThreadType"] = Property("VoteUpdate"),
                ["CodeReviewVoteResult"] = Property(vote),
            };
            if (thread.VotedBy is { } voter)
            {
                properties["CodeReviewVotedByIdentity"] = Property("1");
                json["identities"] = new JsonObject { ["1"] = IdentityJson(voter) };
            }

            json["properties"] = properties;
        }

        return json;
    }

    private static JsonObject Property(string value) => new() { ["$type"] = "System.String", ["$value"] = value };

    /// <summary>A time as Azure DevOps writes it: UTC, with seven digits of a fraction of a second, which is finer than the store keeps.</summary>
    private static JsonNode Time(DateTimeOffset value) =>
        JsonValue.Create(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture));

    /// <summary>A commit's time as Azure DevOps writes it in the vendor's examples: UTC, to the second, which is all Git keeps.</summary>
    private static JsonNode CommitTime(DateTimeOffset value) =>
        JsonValue.Create(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
}
