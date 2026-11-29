using Telltale.Core.Configuration;
using Telltale.Core.Evidence;

namespace Telltale.Core.Tests;

/// <summary>
/// Which pull request of a configured repository a web address names (first-commit start, ticket 03; owner
/// decision D121): what turns a link Jira lists for an issue into the store's identity of a pull request.
/// An address names a pull request of a configured repository, points outside the configured repositories,
/// or is not understood. Every address here is invented.
/// </summary>
public class PullRequestAddressesTests
{
    private static GitHubSettings GitHub(string? apiUrl, params string[] repositories) =>
        GitHubSettings.Checked(new GitHubConfig { Repositories = repositories, ApiUrl = apiUrl is null ? null : new Uri(apiUrl) });

    private static AdoSettings Ado(string? apiUrl, string organization, params string[] repositories) =>
        AdoSettings.Checked(new AdoConfig { Organization = organization, Repositories = repositories, ApiUrl = apiUrl is null ? null : new Uri(apiUrl) });

    private static readonly PullRequestAddresses OnAServer = new(GitHub("https://github.example.invalid/api/v3/", "Fake-Org/fake-sample"), null);

    [Test]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/pull/7401")]
    [Arguments("https://GitHub.Example.Invalid/Fake-Org/Fake-Sample/pull/7401")]
    [Arguments("http://github.example.invalid/fake-org/fake-sample/pull/7401/")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/pull/7401?diff=split#discussion")]
    public async Task A_pull_requests_address_on_the_configured_server_names_the_pull_request_of_the_configured_repository(string address)
    {
        // The repository is named as the store names it, in lower case, whatever case the address or the configuration has.
        await Assert.That(OnAServer.Resolve(address)).IsEqualTo(("github", "fake-org/fake-sample", 7401L));
    }

    [Test]
    [Arguments("https://github.example.invalid/fake-org/fake-other/pull/7401")]
    [Arguments("https://github.example.invalid/other-org/fake-sample/pull/7401")]
    [Arguments("https://elsewhere.example.invalid/fake-org/fake-sample/pull/7401")]
    [Arguments("https://github.com/fake-org/fake-sample/pull/7401")]
    [Arguments("https://github.example.invalid.example/fake-org/fake-sample/pull/7401")]
    [Arguments("https://tool.example.invalid/projects/fake/repos/fake-sample/pull-requests/7401")]
    [Arguments("https://github.example.invalid/")]
    public async Task An_address_of_another_server_or_of_a_repository_that_is_not_configured_points_outside_what_is_read(string address)
    {
        await Assert.That(OnAServer.Resolve(address)).IsNull();
    }

    [Test]
    [Arguments("https://github.example.invalid/fake-org/fake-sample")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/pulls/7401")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/issues/7401")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/pull/7401/files")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/pull/07401")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/pull/74x1")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/pull/-7401")]
    [Arguments("https://github.example.invalid/fake-org/fake-sample/tree/pull/7401")]
    [Arguments("fake-org/fake-sample/pull/7401")]
    [Arguments("ftp://github.example.invalid/fake-org/fake-sample/pull/7401")]
    [Arguments("")]
    public async Task An_address_in_a_configured_repository_that_is_no_pull_requests_or_text_that_is_no_web_address_is_not_understood(string address)
    {
        // Neither a pull request nor a pull request somewhere else: it is never taken for one of the two.
        await Assert.That(() => OnAServer.Resolve(address)).Throws<FormatException>();
    }

    [Test]
    [Arguments(null, "https://github.com/fake-org/fake-sample/pull/7401", true)]
    [Arguments(null, "https://api.github.com/fake-org/fake-sample/pull/7401", false)]
    [Arguments("https://api.fake-tenant.ghe.example.invalid/", "https://fake-tenant.ghe.example.invalid/fake-org/fake-sample/pull/7401", true)]
    [Arguments("https://api.fake-tenant.ghe.example.invalid/", "https://ghe.example.invalid/fake-org/fake-sample/pull/7401", false)]
    public async Task Where_the_API_has_a_name_of_its_own_the_pages_are_on_the_name_without_it(string? apiUrl, string address, bool named)
    {
        // github.com's API is api.github.com. A pull request's page is on github.com, and nothing on the API's own name is one.
        var addresses = new PullRequestAddresses(GitHub(apiUrl, "fake-org/fake-sample"), null);

        await Assert.That(addresses.Resolve(address)).IsEqualTo(named ? ("github", "fake-org/fake-sample", 7401L) : null);
    }

    [Test]
    [Arguments("https://dev.azure.com/fake-organization/Fake%20Project/_git/Fake-Repository/pullrequest/512", true)]
    [Arguments("https://DEV.azure.com/Fake-Organization/fake%20project/_git/fake-repository/pullrequest/512?_a=files", true)]
    [Arguments("https://dev.azure.com/other-organization/Fake%20Project/_git/Fake-Repository/pullrequest/512", false)]
    [Arguments("https://dev.azure.com/fake-organization/Other%20Project/_git/Fake-Repository/pullrequest/512", false)]
    [Arguments("https://dev.azure.com/fake-organization/Fake%20Project/_git/other-repository/pullrequest/512", false)]
    [Arguments("https://dev.azure.com/fake-organization/Fake%20Project/_workitems/edit/512", false)]
    public async Task An_Azure_DevOps_pull_requests_address_under_the_configured_organization_names_the_pull_request_of_the_configured_repository(string address, bool named)
    {
        var addresses = new PullRequestAddresses(null, Ado(null, "fake-organization", "Fake Project/Fake-Repository"));

        await Assert.That(addresses.Resolve(address)).IsEqualTo(named ? ("ado", "fake project/fake-repository", 512L) : null);
    }

    [Test]
    public async Task An_address_in_a_configured_Azure_DevOps_repository_that_is_no_pull_requests_is_not_understood_and_both_hosts_are_told_apart()
    {
        // Both hosts configured, and Azure DevOps on a server of its own under a collection.
        var addresses = new PullRequestAddresses(
            GitHub("https://github.example.invalid/api/v3/", "fake-org/fake-sample"),
            Ado("https://ado.example.invalid/tfs/", "fake-collection", "fake-project/fake-repository"));

        await Assert.That(addresses.Resolve("https://ado.example.invalid/tfs/fake-collection/fake-project/_git/fake-repository/pullrequest/512")).IsEqualTo(("ado", "fake-project/fake-repository", 512L));
        await Assert.That(addresses.Resolve("https://github.example.invalid/fake-org/fake-sample/pull/512")).IsEqualTo(("github", "fake-org/fake-sample", 512L));
        await Assert.That(addresses.Resolve("https://ado.example.invalid/fake-collection/fake-project/_git/fake-repository/pullrequest/512")).IsNull();
        await Assert.That(() => addresses.Resolve("https://ado.example.invalid/tfs/fake-collection/fake-project/_git/fake-repository/commit/512")).Throws<FormatException>();
        await Assert.That(() => addresses.Resolve("https://ado.example.invalid/tfs/fake-collection/fake-project/_git/fake-repository/pullrequest/0512")).Throws<FormatException>();
    }

    [Test]
    public async Task The_scope_is_another_when_a_repository_a_host_or_a_server_is_another()
    {
        var one = new PullRequestAddresses(GitHub("https://github.example.invalid/api/v3/", "fake-org/fake-sample"), null);

        // What the store keeps: each host with the address its pull requests' pages are under and its repositories.
        await Assert.That(one.Scope).IsEqualTo("github github.example.invalid fake-org/fake-sample");
        await Assert.That(new PullRequestAddresses(GitHub(null, "fake-org/fake-sample", "fake-org/a-second"), Ado(null, "Fake-Organization", "fake-project/fake-repository")).Scope)
            .IsEqualTo("github github.com fake-org/a-second,fake-org/fake-sample\nado https://dev.azure.com/fake-organization/ fake-project/fake-repository");

        await Assert.That(new PullRequestAddresses(GitHub("https://github.example.invalid/api/v3/", "Fake-Org/Fake-Sample"), null).Scope).IsEqualTo(one.Scope);
        await Assert.That(new PullRequestAddresses(GitHub("https://github.example.invalid/api/v3/", "fake-org/fake-sample", "fake-org/fake-second"), null).Scope).IsNotEqualTo(one.Scope);
        await Assert.That(new PullRequestAddresses(GitHub("https://github-two.example.invalid/api/v3/", "fake-org/fake-sample"), null).Scope).IsNotEqualTo(one.Scope);
        await Assert.That(new PullRequestAddresses(GitHub("https://github.example.invalid/api/v3/", "fake-org/fake-sample"), Ado(null, "fake-organization", "fake-project/fake-repository")).Scope).IsNotEqualTo(one.Scope);
        await Assert.That(new PullRequestAddresses(null, Ado(null, "fake-organization", "fake-project/fake-repository")).Scope)
            .IsNotEqualTo(new PullRequestAddresses(null, Ado(null, "fake-organization-two", "fake-project/fake-repository")).Scope);
    }
}
