using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Telltale.Tests.Shared;

namespace Telltale.Pipeline.Tests.Harness;

/// <summary>
/// Atlassian's documentation describes some response fields in two ways (research note 05). The fake
/// can answer in either, and the collector must read both.
/// </summary>
public enum JiraShapes
{
    /// <summary>As the schemas say: changelog <c>created</c> is an ISO string; a last page carries <c>"nextPageToken": null</c>.</summary>
    AsSchemas,

    /// <summary>As the examples show: changelog <c>created</c> is epoch milliseconds; a last page has no <c>nextPageToken</c>.</summary>
    AsExamples,
}

/// <summary>
/// What a page of the sprint list carries to say whether it is the last one. Atlassian's example shows
/// <c>isLast</c> and <c>total</c>, and its text calls <c>total</c> optional (research note 05).
/// </summary>
public enum SprintListEnd
{
    /// <summary>Both <c>isLast</c> and <c>total</c>, as in the documented example.</summary>
    IsLastAndTotal,

    /// <summary><c>isLast</c> only: the total was too expensive to calculate.</summary>
    IsLastOnly,

    /// <summary><c>total</c> only, with <c>startAt</c>.</summary>
    TotalOnly,

    /// <summary>Neither: the list ends with an empty page.</summary>
    Neither,
}

/// <summary>One entry in an issue's changelog: a single field changing at one moment.</summary>
/// <param name="WithoutFieldId">An entry from old history: its item carries the field's name but no <c>fieldId</c>.</param>
public sealed record FakeHistory(string Id, DateTimeOffset At, FakePerson Author, string FieldId, string FieldName, string? From, string? FromText, string? To, string? ToText, bool WithoutFieldId = false);

/// <summary>A sprint as the board lists it. <see cref="State"/> is Jira's: future, active or closed. A null <see cref="OriginBoardId"/> leaves the field out.</summary>
public sealed record FakeSprint(long Id, string Name, string State, DateTimeOffset? Start, DateTimeOffset? PlannedEnd, DateTimeOffset? Completed, long? OriginBoardId)
{
    public string Goal => $"Synthetic goal of sprint {Id} that must never be stored";
}

/// <summary>
/// An issue type as Jira describes it on an issue. A null <see cref="HierarchyLevel"/> leaves the field out of the response.
/// Jira's levels: -1 sub-task, 0 standard, 1 epic, higher for what sits above epics (research note 05).
/// </summary>
public sealed record FakeIssueType(string Id, string Name, bool Subtask, int? HierarchyLevel)
{
    public static readonly FakeIssueType Story = new(FakeJira.IssueTypeStoryId, "Fake Story", Subtask: false, HierarchyLevel: 0);
    public static readonly FakeIssueType SubTask = new("800002", "Fake Sub-task", Subtask: true, HierarchyLevel: -1);
    public static readonly FakeIssueType Epic = new("800003", "Fake Epic", Subtask: false, HierarchyLevel: 1);

    /// <summary>A standard type like <see cref="Story"/>, which a team files work without code under. Nothing tells it from a story but its ID.</summary>
    public static readonly FakeIssueType Spike = new("800004", "Fake Spike", Subtask: false, HierarchyLevel: 0);
}

/// <summary>
/// A synthetic issue and its history. Build it with the fluent methods, in time order:
/// <c>jira.AddIssue("FAKE-1", created).AssignedTo(People.One).Moved(at, Workflow.Development).Moved(later, Workflow.Done)</c>.
/// To give later tickets a new kind of history (Sprint field, story points), add a method here that
/// appends a <see cref="FakeHistory"/> through <see cref="AddHistory"/>.
/// </summary>
public sealed class FakeIssue
{
    private readonly FakeJira _jira;
    private readonly List<FakeHistory> _histories = [];

    internal FakeIssue(FakeJira jira, string id, string key, DateTimeOffset created, FakeStatus createdIn)
    {
        _jira = jira;
        Id = id;
        Key = key;
        Created = created;
        Updated = created;
        Status = createdIn;
        Summary = $"Synthetic summary of {key} that must never be stored";
        Description = $"Synthetic description of {key} that must never be stored";
    }

    public string Id { get; }

    public string Key { get; }

    public string Summary { get; private init; }

    public string Description { get; private init; }

    public DateTimeOffset Created { get; }

    public DateTimeOffset Updated { get; private set; }

    /// <summary>The status the issue is in now, after every move so far.</summary>
    public FakeStatus Status { get; private set; }

    /// <summary>A story unless <see cref="OfType"/> says otherwise.</summary>
    public FakeIssueType Type { get; private set; } = FakeIssueType.Story;

    public FakePerson? Assignee { get; private set; }

    public double? StoryPoints { get; private set; }

    public string? ResolutionId { get; private set; }

    /// <summary>The sprints the issue's Sprint field lists now.</summary>
    public IReadOnlyList<long> SprintIds { get; private set; } = [];

    public IReadOnlyList<FakeHistory> Histories => _histories;

