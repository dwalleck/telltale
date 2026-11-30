using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Telltale.Pipeline.Tests.Harness;

/// <summary>A synthetic GitHub account. Its ID and login may never reach the database, a report or a log.</summary>
public sealed record FakeAccount(long Id, string Login, string Type = "User");

/// <summary>Synthetic GitHub accounts: invented people, an Ops member and a bot.</summary>
public static class Accounts
{
    public static readonly FakeAccount AuthorOne = new(70000001, "fake-author-one");
    public static readonly FakeAccount AuthorTwo = new(70000002, "fake-author-two");
    public static readonly FakeAccount AuthorThree = new(70000003, "fake-author-three");
    public static readonly FakeAccount AuthorFour = new(70000004, "fake-author-four");
    public static readonly FakeAccount AuthorFive = new(70000005, "fake-author-five");
    public static readonly FakeAccount Reviewer = new(70000011, "fake-reviewer-one");
    public static readonly FakeAccount OpsMember = new(70000021, "fake-ops-one");
    public static readonly FakeAccount Bot = new(70000031, "fake-checks[bot]", "Bot");

    /// <summary>Five authors: as many as the default team.</summary>
    public static IReadOnlyList<FakeAccount> Authors { get; } = [AuthorOne, AuthorTwo, AuthorThree, AuthorFour, AuthorFive];

    public static IReadOnlyList<FakeAccount> All { get; } = [.. Authors, Reviewer, OpsMember, Bot];
}

/// <summary>One review of a synthetic pull request. <see cref="SubmittedAt"/> is null for a pending review.</summary>
public sealed record FakeReview(long Id, FakeAccount? By, string State, DateTimeOffset? SubmittedAt, string Body);

/// <summary>
/// One commit of a synthetic pull request, as the list of a pull request's commits gives it. Git keeps two
/// times for a commit: <see cref="Authored"/>, when the change was written, and <see cref="Committed"/>, when
/// the commit object was made (a rebase or an amend moves it). <see cref="Authored"/> is null for a commit the
/// host gives without an author date, which GitHub's schema allows in two ways: an author that has no date, or,
/// with <see cref="WithoutAuthor"/>, no author at all (<c>"author": null</c>). The names, the addresses and the
/// message are text that may never be stored.
/// </summary>
public sealed record FakeCommit(string Sha, DateTimeOffset? Authored, DateTimeOffset Committed, string Message)
{
    /// <summary>The host gives the commit's Git author as null, not as an author without a date.</summary>
    public bool WithoutAuthor { get; init; }

    public const string AuthorName = "Fake Commit Author";
    public const string AuthorEmail = "fake.commit.author@example.invalid";
    public const string CommitterName = "Fake Committer";
    public const string CommitterEmail = "fake.committer@example.invalid";
}

/// <summary>A synthetic pull request, built fluently. Its title, branch and review bodies are text that may never be stored.</summary>
public sealed class FakePullRequest(FakeGitHub github, int number, FakeAccount? author, DateTimeOffset opened)
{
    private string? _title;
    private string? _branch;
    private string? _description;

    public int Number => number;

    public FakeAccount? Author => author;

    public DateTimeOffset Opened => opened;

    public DateTimeOffset? MergedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>The title: a fixed text that holds no issue key, unless the test gives one (<see cref="Titled"/>).</summary>
    public string Title => _title ?? $"Synthetic title of pull request {number} that must never be stored";

    /// <summary>The source branch (<c>head.ref</c>): a fixed name that holds no issue key, unless the test gives one (<see cref="OnBranch"/>).</summary>
    public string Branch => _branch ?? $"fake-branch-{number}-that-must-never-be-stored";

    /// <summary>The description (<c>body</c>): a fixed text that holds no issue key, unless the test gives one (<see cref="Described"/>). The tool never reads it.</summary>
    public string Description => _description ?? $"Synthetic description of pull request {number}";

    /// <summary>The commits the host lists for the pull request, in the order they were added.</summary>
    public List<FakeCommit> Commits { get; } = [];

