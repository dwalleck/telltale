using System.Globalization;
using Telltale.Core.Configuration;
using Telltale.Core.Storage;

namespace Telltale.Core.Evidence;

/// <summary>
/// Tells which pull request of a configured repository a web address names: what turns a link Jira gives
/// (owner decision D121) into the store's identity of a pull request (host, repository and number). A link is
/// matched by where it points and never by what it is called, and nothing is guessed. An address has one of
/// three answers: it names a pull request of a configured repository; it points outside what the tool reads
/// (another server, or a pull request of a repository that is not configured); or it is on a configured
/// server and is no pull request's address in a form the tool reads, which is not understood and is taken
/// for neither, since it may be a configured repository's pull request in a form the tool does not know. The
/// address itself is never kept.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>GitHub: <c>https://{server}/{owner}/{name}/pull/{number}</c>. The server is the one the API is on;
/// where the API has a name of its own at the root of a server, a name that begins with <c>api.</c>
/// (<c>api.github.com</c>), the pages are on the name without it, and github.com's also on
/// <c>www.github.com</c>. An Enterprise Server's API is under <c>/api/v3/</c> on the server's own name,
/// whatever that name begins with. Owner and name are compared without regard to case, as GitHub compares
/// them. The API's own name is a configured server too, with no page on it.</item>
/// <item>Azure DevOps: <c>{organization's address}{project}/_git/{repository}/pullrequest/{number}</c>, under
/// the same address the API is asked under, and for an organization on <c>dev.azure.com</c> also under its
/// older address, <c>https://{organization}.visualstudio.com/</c>, which Microsoft keeps for an
/// organization that has not moved. Azure DevOps reads every step of the path without regard to case. Under
/// another organization or collection of the same server the same form is a pull request outside the
/// configured repositories.</item>
/// </list>
/// On either host the scheme (<c>http</c> or <c>https</c>), a user name before the server, as Azure DevOps
/// writes one, and the scheme's own port written out leave the address what it is.
/// </remarks>
public sealed class PullRequestAddresses
{
    private readonly IReadOnlyList<Uri> _gitHubPages;
    private readonly Uri? _gitHubApi;
    private readonly IReadOnlySet<string> _gitHubRepositories;
    private readonly IReadOnlyList<Uri> _adoOrganizations;
    private readonly IReadOnlySet<string> _adoRepositories;

    /// <param name="github">The <c>github</c> setting, or null when GitHub is not configured.</param>
    /// <param name="ado">The <c>ado</c> setting, or null when Azure DevOps is not configured.</param>
    public PullRequestAddresses(GitHubSettings? github, AdoSettings? ado)
    {
        const string ApiName = "api.";
        var pages = github?.ApiUrl is not { } api ? null
            : api.AbsolutePath == "/" && api.Host.StartsWith(ApiName, StringComparison.OrdinalIgnoreCase) ? new UriBuilder(api) { Host = api.Host[ApiName.Length..] }.Uri
            : new UriBuilder(api) { Path = "/" }.Uri;
        _gitHubPages = pages is null ? []
            : [pages, .. string.Equals(pages.Host, "github.com", StringComparison.OrdinalIgnoreCase) ? [new UriBuilder(pages) { Host = "www.github.com" }.Uri] : Array.Empty<Uri>()];
        _gitHubApi = github?.ApiUrl;
        _gitHubRepositories = (github?.Repositories.Select(repository => repository.Key) ?? []).ToHashSet(StringComparer.Ordinal);
        _adoOrganizations = ado?.OrganizationUrl is not { } organization ? []
            : [organization, .. OlderAddressOf(organization) is { } older ? [older] : Array.Empty<Uri>()];
        _adoRepositories = (ado?.Repositories.Select(repository => repository.Key) ?? []).ToHashSet(StringComparer.Ordinal);
        Scope = string.Join(
            '\n',
            new[]
            {
                pages is null ? null : $"{PullRequestHosts.GitHub} {pages.Host.ToLowerInvariant()} {string.Join(',', _gitHubRepositories.Order(StringComparer.Ordinal))}",
                ado is null ? null : $"{PullRequestHosts.Ado} {ado.OrganizationUrl.AbsoluteUri.ToLowerInvariant()} {string.Join(',', _adoRepositories.Order(StringComparer.Ordinal))}",
            }.OfType<string>());
    }

    /// <summary>
    /// Everything a match depends on, as one text: each configured host with the address its pull requests'
    /// pages are under and its repositories. Links matched under one scope say nothing under another.
    /// </summary>
    public string Scope { get; }

