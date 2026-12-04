using System.Text;
using Telltale.Core;

namespace Telltale.Reporting;

/// <summary>
/// Writes a sprint's report and its summary as a pair (owner decision D164): a new report beside an earlier
/// run's summary would disagree with it. Each is written to a temporary file in the same folder, and only when
/// both are there is each put in its place, the report first. So a failure before that, a cancellation among
/// them, leaves both earlier files as they were and no temporary file. A file in the way that cannot be replaced
/// (read-only, or open in a program that locks it) is found before anything is written. What can still fail is
/// putting the summary in place after the report; its message says which file was written and which was not.
/// </summary>
internal static class ReportFiles
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Writes both files into <paramref name="directory"/> and returns their paths.</summary>
    public static async Task<(string Report, string Summary)> WriteAsync(string directory, string reportName, string report, string summaryName, string summary, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var reportPath = Path.Combine(directory, reportName);
        var summaryPath = Path.Combine(directory, summaryName);
        var neither = $"Neither {reportPath} nor {summaryPath} was written.";
        RequireReplaceable(reportPath, neither);
        RequireReplaceable(summaryPath, neither);

        var reportTemporary = TemporaryPath(directory, reportName);
        var summaryTemporary = TemporaryPath(directory, summaryName);
        try
        {
            await File.WriteAllTextAsync(reportTemporary, report, Utf8WithoutBom, cancellationToken);
            await File.WriteAllTextAsync(summaryTemporary, summary, Utf8WithoutBom, cancellationToken);

            // From here on nothing is cancelled: the two are put in place one straight after the other.
            try
            {
                File.Move(reportTemporary, reportPath, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new UserFacingException($"A file could not be read or written: {exception.Message} {neither}", exception);
            }

            try
            {
                File.Move(summaryTemporary, summaryPath, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new UserFacingException($"Wrote {reportPath}, but not {summaryPath}: {exception.Message} Run report again for this sprint once that file can be written.", exception);
            }
        }
        finally
        {
            DeleteIfLeft(reportTemporary);
            DeleteIfLeft(summaryTemporary);
        }

        return (reportPath, summaryPath);
    }

    /// <summary>
    /// Refuses, before anything is written, a file at <paramref name="path"/> that could not be replaced: one
    /// opened for writing and shared with no one fails when the file is read-only or another program holds it.
    /// The file is not changed. A path with no file in the way passes.
    /// </summary>
    private static void RequireReplaceable(string path, string neither)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UserFacingException($"A file could not be read or written: {exception.Message} {neither}", exception);
        }
    }

    /// <summary>A temporary file in the folder the file goes into, so that putting it in place is a rename within one folder.</summary>
    private static string TemporaryPath(string directory, string name) =>
        Path.Combine(directory, $".{name}.{Guid.NewGuid():N}.tmp");

    /// <summary>
    /// Deletes a temporary file that was not put in place. A failure to delete it is not reported: the failure
    /// that left it there is, and is the one to act on; the file holds only a copy of a report or summary.
    /// </summary>
    private static void DeleteIfLeft(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left behind; see the summary.
        }
    }
}
