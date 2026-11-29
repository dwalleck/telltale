namespace Telltale.Core.Configuration;

/// <summary>
/// The <c>minimumGroupSize</c> setting, which the tool no longer has (ADR-0009, owner decision D115): no
/// figure is withheld for the number of people behind it. The configuration file's reader still knows the
/// name, so that a file which has the setting is refused with <see cref="Refused"/>, by every command and by
/// <c>discover</c>, and not in the reader's own words for a name it never knew. Nothing typed under the
/// setting is read, so nothing typed there is repeated. No value of this type is ever made.
/// </summary>
public sealed record RemovedMinimumGroupSize
{
    /// <summary>What is said of a configuration file that has the setting, whatever is written under it.</summary>
    public const string Refused = "minimumGroupSize is a setting the tool no longer has, because no figure is withheld for the number of people behind it. Delete it from the file.";

    private RemovedMinimumGroupSize()
    {
    }
}
