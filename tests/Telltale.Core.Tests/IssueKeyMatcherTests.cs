using Telltale.Core.Evidence;

namespace Telltale.Core.Tests;

/// <summary>
/// Which issue keys a branch name holds (owner decision D119): the key of a configured project, a hyphen and
/// a number, in whatever case, with a boundary on each side. Every text here is invented.
/// </summary>
public class IssueKeyMatcherTests
{
    private static IReadOnlyList<string> Found(string text, params string[] projects) => new IssueKeyMatcher(projects.Length == 0 ? ["PAY"] : projects).FoundIn(text);

    [Test]
    [Arguments("PAY-12")]
    [Arguments("feature/PAY-12-add-refunds")]
    [Arguments("feature/PAY-12_add_refunds")]
    [Arguments("feature_PAY-12")]
    [Arguments("PAY-12.fix")]
    [Arguments("users/someone/PAY-12")]
    [Arguments("(PAY-12) add refunds")]
    public async Task A_key_is_found_with_a_boundary_on_each_side_and_a_hyphen_or_an_underscore_after_the_number_ends_it(string text)
    {
        await Assert.That(Found(text)).IsEquivalentTo(new[] { "PAY-12" });
    }

    [Test]
    [Arguments("pay-12-add-refunds")]
    [Arguments("Pay-12")]
    public async Task A_key_typed_in_another_case_is_the_same_key_and_is_given_as_Jira_spells_it(string text)
    {
        await Assert.That(Found(text)).IsEquivalentTo(new[] { "PAY-12" });
    }

    [Test]
    [Arguments("PAY-123", "PAY-123")]
    [Arguments("feature/PAY-123-refunds", "PAY-123")]
    [Arguments("PAY-12a", "")]
    [Arguments("PAY-12é", "")]
    public async Task A_longer_number_or_a_letter_after_the_number_does_not_end_the_key_so_PAY_12_is_never_found(string text, string found)
    {
        // A longer number is its own key and never the key of its first digits.
        await Assert.That(string.Join(' ', Found(text))).IsEqualTo(found);
    }

    [Test]
    [Arguments("REPAY-12")]
    [Arguments("2PAY-12")]
    [Arguments("PAY12")]
    [Arguments("PAY-")]
    [Arguments("PAY-x12")]
    [Arguments("PAY 12")]
    public async Task Text_that_only_ends_in_or_resembles_a_key_is_no_key(string text)
    {
        await Assert.That(Found(text)).IsEmpty();
    }

    [Test]
    [Arguments("utf-8-fix")]
    [Arguments("ISO-8601-dates")]
    [Arguments("OTHER-12")]
    public async Task Text_of_a_keys_shape_that_names_no_configured_project_is_no_key(string text)
    {
        await Assert.That(Found(text)).IsEmpty();
    }

    [Test]
    public async Task Every_distinct_key_is_found_once_in_the_order_it_first_appears()
    {
        await Assert.That(string.Join(' ', Found("WEB-7/pay-12-and-PAY-12-and-PAY-3", "PAY", "WEB"))).IsEqualTo("WEB-7 PAY-12 PAY-3");
    }

    [Test]
    public async Task Where_two_configured_projects_could_be_read_the_longer_one_is_the_key()
    {
        // A project key may hold an underscore. With both configured the text names the longer project.
        await Assert.That(Found("fix/WEB_API-7", "API", "WEB_API")).IsEquivalentTo(new[] { "WEB_API-7" });
        await Assert.That(Found("fix/WEB_API-7", "WEB_API", "API")).IsEquivalentTo(new[] { "WEB_API-7" });
    }

    [Test]
    public async Task An_underscore_before_a_key_is_a_boundary_when_the_longer_project_is_not_configured()
    {
        await Assert.That(Found("fix/WEB_API-7", "API")).IsEquivalentTo(new[] { "API-7" });
    }

    [Test]
    [Arguments("feature/pay-0012-refunds", "")]
    [Arguments("PAY-012", "")]
    [Arguments("PAY-0", "")]
    [Arguments("PAY-12/pay-012-retry", "PAY-12")]
    [Arguments("pay-012/PAY-12", "PAY-12")]
    [Arguments("PAY-102-and-PAY-120", "PAY-102 PAY-120")]
    public async Task A_number_written_with_a_leading_zero_is_no_key_and_does_not_count_beside_a_key(string text, string found)
    {
        // Owner decision D130: Jira never writes a key that way, so nothing is guessed. A zero inside or at the end of the number is an ordinary digit.
        await Assert.That(string.Join(' ', Found(text))).IsEqualTo(found);
    }

    [Test]
    [Arguments("feature/PA\u212A-12-work", "PAK-12")]
    [Arguments("PAK-12/pa\u212A-12-retry", "PAK-12")]
    [Arguments("pa\u212A-12", "PAK-12")]
    public async Task A_key_is_given_in_the_configured_projects_own_spelling_whatever_character_the_text_spells_it_with(string text, string found)
    {
        // The Kelvin sign (U+212A) is a K to a comparison that ignores case, and upper-casing leaves it as it
        // is. A key spelled with it is the same key, and is never kept as a second one in a spelling Jira never uses.
        await Assert.That(string.Join(' ', Found(text, "PAK"))).IsEqualTo(found);
    }
}