    /// <summary>
    /// The issue as it is now under another ID, key and assignee, for <see cref="FakeJira.ServeEachIssueOncePer"/>.
    /// History IDs get <paramref name="suffix"/>, so they stay unique. The free text is the original's, so the
    /// privacy scans cover it.
    /// </summary>
    internal FakeIssue CopyFor(FakePerson person, string suffix)
    {
        var copy = new FakeIssue(_jira, Id + suffix, suffix.Length == 0 ? Key : $"{FakeJira.ProjectKey}-{Id}{suffix}", Created, Status)
        {
            Summary = Summary,
            Description = Description,
            Updated = Updated,
            Type = Type,
            Assignee = person,
            StoryPoints = StoryPoints,
            ResolutionId = ResolutionId,
            SprintIds = SprintIds,
        };
        copy._histories.AddRange(_histories.Select(history => history with { Id = history.Id + suffix }));
        return copy;
    }

    public FakeIssue OfType(FakeIssueType type)
    {
        Type = type;
        return this;
    }

    public FakeIssue AssignedTo(FakePerson person)
    {
        Assignee = person;
        return this;
    }

    /// <summary>Sets the current estimate without recording history.</summary>
    public FakeIssue Estimated(double points)
    {
        StoryPoints = points;
        return this;
    }

    /// <summary>
    /// Changes the estimate from what it is now to <paramref name="points"/> (null clears it) and records the
    /// change the way a number field's history is expected to look: <c>from</c> and <c>to</c> are null and the
    /// numbers are in <c>fromString</c> and <c>toString</c>. For the other shape, use <see cref="AddHistory"/>.
    /// </summary>
    public FakeIssue Reestimated(DateTimeOffset at, double? points)
    {
        AddHistory(at, FakeJira.StoryPointFieldId, "Fake Story Points", null, PointText(StoryPoints), null, PointText(points));
        StoryPoints = points;
        return this;
    }

    private static string? PointText(double? points) => points?.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Sets the current resolution, as Jira does when an issue is closed.</summary>
    public FakeIssue Resolved(string resolutionId)
    {
        ResolutionId = resolutionId;
        return this;
    }

    /// <summary>
    /// Puts the issue in <paramref name="status"/> now without recording a transition, so its current status
    /// disagrees with its changelog (a workflow migration, a bulk move, history Jira lost).
    /// </summary>
    public FakeIssue NowIn(FakeStatus status)
    {
        Status = status;
        return this;
    }

    /// <summary>Moves the issue from its current status to <paramref name="to"/> and records the transition, made by <paramref name="by"/> (the board admin by default).</summary>
    public FakeIssue Moved(DateTimeOffset at, FakeStatus to, FakePerson? by = null)
    {
        AddHistory(at, "status", "status", Status.Id, _jira.NameOf(Status), to.Id, _jira.NameOf(to), by);
        Status = to;
        return this;
    }

    /// <summary>
    /// A move as old history records it: the item names the field ("status") but carries no <c>fieldId</c>.
    /// </summary>
    public FakeIssue MovedInOldHistory(DateTimeOffset at, FakeStatus to)
    {
        AddHistory(at, "status", "status", Status.Id, _jira.NameOf(Status), to.Id, _jira.NameOf(to), withoutFieldId: true);
        Status = to;
        return this;
    }

    /// <summary>
    /// A Sprint field change as old history records it: the item names the field ("Sprint") but carries no
    /// <c>fieldId</c>, and "no sprint" is null where newer history has an empty text.
    /// </summary>
    public FakeIssue SprintsChangedInOldHistory(DateTimeOffset at, params long[] sprintIds)
    {
        AddHistory(at, FakeJira.SprintFieldId, "Sprint", OldSprintList(SprintIds), OldSprintNames(SprintIds), OldSprintList(sprintIds), OldSprintNames(sprintIds), withoutFieldId: true);
        SprintIds = sprintIds;
        return this;
    }

    private static string? OldSprintList(IReadOnlyList<long> sprintIds) => sprintIds.Count == 0 ? null : SprintList(sprintIds);

    private static string? OldSprintNames(IReadOnlyList<long> sprintIds) => sprintIds.Count == 0 ? null : SprintNames(sprintIds);

    /// <summary>Sets the Sprint field without recording history, as for an issue created inside a sprint.</summary>
    public FakeIssue InSprints(params long[] sprintIds)
    {
        SprintIds = sprintIds;
        return this;
    }

    /// <summary>
    /// Changes the Sprint field from what it lists now to <paramref name="sprintIds"/> and records the change.
    /// No IDs means the issue was taken out of every sprint.
    /// </summary>
    public FakeIssue SprintsChanged(DateTimeOffset at, params long[] sprintIds)
    {
        AddHistory(at, FakeJira.SprintFieldId, "Sprint", SprintList(SprintIds), SprintNames(SprintIds), SprintList(sprintIds), SprintNames(sprintIds));
        SprintIds = sprintIds;
        return this;
    }

