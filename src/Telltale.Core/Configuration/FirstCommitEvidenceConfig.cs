namespace Telltale.Core.Configuration;

/// <summary>
/// The <c>firstCommitEvidence</c> setting (GLOSSARY: First attributed PR commit; owner decision D117). Its
/// presence turns the first-commit evidence on: issue keys are stored, pull requests are matched to issues by
/// the key in their source branch, the commit history of each matched pull request is read, and reports get
/// the section that sets an issue's first commit time beside its first entry into a work status. The setting
/// may be left out: then nothing of this is asked of any host, nothing of it is stored, and every report and
/// metric view is what it is without it. It needs a pull request host (<c>github</c> or <c>ado</c>).
/// </summary>
public sealed record FirstCommitEvidenceConfig
{
    /// <summary>
    /// The IDs of the issue types left out of the evidence, e.g. the type the team files spikes under: an
    /// issue of such a type is in neither the numbers of issues nor the offsets. Jira's own figures still
    /// count it. The list is required, and may be empty.
    /// </summary>
    public required IReadOnlyList<string> ExcludedIssueTypeIds { get; init; }
}

/// <summary>The <c>firstCommitEvidence</c> setting, checked. Made only by <see cref="TelltaleSettings.From"/>.</summary>
/// <param name="ExcludedIssueTypeIds">The IDs of the issue types left out, each once.</param>
public sealed record FirstCommitEvidenceSettings(IReadOnlySet<string> ExcludedIssueTypeIds)
{
    /// <summary>The setting's name in the configuration file, as a message names it.</summary>
    public const string Name = "firstCommitEvidence";
}