    /// <summary>
    /// The pull request of a configured repository that <paramref name="address"/> names, as the store
    /// identifies it; null when the address points outside the configured repositories: to another server,
    /// or to a pull request of a repository that is not configured.
    /// </summary>
    /// <exception cref="FormatException">
    /// The address is not a web address, or it is on a configured server and is not a pull request's address
    /// in a form the tool reads. It says neither which pull request is meant nor that the pull request is
    /// somewhere else.
    /// </exception>
    public (string Host, string Repository, long Number)? Resolve(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new FormatException("A pull request's address is not a web address.");
        }

        if (_gitHubPages.Any(server => OnServer(uri, server)))
        {
            // The pages are at the root of the server: the first two steps are the repository.
            return Steps(uri.AbsolutePath) is [var owner, var name, "pull", var written] && Number(written) is { } number
                ? $"{owner}/{name}".ToLowerInvariant() is var repository && _gitHubRepositories.Contains(repository) ? (PullRequestHosts.GitHub, repository, number) : null
                : throw NotAPullRequest();
        }

        // The API's own name, where it has one: a configured server on which no pull request has a page.
        if (_gitHubApi is { } api && OnServer(uri, api))
        {
            throw NotAPullRequest();
        }

        if (_adoOrganizations.Where(organization => OnServer(uri, organization)).ToList() is { Count: > 0 } onThisServer)
        {
            var path = Steps(uri.AbsolutePath);
            foreach (var organization in onThisServer)
            {
                if (Steps(organization.AbsolutePath) is var under && path.Take(under.Length).SequenceEqual(under, StringComparer.OrdinalIgnoreCase))
                {
                    return path[under.Length..] is [var project, var git, var repository, var pullRequest, var written]
                        && IsStep(git, "_git") && IsStep(pullRequest, "pullrequest") && Number(written) is { } number
                        ? AdoPullRequest(project, repository, number)
                        : throw NotAPullRequest();
                }
            }

            // The same server, and not under the configured organization: a pull request there is another
            // organization's or collection's, which is outside what is read.
            return path is [_, .., _, var otherGit, _, var otherPullRequest, var otherNumber] && IsStep(otherGit, "_git") && IsStep(otherPullRequest, "pullrequest") && Number(otherNumber) is not null
                ? null
                : throw NotAPullRequest();
        }

        return null;
    }

    private (string Host, string Repository, long Number)? AdoPullRequest(string project, string repository, long number) =>
        $"{Uri.UnescapeDataString(project)}/{Uri.UnescapeDataString(repository)}".ToLowerInvariant() is var key && _adoRepositories.Contains(key)
            ? (PullRequestHosts.Ado, key, number)
            : null;

    /// <summary>
    /// The older address of an organization on <c>dev.azure.com</c>: <c>https://{organization}.visualstudio.com/</c>.
    /// Null for an organization on a server of its own, which has no other address.
    /// </summary>
    private static Uri? OlderAddressOf(Uri organization) =>
        string.Equals(organization.Host, "dev.azure.com", StringComparison.OrdinalIgnoreCase) && Steps(organization.AbsolutePath) is [var name] && name.Length > 0
            ? new Uri($"https://{Uri.UnescapeDataString(name).ToLowerInvariant()}.visualstudio.com/")
            : null;

    /// <summary>
    /// Whether an address is on the server of <paramref name="configured"/>: the same name, without regard to
    /// case, and the same port, where a port is the scheme's own on both sides whatever the scheme. A user
    /// name before the server is not part of it.
    /// </summary>
    private static bool OnServer(Uri address, Uri configured) =>
        string.Equals(address.Host, configured.Host, StringComparison.OrdinalIgnoreCase)
        && (address.Port == configured.Port || (address.IsDefaultPort && configured.IsDefaultPort));

    /// <summary>Whether a step of an Azure DevOps path is the one named: Azure DevOps reads its paths without regard to case.</summary>
    private static bool IsStep(string step, string name) => string.Equals(step, name, StringComparison.OrdinalIgnoreCase);

    private static FormatException NotAPullRequest() => new("An address on a configured server is not a pull request's address in a form the tool reads.");

    /// <summary>The steps of a path, without the empty one a slash at either end leaves; none for the root.</summary>
    private static string[] Steps(string path) => path.Trim('/') is { Length: > 0 } trimmed ? trimmed.Split('/') : [];

    /// <summary>A pull request's number as a host writes it: digits, with no sign and no leading zero.</summary>
    private static long? Number(string written) =>
        written.Length > 0 && written[0] != '0' && long.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}