    // A Sprint changelog item holds comma-separated sprint IDs, and an empty text for no sprint (research note 05).
    private static string SprintList(IReadOnlyList<long> sprintIds) => string.Join(", ", sprintIds.Select(id => id.ToString(CultureInfo.InvariantCulture)));

    private static string SprintNames(IReadOnlyList<long> sprintIds) => string.Join(", ", sprintIds.Select(FakeJira.SprintName));

    /// <summary>Appends one changelog entry with the next history ID.</summary>
    public FakeIssue AddHistory(DateTimeOffset at, string fieldId, string fieldName, string? from, string? fromText, string? to, string? toText, FakePerson? author = null, bool withoutFieldId = false)
    {
        _histories.Add(new FakeHistory(_jira.NextHistoryId(), at, author ?? People.BoardAdmin, fieldId, fieldName, from, fromText, to, toText, withoutFieldId));
        Updated = at > Updated ? at : Updated;
        return this;
    }
}

/// <summary>
/// A synthetic Jira Cloud site with one Scrum board, answering the endpoints the collector calls
/// from the state built by the test. Responses are produced at request time, so a test can change
/// the site between two runs. Shapes follow research note 05; nothing here is real Jira data.
/// </summary>
/// <remarks>
/// The one place to add fixtures: <see cref="AddSprint"/>, <see cref="AddIssue"/> and the methods on
/// <see cref="FakeIssue"/>. To serve a new endpoint, add a route in the constructor. To make one
/// request misbehave, use <see cref="StubHttpHandler.Override"/> on <see cref="Handler"/>.
/// Responses always carry names, emails and summaries, asked for or not, so the privacy scan means something.
/// </remarks>
public sealed partial class FakeJira
{
    public const string SiteUrl = "https://example.invalid/";
    public const long BoardId = 400001;
    public const string ProjectKey = "FAKE";
    public const string SprintFieldId = "customfield_10020";
    public const string StoryPointFieldId = "customfield_10016";
    public const string IssueTypeStoryId = "800001";
    public const string ResolutionDescription = "Synthetic resolution description that must never be stored";
    public const string StatusDescription = "Synthetic status description that must never be stored";

    private readonly Lock _gate = new();
    private readonly List<FakeSprint> _sprints = [];
    private readonly List<FakeIssue> _issues = [];
    private readonly Dictionary<string, string> _idsByKey = [];
    private readonly List<IReadOnlyList<string>> _searchAnswers = [];
    private readonly Dictionary<string, (List<FakeIssue> Found, int Answer, int Offset)> _searchPages = [];
    private readonly Dictionary<string, string> _statusNames = Workflow.BoardOrder.ToDictionary(status => status.Id, status => status.DefaultName);
    private readonly HashSet<string> _deletedStatusIds = [];
    private List<FakePerson>? _servedOncePer;
    private int _nextIssueId = 900001;
    private readonly Dictionary<string, (List<(FakeIssue Issue, FakeHistory History)> Found, int Offset)> _changelogPages = [];
    private int _nextHistoryId = 200001;
    private int _nextPageToken = 2;

    public FakeJira()
    {
        Handler = new StubHttpHandler()
            .On(HttpMethod.Get, $"/rest/agile/1.0/board/{BoardId}/sprint", request => Respond(Sprints(request)))
            .On(HttpMethod.Get, "/rest/api/3/status", _ => Respond(Statuses()))
            .On(HttpMethod.Post, "/rest/api/3/search/jql", request => Respond(Search(request)))
            .On(HttpMethod.Post, "/rest/api/3/changelog/bulkfetch", request => Respond(Changelogs(request)));
        AddDiscoverRoutes();
        AddDevelopmentRoutes();
    }

    public StubHttpHandler Handler { get; }

    /// <summary>Runs before each of the site's own answers, for example to move the clock as if the fetch took time.</summary>
    public Action? BeforeResponse { get; set; }

    /// <summary>
    /// The time zone of the Jira account the tool signs in with: a quoted JQL date is read in it (research
    /// note 05). The team's zone by default; the tool does not know it.
    /// </summary>
    public TimeZoneInfo AccountTimeZone { get; set; } = TimeZoneInfo.FindSystemTimeZoneById(TeamTime.ZoneId);

    /// <summary>
    /// Serves the values of story point history as JSON numbers instead of text. The schema says text; a number
    /// field's values being numbers is the other thing a real site could do.
    /// </summary>
    public bool PointHistoryAsNumbers { get; set; }

    /// <summary>Which of the two documented response shapes to serve.</summary>
    public JiraShapes Shapes { get; set; } = JiraShapes.AsSchemas;

    /// <summary>
    /// The most issues one page of the search holds, whatever the request asks for: Jira may return fewer
    /// than asked. Further issues come on later pages, each asked for with the token of the page before.
    /// </summary>
    public int SearchPageSize { get; set; } = 1000;

    /// <summary>When set, each search page after the first starts with the last issue of the page before, again.</summary>
    public bool RepeatsIssueOnNextPage { get; set; }

