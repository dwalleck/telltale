using System.Text.Json;
using System.Text.Json.Serialization;
using Telltale.Core.Configuration;

namespace Telltale.Cli;

/// <summary>
/// Refuses the configuration file's <c>minimumGroupSize</c>, a setting the tool no longer has (ADR-0009), with
/// <see cref="RemovedMinimumGroupSize.Refused"/>. It refuses at the setting's first token, a null included,
/// and reads nothing under it: what was typed there is never repeated (owner decisions D43, D110).
/// </summary>
internal sealed class RemovedMinimumGroupSizeConverter : JsonConverter<RemovedMinimumGroupSize>
{
    /// <summary>A <c>null</c> is refused here, not read as the setting being left out.</summary>
    public override bool HandleNull => true;

    public override RemovedMinimumGroupSize Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new JsonException(RemovedMinimumGroupSize.Refused);

    /// <summary>Nothing writes the setting: <c>discover</c> leaves it out of a new file.</summary>
    public override void Write(Utf8JsonWriter writer, RemovedMinimumGroupSize value, JsonSerializerOptions options) =>
        throw new NotSupportedException("minimumGroupSize is never written.");
}