    public List<FakeReview> Reviews { get; } = [];

    /// <summary>
    /// What the issue events of the pull request say of its closings: <c>closed</c>, <c>reopened</c> and
    /// <c>merged</c>, each with its time, in the order they happened. The list of pull requests says none of this.
    /// </summary>
    public List<(string Event, DateTimeOffset At)> IssueEvents { get; } = [];

    /// <summary>Whether the list says the pull request is a draft now.</summary>
    public bool IsDraft { get; private set; }

    /// <summary>The last change that is none of the opening, a submitted review, the merge or the close: a dismissal, a draft marked ready, a reopening. It moves <c>updated_at</c> too.</summary>
    public DateTimeOffset? Touched { get; private set; }

    /// <summary>What the list gives as <c>updated_at</c>: the latest of the opening, the submitted reviews, the merge and the close, as GitHub moves it.</summary>
    public DateTimeOffset Updated =>
        Reviews.Select(review => review.SubmittedAt).Append(MergedAt).Append(ClosedAt).Append(Touched).Append(opened).OfType<DateTimeOffset>().Max();

    /// <summary>The pull request's source branch is <paramref name="branch"/>, for a test about what a branch name holds.</summary>
    public FakePullRequest OnBranch(string branch)
    {
        _branch = branch;
        return this;
    }

    /// <summary>Whether the repository the source branch was in is gone, and the branch with it (<see cref="FromADeletedFork"/>).</summary>
    public bool ForkDeleted { get; private set; }

    /// <summary>
    /// The pull request came from a fork that was deleted since, and its source branch with it. The pull
    /// request's record keeps the branch's name (<c>head.ref</c>) and gives the branch's repository as null.
    /// GitHub's schema for a single pull request allows a null there; its schema for a list entry does not
    /// say so, and no real answer was looked at.
    /// </summary>
    public FakePullRequest FromADeletedFork()
    {
        ForkDeleted = true;
        return this;
    }

    /// <summary>
    /// The pull request's source branch was deleted after it was merged or closed, as GitHub offers to do.
    /// The pull request's record is as it was: GitHub's documentation gives a pull request no field that
    /// says its branch is gone. Only a request for the branch itself would say so, and it is answered 404.
    /// </summary>
    public FakePullRequest SourceBranchDeleted()
    {
        github.ServeNoBranch(Branch);
        return this;
    }

    /// <summary>What a test changes in the pull request's entry of the list, as served: a member left out or of another type.</summary>
    public Action<JsonObject>? Served { get; private set; }

    /// <summary>The list gives the pull request's entry changed by <paramref name="change"/>, for a test of an entry in another shape than the fake's own.</summary>
    public FakePullRequest ServedAs(Action<JsonObject> change)
    {
        Served = change;
        return this;
    }

    /// <summary>The pull request's title is <paramref name="title"/>, for a test about what a title holds.</summary>
    public FakePullRequest Titled(string title)
    {
        _title = title;
        return this;
    }

    /// <summary>The pull request's description is <paramref name="description"/>, for a test about a key that is only mentioned there.</summary>
    public FakePullRequest Described(string description)
    {
        _description = description;
        return this;
    }

    /// <summary>
    /// A commit of the pull request, written at <paramref name="authored"/> and committed at
    /// <paramref name="committed"/> (the same moment when left out). With <paramref name="pushed"/> the commit
    /// arrived at that moment and moved the pull request's last update; without it the commit was there when
    /// the pull request was opened. <paramref name="message"/> is its message, for a test about a key that is
    /// only mentioned there; left out, it is a fixed text that holds none.
    /// </summary>
    public FakePullRequest Commit(string sha, DateTimeOffset? authored, DateTimeOffset? committed = null, DateTimeOffset? pushed = null, string? message = null)
    {
        Commits.Add(new FakeCommit(sha, authored, committed ?? authored ?? opened, message ?? $"Synthetic message {Commits.Count + 1} of pull request {number} that must never be stored"));
        Touched = pushed ?? Touched;
        return this;
    }