    /// <summary>The most sprints one page of the board's sprint list holds. The rest comes when asked for with <c>startAt</c>.</summary>
    public int SprintPageSize { get; set; } = 50;

    /// <summary>How a page of the sprint list says whether more follow.</summary>
    public SprintListEnd SprintListSays { get; set; } = SprintListEnd.IsLastAndTotal;

    /// <summary>The most history entries one page of the bulk changelog holds. Further entries come on later pages.</summary>
    public int ChangelogPageSize { get; set; } = 10000;

    /// <summary>
    /// When set, each bulk changelog page after the first starts with the last entry of the page before, again
    /// (ADR-0004: the endpoint can return duplicate entries depending on page size).
    /// </summary>
    public bool RepeatsHistoryOnNextPage { get; set; }

    /// <summary>
    /// Serves every issue once per person from now on: copies alike in everything but ID, key and assignee
    /// (an issue's own <see cref="FakeIssue.AssignedTo"/> is not used). A figure is shown only for a team of
    /// five with three assignees behind the figure (ADR-0003), so a test about any other rule calls this with
    /// <see cref="People.Team"/> and expects every count multiplied by the number of people. A figure taken from
    /// one value, or from values that are all alike, is unchanged. A test about how values are ranked (a median
    /// or P85 over different values) must not use this: it gives each issue its own assignee instead.
    /// </summary>
    public void ServeEachIssueOncePer(IReadOnlyList<FakePerson> people)
    {
        lock (_gate)
        {
            _servedOncePer = [.. people];
        }
    }

    /// <summary>The issues as the site serves them: each one as it is, or once per person (<see cref="ServeEachIssueOncePer"/>).</summary>
    private List<FakeIssue> Served()
    {
        lock (_gate)
        {
            return _servedOncePer is null
                ? [.. _issues]
                : [.. _issues.SelectMany(issue => _servedOncePer.Select((person, copy) => issue.CopyFor(person, copy == 0 ? "" : $"{copy:00}")))];
        }
    }

    public IReadOnlyList<FakeIssue> Issues
    {
        get
        {
            lock (_gate)
            {
                return [.. _issues];
            }
        }
    }

    /// <summary>
    /// The issue keys each search answered with, one entry per search (all the pages the tool asked for
    /// together), oldest first: what the tool fetched, whatever JQL it used to ask.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> SearchAnswers
    {
        get
        {
            lock (_gate)
            {
                return [.. _searchAnswers];
            }
        }
    }

    /// <summary>
    /// Every piece of personal or free text the site can serve: account IDs, display names and emails
    /// (assignees and changelog authors alike), issue summaries and descriptions, sprint goals, the
    /// resolution and status descriptions, and of a development link its address, its title, its branch names,
    /// the name of the repository it is in, and the people it names with the addresses of their pictures. None of it may appear in the database, a report or the console output.
    /// </summary>
    public IReadOnlyList<string> ForbiddenText =>
    [
        .. People.All.SelectMany(person => new[] { person.AccountId, person.DisplayName, person.Email }),
        .. Issues.SelectMany(issue => new[] { issue.Summary, issue.Description }),
        .. SprintList().Select(sprint => sprint.Goal),
        ResolutionDescription,
        StatusDescription,

        // What a development link's records hold besides the address and the SHA the tool reads: people and
        // the addresses of their pictures, a title, branch names, the name of a repository, a commit's message
        // and the path of a file it changed.
        .. DevelopmentLinks.SelectMany(link => new[] { link.Title, link.BranchName, link.Url }),
        .. DevelopmentLinks.Count > 0
            ? [FakeDevelopmentLink.AuthorName, FakeDevelopmentLink.ReviewerName, FakeDevelopmentLink.AuthorAvatar, FakeDevelopmentLink.ReviewerAvatar, FakeDevelopmentLink.RepositoryName, FakeDevelopmentLink.CommitMessage, FakeDevelopmentLink.CommitFilePath]
            : Array.Empty<string>(),
    ];

    /// <summary>
    /// Adds a sprint that has started. With <paramref name="completed"/> it is closed; without, it is the active sprint.
    /// <paramref name="originBoardId"/> is the board the sprint was created on; null leaves the field out of the response.
    /// </summary>
    public FakeSprint AddSprint(long id, string name, DateTimeOffset start, DateTimeOffset plannedEnd, DateTimeOffset? completed = null, long? originBoardId = BoardId) =>
        Add(new FakeSprint(id, name, completed is null ? "active" : "closed", start, plannedEnd, completed, originBoardId));

    /// <summary>Adds a closed sprint for which Jira gives no completion time, and a planned end only if one is passed.</summary>
    public FakeSprint AddClosedSprintWithoutCompletion(long id, string name, DateTimeOffset start, DateTimeOffset? plannedEnd = null) =>
        Add(new FakeSprint(id, name, "closed", start, plannedEnd, Completed: null, BoardId));

    /// <summary>Adds a closed sprint for which Jira gives no start date.</summary>
    public FakeSprint AddClosedSprintWithoutStart(long id, string name, DateTimeOffset? completed = null) =>
        Add(new FakeSprint(id, name, "closed", Start: null, PlannedEnd: null, completed, BoardId));

