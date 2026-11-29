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
/// another one (owner decision D130).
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

    /// <param name="projectKeys">The configured project keys (<c>jira.projectKeys</c>), each in the form Jira gives them.</param>
    public IssueKeyMatcher(IEnumerable<string> projectKeys)
    {
        // The order of the alternatives decides nothing: a project's key is followed by the hyphen, so no two
        // projects match at one place, and of two places the search takes the one further left.
        var projects = projectKeys.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).Select(Regex.Escape);
        _keys = new Regex(
            $@"(?<![\p{{L}}\p{{Nd}}])(?:{string.Join('|', projects)})-[1-9][0-9]*(?![\p{{L}}\p{{Nd}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// The distinct keys found in <paramref name="text"/>, in the order they first appear, each spelled as
    /// Jira spells a key: in upper case.
    /// </summary>
    public IReadOnlyList<string> FoundIn(string text) =>
        [.. _keys.Matches(text).Select(found => found.Value.ToUpperInvariant()).Distinct(StringComparer.Ordinal)];
}