    /// <summary>A commit of the pull request that the host gives with no Git author at all (<c>"author": null</c>), committed at <paramref name="committed"/>.</summary>
    public FakePullRequest CommitWithoutAuthor(string sha, DateTimeOffset committed)
    {
        Commits.Add(new FakeCommit(sha, null, committed, $"Synthetic message {Commits.Count + 1} of pull request {number} that must never be stored") { WithoutAuthor = true });
        return this;
    }

    /// <summary>
    /// The last review is dismissed at <paramref name="at"/>: GitHub then gives its state as <c>DISMISSED</c>,
    /// whatever it was, under the same ID and submission time, and moves the pull request's last update.
    /// </summary>
    public FakePullRequest LastReviewDismissed(DateTimeOffset at)
    {
        Reviews[^1] = Reviews[^1] with { State = "DISMISSED" };
        Touched = at;
        return this;
    }

    /// <summary>Opened as a draft: the list says so until <see cref="MarkedReady"/>.</summary>
    public FakePullRequest AsDraft()
    {
        IsDraft = true;
        return this;
    }

    /// <summary>A draft marked ready for review at <paramref name="at"/>. GitHub's <c>created_at</c> stays the first opening.</summary>
    public FakePullRequest MarkedReady(DateTimeOffset at)
    {
        (IsDraft, Touched) = (false, at);
        return this;
    }

    /// <summary>A closed pull request opened again at <paramref name="at"/>: it has no close time any more, and <c>created_at</c> stays the first opening.</summary>
    public FakePullRequest Reopened(DateTimeOffset at)
    {
        (ClosedAt, Touched) = (null, at);
        IssueEvents.Add(("reopened", at));
        return this;
    }

    public FakePullRequest Merged(DateTimeOffset at)
    {
        (MergedAt, ClosedAt) = (at, at);
        IssueEvents.Add(("merged", at));
        IssueEvents.Add(("closed", at));
        return this;
    }

    /// <summary>Closed without a merge.</summary>
    public FakePullRequest Closed(DateTimeOffset at)
    {
        ClosedAt = at;
        IssueEvents.Add(("closed", at));
        return this;
    }

    /// <summary>A submitted review: <paramref name="state"/> is GitHub's (<c>APPROVED</c>, <c>COMMENTED</c>, <c>CHANGES_REQUESTED</c>, <c>DISMISSED</c>).</summary>
    public FakePullRequest Reviewed(FakeAccount? by, string state, DateTimeOffset at)
    {
        var id = github.NextReviewId();
        Reviews.Add(new FakeReview(id, by, state, at, $"Synthetic body of review {id} that must never be stored"));
        return this;
    }

    /// <summary>A review that was started and not submitted: it has no submission time.</summary>
    public FakePullRequest ReviewPending(FakeAccount by)
    {
        var id = github.NextReviewId();
        Reviews.Add(new FakeReview(id, by, "PENDING", null, $"Synthetic body of review {id} that must never be stored"));
        return this;
    }
}

/// <summary>
/// A synthetic GitHub behind the harness's HTTP stub: one repository's pull requests and their reviews, and
/// the Ops team's members, served as GitHub's REST API serves them, page by page with a <c>Link</c> header.
/// It answers under an Enterprise Server address, with the path prefix such a host has. Nothing here names a
/// real repository or person. Make one with <see cref="For"/>, which also writes the <c>github</c> setting.
/// </summary>
public sealed class FakeGitHub
{
    /// <summary>The API address in the configuration: an Enterprise Server's shape, on a name that cannot resolve.</summary>
    public const string ApiUrl = "https://github.example.invalid/api/v3/";

    public const string Repository = "fake-org/fake-sample";
    public const string OpsTeam = "fake-org/fake-ops";

    /// <summary>The most commits GitHub lists for one pull request, however many it has: its documented cap.</summary>
    public const int MostCommitsListed = 250;

    private const string Prefix = "/api/v3";
    private const string PullsPath = Prefix + "/repos/" + Repository + "/pulls";
    private const string MembersPath = Prefix + "/orgs/fake-org/teams/fake-ops/members";