    /// <summary>Adds a sprint that has not started. Jira lets a future sprint carry planned dates, or none.</summary>
    public FakeSprint AddFutureSprint(long id, string name, DateTimeOffset? plannedStart = null, DateTimeOffset? plannedEnd = null) =>
        Add(new FakeSprint(id, name, "future", plannedStart, plannedEnd, Completed: null, BoardId));

    private FakeSprint Add(FakeSprint sprint)
    {
        lock (_gate)
        {
            _sprints.Add(sprint);
        }

        return sprint;
    }

    private List<FakeSprint> SprintList()
    {
        lock (_gate)
        {
            return [.. _sprints];
        }
    }

    /// <summary>Adds an unassigned issue created in <paramref name="createdIn"/> (New by default). Chain <see cref="FakeIssue"/> methods to give it history.</summary>
    public FakeIssue AddIssue(string key, DateTimeOffset created, FakeStatus? createdIn = null)
    {
        lock (_gate)
        {
            var issue = new FakeIssue(this, (_nextIssueId++).ToString(CultureInfo.InvariantCulture), key, created, createdIn ?? Workflow.New);
            _issues.Add(issue);
            _idsByKey[key] = issue.Id;
            return issue;
        }
    }

    /// <summary>
    /// The Jira issue ID of the issue added with <paramref name="key"/>, also after it was deleted from the
    /// site. The store identifies an issue by this ID and never holds its key (owner decision D52).
    /// </summary>
    public string IdOf(string key)
    {
        lock (_gate)
        {
            return _idsByKey[key];
        }
    }

    /// <summary>
    /// The start of every row about the issue added with <paramref name="key"/> in
    /// <see cref="PipelineHarness.ReadStoreContentAsync"/>: its tables' first column is the issue ID.
    /// </summary>
    public string StoredRowOf(string key) => $"\n{IdOf(key)} | ";

    /// <summary>Deletes an issue from the site: no search finds it again, and nothing says it is gone.</summary>
    public void Delete(FakeIssue issue)
    {
        lock (_gate)
        {
            _issues.Remove(issue);
        }
    }

