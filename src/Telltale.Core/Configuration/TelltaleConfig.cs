namespace Telltale.Core.Configuration;

/// <summary>
/// The configuration file's content. It holds no secrets: the Jira email, the API token and the
/// hashing salt come from the secret store. It does name the Jira site and its projects, so it is
/// kept out of this repository, which is public (<c>.gitignore</c> lists <c>/config/</c>). Every setting
/// here is read by something: a setting is added by the change that first uses it, so the file
/// never accepts a value that has no effect. The one name kept for a setting that is gone,
/// <see cref="MinimumGroupSize"/>, is refused wherever it is written.
/// </summary>
public sealed record TelltaleConfig
{
    public required JiraConfig Jira { get; init; }

    /// <summary>
    /// The role of each workflow status by status ID: "not started", "work", "blocked" or "done".
    /// The order the statuses are listed in is board order: reports list statuses in it. The type keeps
    /// that order by contract, which a plain dictionary does not.
    /// </summary>
    public required OrderedDictionary<string, string> StatusRoles { get; init; }

    /// <summary>
    /// The IDs of the resolutions that mean an issue was abandoned (closed without being done, e.g. "Won't Do").
    /// An issue in a done status with one of them is not delivered. The list may be empty.
    /// </summary>
    public required IReadOnlyList<string> AbandonedResolutionIds { get; init; }

    /// <summary>The team's time zone as an IANA ID, e.g. "America/Chicago".</summary>
    public required string TimeZone { get; init; }

    /// <summary>
    /// The organization's holidays, as dates in the team's time zone, e.g. <c>"2026-01-19"</c>. A holiday is not a
    /// business day. The list is required, and may be empty (ADR-0001).
    /// </summary>
    public required IReadOnlyList<DateOnly> Holidays { get; init; }

    /// <summary>
    /// The IDs of the sprints the baseline is drawn from (GLOSSARY: Baseline), e.g. <c>"41"</c>: a list fixed before
    /// the evaluation starts. Reports show baseline figures pooled over these sprints. The setting may be left out
    /// or empty: then there is no baseline, and reports show none.
    /// </summary>
    public IReadOnlyList<string> BaselineSprintIds { get; init; } = [];

    /// <summary>
    /// A setting the tool no longer has (ADR-0009). It is always null: a file that has it, with whatever
    /// value, is refused by the file's reader with <see cref="RemovedMinimumGroupSize.Refused"/>.
    /// </summary>
    public RemovedMinimumGroupSize? MinimumGroupSize { get; init; }

    /// <summary>
    /// The statuses checked for brief visits (GLOSSARY: Brief visit), by status ID, each with its threshold: the
    /// shortest believable stay in minutes of clock time, e.g. <c>{ "10001": 5 }</c> (owner decisions D58, D59).
    /// A status not listed is not checked. The setting may be left out or empty: then nothing is checked.
    /// <see cref="TelltaleSettings.CheckedBriefVisitThresholds"/> refuses the rest: a status that has no role in
    /// <see cref="StatusRoles"/> or has the done role, and a threshold that is not above zero, is too large to
    /// be a length of time, or rounds to no time at all. A threshold may be a fraction of a minute. The file's
    /// reader also refuses a null or anything else that is not an object, a threshold that is not written as
    /// a number, and a status listed twice.
    /// </summary>
    public BriefVisitThresholdsInMinutes BriefVisitThresholds { get; init; } = BriefVisitThresholdsInMinutes.None;

    /// <summary>
    /// What is done with brief visits (GLOSSARY: Treatment; owner decision D83), e.g.
    /// <c>{ "timeInStatus": "exclude", "cycleTime": "count" }</c>: each part is <c>count</c> or <c>exclude</c>. The setting may be left out, and so may a part: both mean
    /// <c>count</c>, under which brief visits are counted and no figure is changed. The file's reader refuses a
    /// null or anything else that is not an object, a part it does not know, a part written twice and a value
    /// that is neither label. <see cref="TelltaleSettings.CheckedBriefVisitTreatment"/> refuses <c>exclude</c>
    /// while no status is listed in <see cref="BriefVisitThresholds"/>, and <c>exclude</c> for cycle time while
    /// no listed status has the work role: nothing could be left out.
    /// </summary>
    public BriefVisitTreatmentSetting BriefVisitTreatment { get; init; } = BriefVisitTreatmentSetting.None;

    /// <summary>
    /// Where pull requests are read from on GitHub (see <see cref="GitHubConfig"/>). The setting may be left
    /// out: then nothing is asked of GitHub and reports have no pull request section. Each pull request host
    /// has a setting, a record and a file of its own.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("github")]
    public GitHubConfig? GitHub { get; init; }

    /// <summary>
    /// Where pull requests are read from on Azure DevOps (see <see cref="AdoConfig"/>). The setting may be left
    /// out: then nothing is asked of Azure DevOps. It does not depend on <see cref="GitHub"/>: either host is
    /// configured without the other.
    /// </summary>
    public AdoConfig? Ado { get; init; }

    /// <summary>
    /// Turns the first-commit evidence on (see <see cref="FirstCommitEvidenceConfig"/>; owner decision D117).
    /// The setting may be left out: then nothing of it is collected, stored or reported. With it,
    /// <see cref="GitHub"/> or <see cref="Ado"/> must be configured.
    /// </summary>
    public FirstCommitEvidenceConfig? FirstCommitEvidence { get; init; }
}

/// <summary>Where the team's work lives in Jira.</summary>
public sealed record JiraConfig
{
    /// <summary>The site's base address, e.g. <c>https://example.atlassian.net/</c>.</summary>
    public required Uri SiteUrl { get; init; }

    /// <summary>The team's Scrum board.</summary>
    public required long BoardId { get; init; }

    /// <summary>The keys of the board's projects, e.g. <c>PAY</c>. Issues are searched in these projects only.</summary>
    public required IReadOnlyList<string> ProjectKeys { get; init; }

    /// <summary>The Sprint custom field, e.g. <c>customfield_10020</c>. Its value and history say which sprints an issue belonged to, and when.</summary>
    public required string SprintFieldId { get; init; }

    /// <summary>The story point custom field, e.g. <c>customfield_10016</c>.</summary>
    public required string StoryPointFieldId { get; init; }

    /// <summary>The backfill fetches issues updated on or after this date.</summary>
    public required DateOnly BackfillStart { get; init; }
}