    private readonly StubHttpHandler _handler;
    private readonly Func<bool> _servesFirstCommitEvidence;
    private long _reviewId = 880000;

    /// <param name="servesFirstCommitEvidence">Whether the run asking has the evidence on: a pull request's commits are answered only then (owner decision D117).</param>
    private FakeGitHub(StubHttpHandler handler, Func<bool> servesFirstCommitEvidence)
    {
        _handler = handler;
        _servesFirstCommitEvidence = servesFirstCommitEvidence;
        handler.On(HttpMethod.Get, PullsPath, request => Page(request, Sorted(request).Where(pullRequest => !NotGivenByTheList.Contains(pullRequest.Number)).Select(PullRequestJson)));
        handler.On(HttpMethod.Get, MembersPath, request => Page(request, OpsMembers.Select(AccountJson)));
    }

    /// <summary>A synthetic GitHub on the harness's stub, and the <c>github</c> setting that points the run at it.</summary>
    public static FakeGitHub For(PipelineHarness pipeline)
    {
        pipeline.Config["github"] = new JsonObject
        {
            ["apiUrl"] = ApiUrl,
            ["repositories"] = new JsonArray(Repository),
            ["opsTeam"] = OpsTeam,
        };
        return new FakeGitHub(pipeline.Jira.Handler, () => pipeline.FirstCommitEvidenceOn);
    }

    public List<FakePullRequest> PullRequests { get; } = [];

    /// <summary>The Ops team's members as the next sync reads them.</summary>
    public List<FakeAccount> OpsMembers { get; } = [Accounts.OpsMember];

    /// <summary>
    /// The numbers of the pull requests the list does not give, as happens to one that changes while the
    /// list is read and moves to a page already given. Each still answers for itself and for its reviews.
    /// </summary>
    public HashSet<int> NotGivenByTheList { get; } = [];

    /// <summary>The numbers of the pull requests asked for one by one (<c>pulls/{number}</c>), in the order asked.</summary>
    public IReadOnlyList<int> AskedForSingly =>
        [.. Requests.Select(request => request.Path)
            .Where(path => path.StartsWith(PullsPath + "/", StringComparison.Ordinal) && path[(PullsPath.Length + 1)..].All(char.IsAsciiDigit))
            .Select(path => int.Parse(path[(PullsPath.Length + 1)..], CultureInfo.InvariantCulture))];

    /// <summary>The address of the repository on the server's web pages: what Jira gives for a repository a linked commit is in.</summary>
    public const string RepositoryWebUrl = "https://github.example.invalid/" + Repository;

    /// <summary>The address of the pull request with this number on the server's web pages, as a link to it is written: the server's name without the API's path.</summary>
    public static string PullRequestWebUrl(int number, string repository = Repository) => $"https://github.example.invalid/{repository}/pull/{number}";

    /// <summary>The path of the pull request with this number by itself: what a test overrides to make it unreadable.</summary>
    public static string PullRequestPath(int number) => $"{PullsPath}/{number}";

    /// <summary>The most rows any list gives per page, whatever the request asks for.</summary>
    public int PageSize { get; set; } = 100;

    /// <summary>Every request that reached this host, as path and query.</summary>
    public IReadOnlyList<StubRequest> Requests => [.. _handler.Requests.Where(request => request.Path.StartsWith(Prefix + "/", StringComparison.Ordinal))];

    /// <summary>The requests for the list of pull requests, by the page each asked for.</summary>
    public IReadOnlyList<string> PullRequestPagesAsked => [.. Requests.Where(request => request.Path == PullsPath).Select(request => request.Query.GetValueOrDefault("page", "1"))];

    /// <summary>The numbers of the pull requests whose reviews were asked for, in the order asked.</summary>
    public IReadOnlyList<int> ReviewsAskedFor =>
        [.. Requests.Where(request => request.Path.EndsWith("/reviews", StringComparison.Ordinal)).Select(request => int.Parse(request.Path.Split('/')[^2], CultureInfo.InvariantCulture))];