    /// <summary>Puts an issue taken off the site with <see cref="Delete"/> back, in its old place.</summary>
    public void Restore(FakeIssue issue)
    {
        lock (_gate)
        {
            _issues.Add(issue);
            _issues.Sort((left, right) => long.Parse(left.Id, CultureInfo.InvariantCulture).CompareTo(long.Parse(right.Id, CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Takes a sprint off the board's sprint list, as when it is deleted: nothing says it is gone.</summary>
    public void RemoveSprint(FakeSprint sprint)
    {
        lock (_gate)
        {
            _sprints.Remove(sprint);
        }
    }

    /// <summary>How many issues <see cref="AddTeam(long[])"/> delivers in each sprint: one for each of three people.</summary>
    public const int TeamDeliveries = 3;

    /// <summary>
    /// Gives the sprints a team whose delivered count is shown: a count needs a team of five and three distinct
    /// assignees among the delivered issues (ADR-0003; owner decision D49). A test about delivered counts calls
    /// this after adding its sprints and expects <see cref="TeamDeliveries"/> more than it delivers itself.
    /// <list type="bullet">
    /// <item>One issue per person of <see cref="People.Team"/>, listed in the sprints since 2 January 2026 and
    /// left in New. These five show in New in the sprints' time in status.</item>
    /// <item>In each of the sprints the site has by now and that has started: three issues of three of those
    /// people, moved from New to Done one minute into the sprint. They are in no sprint and never in a work
    /// status, so they add to the delivered count and to neither table.</item>
    /// </list>
    /// </summary>
    public void AddTeam(params long[] sprintIds) => AddTeam(TeamTime.Local(2026, 1, 2, 9), sprintIds);

    /// <summary>
    /// <see cref="AddTeam(long[])"/> with the five issues that stay in New created at <paramref name="created"/>:
    /// earlier, for sprints before January 2026, or later than the test's other issues, so that a search
    /// ordered by update time returns them last.
    /// </summary>
    public void AddTeam(DateTimeOffset created, params long[] sprintIds)
    {
        AddIdleTeam(created, sprintIds);

        foreach (var sprint in SprintList().Where(sprint => sprintIds.Contains(sprint.Id) && sprint.State != "future" && sprint.Start is not null))
        {
            var start = sprint.Start!.Value;
            foreach (var (person, number) in People.Team.Take(TeamDeliveries).Select((person, index) => (person, index + 1)))
            {
                AddIssue($"{ProjectKey}-{sprint.Id}9{number}", start.AddHours(-1)).AssignedTo(person).Moved(start.AddMinutes(1), Workflow.Done);
            }
        }
    }

    /// <summary>
    /// The part of <see cref="AddTeam(DateTimeOffset, long[])"/> that delivers nothing: one issue per person of
    /// <see cref="People.Team"/>, created at <paramref name="created"/>, listed in the sprints and left in New.
    /// For a test whose own delivered issues have three assignees among them, or that counts what is fetched.
    /// </summary>
    public void AddIdleTeam(DateTimeOffset created, params long[] sprintIds)
    {
        foreach (var (person, number) in People.Team.Select((person, index) => (person, index + 1)))
        {
            AddIssue($"{ProjectKey}-{9000 + number}", created).AssignedTo(person).InSprints(sprintIds);
        }
    }

    /// <summary>Renames a status everywhere the site reports it. Its ID stays the same.</summary>
    public void RenameStatus(FakeStatus status, string name)
    {
        lock (_gate)
        {
            _statusNames[status.Id] = name;
        }
    }

    /// <summary>Takes a status off the site's status list. History that names it by ID stays as it is. Use one no issue is in now.</summary>
    public void DeleteStatus(FakeStatus status)
    {
        lock (_gate)
        {
            _deletedStatusIds.Add(status.Id);
        }
    }

    internal string NameOf(FakeStatus status)
    {
        lock (_gate)
        {
            return _statusNames[status.Id];
        }
    }

    internal string NextHistoryId()
    {
        lock (_gate)
        {
            return (_nextHistoryId++).ToString(CultureInfo.InvariantCulture);
        }
    }

    private HttpResponseMessage Respond(JsonNode body)
    {
        BeforeResponse?.Invoke();
        return new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    private JsonObject Sprints(StubRequest request)
    {
        var all = SprintList();
        var startAt = request.Query.TryGetValue("startAt", out var asked) ? int.Parse(asked, CultureInfo.InvariantCulture) : 0;
        var sprints = all.Skip(startAt).Take(SprintPageSize).ToList();

        var values = new JsonArray();
        foreach (var sprint in sprints)
        {
            var value = new JsonObject
            {
                ["id"] = sprint.Id,
                ["self"] = $"{SiteUrl}rest/agile/1.0/sprint/{sprint.Id}",
                ["state"] = sprint.State,
                ["name"] = sprint.Name,
                ["goal"] = sprint.Goal,
            };

            // Jira leaves unset fields out of a sprint instead of sending null.
            if (sprint.Start is { } start)
            {
                value["startDate"] = AgileTime(start);
            }

            if (sprint.PlannedEnd is { } plannedEnd)
            {
                value["endDate"] = AgileTime(plannedEnd);
            }

            if (sprint.Completed is { } completed)
            {
                value["completeDate"] = AgileTime(completed);
            }

            if (sprint.OriginBoardId is { } originBoardId)
            {
                value["originBoardId"] = originBoardId;
            }

            values.Add(value);
        }

        // The documented envelope carries both isLast and total, and calls total optional (research note 05).
        var page = new JsonObject { ["maxResults"] = SprintPageSize, ["startAt"] = startAt };
        if (SprintListSays is SprintListEnd.IsLastAndTotal or SprintListEnd.TotalOnly)
        {
            page["total"] = all.Count;
        }

        if (SprintListSays is SprintListEnd.IsLastAndTotal or SprintListEnd.IsLastOnly)
        {
            page["isLast"] = startAt + sprints.Count >= all.Count;
        }

        page["values"] = values;
        return page;
    }

    private JsonArray Statuses()
    {
        lock (_gate)
        {
            return new(Workflow.BoardOrder.Where(status => !_deletedStatusIds.Contains(status.Id)).Select(status => (JsonNode)StatusDetails(status)).ToArray());
        }
    }

    private JsonObject Search(StubRequest request)
    {
        // A first page runs the search and remembers its result; a later page continues it from its token.
        List<FakeIssue> found;
        int answer;
        int offset;
        if (PageToken(request) is { } token)
        {
            lock (_gate)
            {
                (found, answer, offset) = _searchPages.TryGetValue(token, out var next)
                    ? next
                    : throw new InvalidOperationException($"FakeJira: the search was asked for a page token it never gave: {token}");
            }
        }
        else
        {
            RequireStableOrder(request);
            var updatedSince = UpdatedSince(request);
            found = [.. Served().Where(issue => issue.Updated >= updatedSince).OrderBy(issue => issue.Updated).ThenBy(issue => long.Parse(issue.Id, CultureInfo.InvariantCulture))];
            offset = 0;
            lock (_gate)
            {
                answer = _searchAnswers.Count;
                _searchAnswers.Add([]);
            }
        }

        var served = found.Skip(offset).Take(SearchPageSize).ToList();
        var reached = offset + served.Count;

        // An issue updated while the search is being paged moves towards the end and is met again.
        if (RepeatsIssueOnNextPage && offset > 0)
        {
            served.Insert(0, found[offset - 1]);
        }

        lock (_gate)
        {
            _searchAnswers[answer] = [.. _searchAnswers[answer], .. served.Select(issue => issue.Key)];
        }

        var issues = new JsonArray();
        foreach (var issue in served)
        {
            issues.Add(new JsonObject
            {
                ["expand"] = "",
                ["id"] = issue.Id,
                ["key"] = issue.Key,
                ["self"] = $"{SiteUrl}rest/api/3/issue/{issue.Id}",
                ["fields"] = new JsonObject
                {
                    ["summary"] = issue.Summary,
                    ["description"] = issue.Description,
                    ["issuetype"] = IssueTypeDetails(issue.Type),
                    ["status"] = StatusDetails(issue.Status),
                    ["resolution"] = issue.ResolutionId is null ? null : new JsonObject { ["id"] = issue.ResolutionId, ["name"] = "Fake Resolution", ["description"] = ResolutionDescription },
                    ["assignee"] = issue.Assignee is null ? null : UserDetails(issue.Assignee),
                    ["created"] = PlatformTime(issue.Created),
                    ["updated"] = PlatformTime(issue.Updated),
                    [SprintFieldId] = SprintField(issue),
                    [StoryPointFieldId] = issue.StoryPoints,
                },
            });
        }

        var page = new JsonObject { ["issues"] = issues };
        if (reached < found.Count)
        {
            var nextToken = NextPageToken("SEARCH");
            lock (_gate)
            {
                _searchPages[nextToken] = (found, answer, reached);
            }

            page["isLast"] = false;
            page["nextPageToken"] = nextToken;
        }
        else
        {
            page["isLast"] = true;
            AddLastPageToken(page);
        }

        return page;
    }

    /// <summary>The page token a request's body carries, or null on a request for a first page.</summary>
    private static string? PageToken(StubRequest request)
    {
        using var body = JsonDocument.Parse(request.Body);
        return body.RootElement.TryGetProperty("nextPageToken", out var token) ? token.GetString() : null;
    }

    private string NextPageToken(string kind)
    {
        lock (_gate)
        {
            return $"FAKE_{kind}_TOKEN_{_nextPageToken++}";
        }
    }

    /// <summary>
    /// The lower bound on <c>updated</c> in the search's JQL: a quoted date, or date and minute, read in
    /// <see cref="AccountTimeZone"/> (research note 05; owner decision D26). A search without one fails the
    /// test: Jira refuses unbounded JQL.
    /// </summary>
    private DateTimeOffset UpdatedSince(StubRequest request)
    {
        using var body = JsonDocument.Parse(request.Body);
        var jql = body.RootElement.GetProperty("jql").GetString() ?? "";
        var bound = System.Text.RegularExpressions.Regex.Match(jql, """\bupdated >= "(?<quoted>[^"]+)"(?= |$)""");
        if (bound.Groups["quoted"].Success)
        {
            var wallClock = DateTime.ParseExact(bound.Groups["quoted"].Value, ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy/MM/dd", "yyyy/MM/dd HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None);
            return new DateTimeOffset(wallClock, AccountTimeZone.GetUtcOffset(wallClock));
        }

        throw new InvalidOperationException($"FakeJira: the search JQL has no lower bound on updated that the fake understands: {jql}");
    }

    /// <summary>
    /// The fake pages a search by update time and then by issue ID, the one order that keeps issues updated in
    /// the same instant in place from page to page. A search that asks for another order fails the test.
    /// </summary>
    private static void RequireStableOrder(StubRequest request)
    {
        using var body = JsonDocument.Parse(request.Body);
        var jql = body.RootElement.GetProperty("jql").GetString() ?? "";
        if (!jql.EndsWith(" ORDER BY updated ASC, id ASC", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"FakeJira: the search JQL does not order by updated and then by ID, so its pages are not stable: {jql}");
        }
    }

    /// <summary>The Sprint field of a search result: null when the issue is in no sprint, otherwise one object per sprint.</summary>
    private JsonArray? SprintField(FakeIssue issue)
    {
        if (issue.SprintIds.Count == 0)
        {
            return null;
        }

        var known = SprintList().ToDictionary(sprint => sprint.Id);
        return new JsonArray([.. issue.SprintIds.Select(id =>
        {
            // The field's shape differs from the board's sprint list: boardId, not originBoardId.
            var value = new JsonObject { ["id"] = id, ["name"] = SprintName(id), ["state"] = "closed", ["boardId"] = BoardId };
            if (known.TryGetValue(id, out var sprint))
            {
                value["name"] = sprint.Name;
                value["state"] = sprint.State;
                value["goal"] = sprint.Goal;
            }

            return (JsonNode)value;
        })]);
    }

    /// <summary>The name the fake gives a sprint in changelog text.</summary>
    internal static string SprintName(long id) => $"Fake Sprint {id}";

    private JsonObject Changelogs(StubRequest request)
    {
        // A first page collects the histories asked for; a later page continues from its token.
        List<(FakeIssue Issue, FakeHistory History)> found;
        int offset;
        if (PageToken(request) is { } token)
        {
            lock (_gate)
            {
                (found, offset) = _changelogPages.TryGetValue(token, out var next)
                    ? next
                    : throw new InvalidOperationException($"FakeJira: the bulk changelog was asked for a page token it never gave: {token}");
            }
        }
        else
        {
            using var body = JsonDocument.Parse(request.Body);
            var asked = body.RootElement.GetProperty("issueIdsOrKeys").EnumerateArray().Select(id => id.GetString()).ToHashSet();
            var fieldIds = body.RootElement.TryGetProperty("fieldIds", out var fields)
                ? fields.EnumerateArray().Select(id => id.GetString()).ToHashSet()
                : null;

            // An entry without a field ID is served whatever fields were asked for: nothing documents what the
            // filter does with one, and this is the harder case for the tool.
            // Oldest history first, then by issue ID: one issue's histories can be spread over several pages (research note 05).
            found = [.. Served().Where(issue => asked.Contains(issue.Id) || asked.Contains(issue.Key))
                .SelectMany(issue => issue.Histories.Where(history => fieldIds is null || history.WithoutFieldId || fieldIds.Contains(history.FieldId)).Select(history => (issue, history)))
                .OrderBy(entry => entry.history.At)
                .ThenBy(entry => entry.issue.Id, StringComparer.Ordinal)];
            offset = 0;
        }

        var served = found.Skip(offset).Take(ChangelogPageSize).ToList();
        var reached = offset + served.Count;

        // ADR-0004: depending on the page size, the endpoint can return an entry again on the next page.
        if (RepeatsHistoryOnNextPage && offset > 0)
        {
            served.Insert(0, found[offset - 1]);
        }

        var logs = new JsonArray();
        foreach (var issue in served.GroupBy(entry => entry.Issue))
        {
            var histories = new JsonArray();
            foreach (var (_, history) in issue)
            {
                histories.Add(new JsonObject
                {
                    ["id"] = history.Id,
                    ["author"] = UserDetails(history.Author),
                    ["created"] = Shapes == JiraShapes.AsExamples ? history.At.ToUnixTimeMilliseconds() : PlatformTime(history.At),
                    ["items"] = new JsonArray(ChangeItem(history)),
                });
            }

            logs.Add(new JsonObject { ["issueId"] = issue.Key.Id, ["changeHistories"] = histories });
        }

        var page = new JsonObject { ["issueChangeLogs"] = logs };
        if (reached < found.Count)
        {
            var nextToken = NextPageToken("CHANGELOG");
            lock (_gate)
            {
                _changelogPages[nextToken] = (found, reached);
            }

            page["nextPageToken"] = nextToken;
        }
        else
        {
            AddLastPageToken(page);
        }

        return page;
    }

    private JsonObject ChangeItem(FakeHistory history)
    {
        var item = new JsonObject
        {
            ["field"] = history.FieldName,
            ["fieldtype"] = history.FieldId.StartsWith("customfield_", StringComparison.Ordinal) ? "custom" : "jira",
        };
        if (!history.WithoutFieldId)
        {
            item["fieldId"] = history.FieldId;
        }

        item["from"] = HistoryValue(history, history.From);
        item["fromString"] = HistoryValue(history, history.FromText);
        item["to"] = HistoryValue(history, history.To);
        item["toString"] = HistoryValue(history, history.ToText);
        return item;
    }

    private JsonNode? HistoryValue(FakeHistory history, string? value) =>
        value is not null && PointHistoryAsNumbers && history.FieldId == StoryPointFieldId
            ? JsonValue.Create(double.Parse(value, CultureInfo.InvariantCulture))
            : value;

    private void AddLastPageToken(JsonObject page)
    {
        if (Shapes == JiraShapes.AsSchemas)
        {
            page["nextPageToken"] = null;
        }
    }

    private static JsonObject IssueTypeDetails(FakeIssueType type)
    {
        var details = new JsonObject { ["id"] = type.Id, ["name"] = type.Name, ["subtask"] = type.Subtask };
        if (type.HierarchyLevel is { } level)
        {
            details["hierarchyLevel"] = level;
        }

        return details;
    }

    private JsonObject StatusDetails(FakeStatus status) => new()
    {
        ["self"] = $"{SiteUrl}rest/api/3/status/{status.Id}",
        ["id"] = status.Id,
        ["name"] = NameOf(status),
        ["description"] = StatusDescription,
        ["statusCategory"] = new JsonObject { ["id"] = status.CategoryKey switch { "new" => 2, "done" => 3, _ => 4 }, ["key"] = status.CategoryKey, ["name"] = status.CategoryKey },
    };

    private static JsonObject UserDetails(FakePerson person) => new()
    {
        ["self"] = $"{SiteUrl}rest/api/3/user?accountId={person.AccountId}",
        ["accountId"] = person.AccountId,
        ["accountType"] = "atlassian",
        ["active"] = true,
        ["displayName"] = person.DisplayName,
        ["emailAddress"] = person.Email,
        ["timeZone"] = "Etc/UTC",
    };

    /// <summary>The platform API's documented style: milliseconds and an offset without a colon.</summary>
    private static string PlatformTime(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture) + "+0000";

    /// <summary>The Agile API's style on real sites: UTC with a Z suffix.</summary>
    private static string AgileTime(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
