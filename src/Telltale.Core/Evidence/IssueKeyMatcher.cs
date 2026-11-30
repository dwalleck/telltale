using System.Text.RegularExpressions;

namespace Telltale.Core.Evidence;

/// <summary>
/// Finds Jira issue keys in a text a pull request host gives: a source branch name, a title (owner decision
/// D119). A key is the key of a configured project, a hyphen and a number, in whatever case it was typed.
/// It needs a boundary on each side: before it the start of the text or a character that is neither a letter
/// nor a digit, and after its number the end of the text or such a character. So a hyphen or an underscore
/// after the number ends the key, and a longer number or a letter does not: <c>PAY-12</c> is not found in
/// <c>PAY-123</c>, nor in <c>PAY-12a</c>, nor in <c>REPAY-12</c>. The number is written as Jira writes it, without a
/// leading zero: <c>PAY-0012</c> is not a key, matches no issue, and does not count as a second key beside
/// another one (owner decision D130). A key found is given in the configured project's own spelling,
/// whatever characters the text spelled it with.
/// </summary>
/// <remarks>
/// Only configured projects count. Text of a key's shape that names no configured project
/// (<c>UTF-8</c>, <c>ISO-8601</c>) is not a key, and so cannot disagree with one. A project key may hold an
/// underscore, so text can end in one configured project's key and be another's as a whole: the key is then
/// the one that starts further left, which is the longer (<c>WEB_API-7</c> is of <c>WEB_API</c>, not of
/// <c>API</c>). Where the longer project is not configured, the underscore is a boundary like any other. The
/// text itself is never kept: only the keys found leave here.
/// </remarks>
public sealed class IssueKeyMatcher
{
    private readonly Regex _keys;
    private readonly string[] _projects;

    /// <param name="projectKeys">The configured project keys (<c>jira.projectKeys</c>), each in the form Jira gives them.</param>
    public IssueKeyMatcher(IEnumerable<string> projectKeys)
    {
        // The order of the alternatives decides nothing: a project's key is followed by the hyphen, so no two
        // projects match at one place, and of two places the search takes the one further left.
        //
        // Each project is a group of its own, so a match says which configured project it is of. The number
        // is a group too. Both are what a key found is built from: the text matched is never given back.
        _projects = [.. projectKeys.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)];
        var projects = _projects.Select(project => $"({Regex.Escape(project)})");
        _keys = new Regex(
            $@"(?<![\p{{L}}\p{{Nd}}])(?:{string.Join('|', projects)})-([1-9][0-9]*)(?![\p{{L}}\p{{Nd}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// The distinct keys found in <paramref name="text"/>, in the order they first appear, each spelled as
    /// Jira spells a key: the configured project's key as it is configured, a hyphen and the number. Ignoring
    /// case, a letter also matches characters that are not it (the Kelvin sign U+212A for <c>K</c>), and
    /// upper-casing leaves such a character as it is: taken from the text, the same key would be kept a
    /// second time in a spelling Jira never uses, and would then disagree with itself.
    /// </summary>
    public IReadOnlyList<string> FoundIn(string text) =>
        [.. _keys.Matches(text).Select(KeyOf).Distinct(StringComparer.Ordinal)];

    /// <summary>The key a match is of: the project whose group matched, in its configured spelling, and the number matched.</summary>
    private string KeyOf(Match found) =>
        $"{_projects[Enumerable.Range(0, _projects.Length).First(project => found.Groups[project + 1].Success)]}-{found.Groups[_projects.Length + 1].Value}";
}