    /// <summary>The numbers of the pull requests whose commits were asked for, in the order asked, once for each request.</summary>
    public IReadOnlyList<int> CommitsAskedFor =>
        [.. Requests.Where(request => request.Path.EndsWith("/commits", StringComparison.Ordinal)).Select(request => int.Parse(request.Path.Split('/')[^2], CultureInfo.InvariantCulture))];

    /// <summary>The path of the commits of the pull request with this number: what a test overrides to make them unreadable.</summary>
    public static string CommitsPath(int number) => $"{PullsPath}/{number}/commits";

    /// <summary>
    /// Text this host serves that may never be written anywhere: logins, account IDs, titles, branch names,
    /// descriptions, review bodies, and of a commit the names and addresses of who wrote and committed it and its message.
    /// A branch or a title is forbidden whole: a test's own may hold an issue key, which the store may keep.
    /// </summary>
    public IReadOnlyList<string> ForbiddenText =>
    [
        .. Accounts.All.SelectMany(account => new[] { account.Login, account.Id.ToString(CultureInfo.InvariantCulture) }),
        .. PullRequests.SelectMany(pullRequest => new[] { pullRequest.Title, pullRequest.Branch, pullRequest.Description }),
        .. PullRequests.SelectMany(pullRequest => pullRequest.Reviews.Select(review => review.Body)),
        .. PullRequests.SelectMany(pullRequest => pullRequest.Commits.Select(commit => commit.Message)),
        FakeCommit.AuthorName, FakeCommit.AuthorEmail, FakeCommit.CommitterName, FakeCommit.CommitterEmail,
    ];

    /// <summary>
    /// The SHA of every commit this host serves. The store may keep one (owner decision D120), so it is not in
    /// <see cref="ForbiddenText"/>; a report and what <c>query</c> prints may hold none.
    /// </summary>
    public IReadOnlyList<string> Shas => [.. PullRequests.SelectMany(pullRequest => pullRequest.Commits.Select(commit => commit.Sha))];

    public FakePullRequest AddPullRequest(int number, FakeAccount? author, DateTimeOffset opened)
    {
        var pullRequest = new FakePullRequest(this, number, author, opened);
        PullRequests.Add(pullRequest);

        // The reviews are those of the pull request that has the number when they are asked for: a test that
        // empties PullRequests and adds the number again is another server's pull request with that number.
        _handler.On(HttpMethod.Get, $"{PullsPath}/{number}/reviews", request => Page(request, PullRequests.Last(listed => listed.Number == number).Reviews.Select(ReviewJson)));

        // The commits, as GitHub lists them: never more than its cap, whatever the pull request has. Only
        // the first-commit evidence asks for them, so without it the request has no route.
        _handler.On(HttpMethod.Get, CommitsPath(number), _ => _servesFirstCommitEvidence(), request =>
        {
            var current = PullRequests.Last(listed => listed.Number == number);
            return Page(request, current.Commits.Take(MostCommitsListed).Select(commit => CommitJson(commit, current.Author)));
        });

        // The pull request by itself: the same fields as its entry in the list.
        _handler.On(HttpMethod.Get, PullRequestPath(number), _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(PullRequestJson(PullRequests.Last(listed => listed.Number == number)).ToJsonString(), Encoding.UTF8, "application/json"),
        });

