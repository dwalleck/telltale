using System.Globalization;
using Telltale.Core.Configuration;
using Telltale.Core.Storage;

namespace Telltale.Core.Evidence;

/// <summary>
/// Tells which pull request of a configured repository a web address names: what turns a link Jira gives
/// (owner decision D121) into the store's identity of a pull request (host, repository and number). A link is
/// matched by where it points and never by what it is called, and nothing is guessed: an address that is not
/// of a configured host and repository, in the form that host writes a pull request's address, names none.
/// The address itself is never kept.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>GitHub: <c>https://{server}/{owner}/{name}/pull/{number}</c>. The server is the one the API is on;
/// where the API has a name of its own that begins with <c>api.</c> (<c>api.github.com</c>), the pages are on
/// the name without it. Owner and name are compared without regard to case, as GitHub compares them.</item>
/// <item>Azure DevOps: <c>{organization's address}{project}/_git/{repository}/pullrequest/{number}</c>, under
/// the same address the API is asked under.</item>
/// </list>
/// </remarks>
public sealed class PullRequestAddresses
{
    private readonly string? _gitHubServer;
    private readonly IReadOnlySet<string> _gitHubRepositories;
    private readonly string? _adoOrganization;
    private readonly IReadOnlySet<string> _adoRepositories;

    /// <param name="github">The <c>github</c> setting, or null when GitHub is not configured.</param>
    /// <param name="ado">The <c>ado</c> setting, or null when Azure DevOps is not configured.</param>
    public PullRequestAddresses(GitHubSettings? github, AdoSettings? ado)
    {
        const string ApiName = "api.";
        _gitHubServer = github?.ApiUrl.Host is { } host ? host.StartsWith(ApiName, StringComparison.OrdinalIgnoreCase) ? host[ApiName.Length..] : host : null;
        _gitHubRepositories = (github?.Repositories.Select(repository => repository.Key) ?? []).ToHashSet(StringComparer.Ordinal);
        _adoOrganization = ado?.OrganizationUrl.AbsoluteUri;
        _adoRepositories = (ado?.Repositories.Select(repository => repository.Key) ?? []).ToHashSet(StringComparer.Ordinal);
        Scope = string.Join(
            '\n',
            new[]
            {
                _gitHubServer is null ? null : $"{PullRequestHosts.GitHub} {_gitHubServer.ToLowerInvariant()} {string.Join(',', _gitHubRepositories.Order(StringComparer.Ordinal))}",
                _adoOrganization is null ? null : $"{PullRequestHosts.Ado} {_adoOrganization.ToLowerInvariant()} {string.Join(',', _adoRepositories.Order(StringComparer.Ordinal))}",
            }.OfType<string>());
    }

    /// <summary>
    /// Everything a match depends on, as one text: each configured host with the address its pull requests'
    /// pages are under and its repositories. Links matched under one scope say nothing under another.
    /// </summary>
    public string Scope { get; }

    /// <summary>
    /// The pull request of a configured repository that <paramref name="address"/> names, as the store
    /// identifies it; null when it names none: another server, a repository that is not configured, or no
    /// pull request's address at all.
    /// </summary>
    public (string Host, string Repository, long Number)? Resolve(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return null;
        }

        if (_gitHubServer is not null
            && string.Equals(uri.Host, _gitHubServer, StringComparison.OrdinalIgnoreCase)
            && Steps(uri.AbsolutePath) is [var owner, var name, "pull", var number]
            && Number(number) is { } gitHubNumber
            && $"{owner}/{name}".ToLowerInvariant() is var gitHubRepository
            && _gitHubRepositories.Contains(gitHubRepository))
        {
            return (PullRequestHosts.GitHub, gitHubRepository, gitHubNumber);
        }

        if (_adoOrganization is not null
            && uri.AbsoluteUri.StartsWith(_adoOrganization, StringComparison.OrdinalIgnoreCase)
            && Steps(uri.AbsoluteUri[_adoOrganization.Length..]) is [var project, "_git", var repository, "pullrequest", var id]
            && Number(id) is { } adoNumber
            && $"{Uri.UnescapeDataString(project)}/{Uri.UnescapeDataString(repository)}".ToLowerInvariant() is var adoRepository
            && _adoRepositories.Contains(adoRepository))
        {
            return (PullRequestHosts.Ado, adoRepository, adoNumber);
        }

        return null;
    }

    /// <summary>The steps of a path, without the empty one a slash at either end leaves.</summary>
    private static string[] Steps(string path) => path.Trim('/').Split('/');

    /// <summary>A pull request's number as a host writes it: digits, with no sign and no leading zero.</summary>
    private static long? Number(string written) =>
        written.Length > 0 && written[0] != '0' && long.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}