        // The issue events, as GitHub's REST documentation gives them: besides the closings, a label event,
        // which the tool has no use for, and with each event the account that caused it.
        _handler.On(HttpMethod.Get, IssueEventsPath(number), request =>
        {
            var current = PullRequests.Last(listed => listed.Number == number);
            return Page(request, current.IssueEvents.Select((happened, index) => IssueEventJson(happened.Event, happened.At, 990000 + (number * 100) + index, current.Author))
                .Prepend(IssueEventJson("labeled", current.Opened, 990000 + (number * 100) + 99, current.Author)));
        });
        return pullRequest;
    }

    /// <summary>The path of the issue events of the pull request with this number: what a test overrides to make them unreadable.</summary>
    public static string IssueEventsPath(int number) => $"{Prefix}/repos/{Repository}/issues/{number}/events";

    /// <summary>The numbers of the pull requests whose issue events were asked for, in the order asked, once for each request.</summary>
    public IReadOnlyList<int> IssueEventsAskedFor =>
        [.. Requests.Where(request => request.Path.EndsWith("/events", StringComparison.Ordinal)).Select(request => int.Parse(request.Path.Split('/')[^2], CultureInfo.InvariantCulture))];

    internal long NextReviewId() => ++_reviewId;

    /// <summary>The path a request for a branch of the repository has: what a tool would ask to learn whether the branch is still there.</summary>
    public static string BranchPath(string branch) => $"{Prefix}/repos/{Repository}/branches/{branch}";

    /// <summary>The branch is gone: a request for it is answered 404, as GitHub answers for a branch it does not have.</summary>
    internal void ServeNoBranch(string branch) =>
        _handler.On(HttpMethod.Get, BranchPath(branch), StubHttpHandler.Json("""{"message":"Branch not found","documentation_url":"https://docs.github.example.invalid/rest/branches/branches#get-a-branch","status":"404"}""", HttpStatusCode.NotFound));

    private static JsonObject IssueEventJson(string happened, DateTimeOffset at, long id, FakeAccount? actor) => new()
    {
        ["id"] = id,
        ["event"] = happened,
        ["actor"] = actor is null ? null : AccountJson(actor),
        ["commit_id"] = null,
        ["created_at"] = Time(at),
    };

    /// <summary>The pull requests in the order the request asks for: by last update when it says <c>sort=updated</c>, by number otherwise, in its direction.</summary>
    private IEnumerable<FakePullRequest> Sorted(StubRequest request)
    {
        var ascending = request.Query.GetValueOrDefault("sort") == "updated"
            ? PullRequests.OrderBy(pullRequest => pullRequest.Updated).ThenBy(pullRequest => pullRequest.Number)
            : PullRequests.OrderBy(pullRequest => pullRequest.Number);
        return request.Query.GetValueOrDefault("direction") == "asc" ? ascending : ascending.Reverse();
    }

    /// <summary>
    /// One page of a list, with GitHub's <c>Link</c> header as its REST documentation gives it ("Using
    /// pagination in the REST API"): a list that fits on one page has none; otherwise the header names the
    /// pages around this one, in GitHub's order, <c>prev</c>, <c>next</c>, <c>last</c> and <c>first</c>, each
    /// only where it is another page: no <c>prev</c> or <c>first</c> on the first page, and no <c>next</c> or
    /// <c>last</c> on the last. So from the second page on the header does not begin with <c>next</c>, and
    /// the last page has a header without it. GitHub's own example names the repository by its ID in these
    /// addresses (<c>/repositories/{id}/...</c>); the fake keeps the path asked for, which is under the same
    /// configured address and is followed as given all the same.
    /// </summary>
    private HttpResponseMessage Page(StubRequest request, IEnumerable<JsonObject> rows)
    {
        var all = rows.ToList();
        var page = int.Parse(request.Query.GetValueOrDefault("page", "1"), CultureInfo.InvariantCulture);
        var size = Math.Min(PageSize, int.Parse(request.Query.GetValueOrDefault("per_page", "30"), CultureInfo.InvariantCulture));
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new JsonArray([.. all.Skip((page - 1) * size).Take(size)]).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        var last = Math.Max(1, (all.Count + size - 1) / size);
        if (last > 1)
        {
            string To(int other) =>
                $"<https://github.example.invalid{request.Path}?{string.Join("&", request.Query.Where(pair => pair.Key != "page").Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}").Append($"page={other.ToString(CultureInfo.InvariantCulture)}"))}>";
            var links = new[]
            {
                page > 1 ? $"{To(page - 1)}; rel=\"prev\"" : null,
                page < last ? $"{To(page + 1)}; rel=\"next\"" : null,
                page < last ? $"{To(last)}; rel=\"last\"" : null,
                page > 1 ? $"{To(1)}; rel=\"first\"" : null,
            };
            response.Headers.TryAddWithoutValidation("Link", string.Join(", ", links.OfType<string>()));
        }

        return response;
    }

    private static JsonObject AccountJson(FakeAccount account) => new()
    {
        ["id"] = account.Id,
        ["login"] = account.Login,
        ["type"] = account.Type,
        ["html_url"] = $"https://github.example.invalid/{account.Login}",
    };

    private static JsonObject PullRequestJson(FakePullRequest pullRequest)
    {
        var entry = EntryOf(pullRequest);
        pullRequest.Served?.Invoke(entry);
        return entry;
    }

    private static JsonObject EntryOf(FakePullRequest pullRequest) => new()
    {
        ["number"] = pullRequest.Number,
        ["user"] = pullRequest.Author is { } author ? AccountJson(author) : null,
        ["title"] = pullRequest.Title,
        ["body"] = pullRequest.Description,
        // The source branch as the list's schema gives it: its label, its name, its last commit, whose it is
        // and the repository it is in. A branch that was deleted since leaves all of it as it was.
        ["head"] = new JsonObject
        {
            ["label"] = $"fake-org:{pullRequest.Branch}",
            ["ref"] = pullRequest.Branch,
            ["sha"] = pullRequest.Commits.LastOrDefault()?.Sha ?? "5ad0" + new string('0', 36),
            ["user"] = pullRequest.ForkDeleted || pullRequest.Author is null ? null : AccountJson(pullRequest.Author),
            ["repo"] = pullRequest.ForkDeleted ? null : new JsonObject { ["id"] = 660001, ["name"] = Repository.Split('/')[1], ["full_name"] = Repository, ["private"] = true, ["fork"] = false },
        },
        ["state"] = pullRequest.ClosedAt is null ? "open" : "closed",
        ["draft"] = pullRequest.IsDraft,
        ["created_at"] = Time(pullRequest.Opened),
        ["updated_at"] = Time(pullRequest.Updated),
        ["closed_at"] = Time(pullRequest.ClosedAt),
        ["merged_at"] = Time(pullRequest.MergedAt),
    };

    /// <summary>
    /// A commit as GitHub's "List commits on a pull request" gives it: the Git author and committer, each
    /// with a name, an address and a date, the message, and beside them the GitHub accounts of both. A commit
    /// without an author date is given with an author that has none, or with no author (null), as the fixture says.
    /// </summary>
    private static JsonObject CommitJson(FakeCommit commit, FakeAccount? account)
    {
        var author = new JsonObject { ["name"] = FakeCommit.AuthorName, ["email"] = FakeCommit.AuthorEmail };
        if (commit.Authored is { } authored)
        {
            author["date"] = Time(authored);
        }

        return new JsonObject
        {
            ["sha"] = commit.Sha,
            ["node_id"] = $"C_fake{commit.Sha[..8]}",
            ["commit"] = new JsonObject
            {
                ["author"] = commit.WithoutAuthor ? null : author,
                ["committer"] = new JsonObject { ["name"] = FakeCommit.CommitterName, ["email"] = FakeCommit.CommitterEmail, ["date"] = Time(commit.Committed) },
                ["message"] = commit.Message,
                ["comment_count"] = 0,
            },
            ["author"] = account is null ? new JsonObject() : AccountJson(account),
            ["committer"] = account is null ? new JsonObject() : AccountJson(account),
            ["parents"] = new JsonArray(),
        };
    }

    private static JsonObject ReviewJson(FakeReview review)
    {
        var json = new JsonObject
        {
            ["id"] = review.Id,
            ["user"] = review.By is { } by ? AccountJson(by) : null,
            ["state"] = review.State,
            ["body"] = review.Body,
        };

        // GitHub leaves the submission time out of a pending review.
        if (review.SubmittedAt is { } at)
        {
            json["submitted_at"] = Time(at);
        }

        return json;
    }

    /// <summary>A time as GitHub writes it: UTC, to the second.</summary>
    private static JsonNode? Time(DateTimeOffset? value) =>
        value is { } time ? JsonValue.Create(time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)) : null;
}
