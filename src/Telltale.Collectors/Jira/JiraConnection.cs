using Telltale.Collectors.Http;
using Telltale.Core.Configuration;
using Telltale.Core.Secrets;

namespace Telltale.Collectors.Jira;

/// <summary>
/// The one client a command reads the Jira site through: <see cref="JiraCollector"/> for Jira's own data and
/// <see cref="JiraDevelopmentLinkCollector"/> for the development links after it. Both reads are of one host
/// in one command, so what the client knows of Jira holds for both: once Jira has answered a request of the
/// command, a dropped connection is a moment's fault and is waited out (owner decision D111), and the time a
/// command spends on Jira's failures is one budget, as for every other host (<see cref="HostClient"/>).
/// </summary>
public sealed class JiraConnection : IDisposable
{
    /// <param name="secrets">The Jira account's email and API token.</param>
    /// <param name="clock">Times the waits before a failed request is sent again, and how long a failed request took.</param>
    /// <param name="notices">Where each such wait is announced: standard error.</param>
    public JiraConnection(HttpMessageHandler handler, JiraConfig config, CollectionSecrets secrets, TimeProvider clock, TextWriter notices)
    {
        Client = HostClient.ForJira(handler, config.SiteUrl, secrets.JiraEmail, secrets.JiraApiToken, clock, notices);
    }

    internal HostClient Client { get; }

    public void Dispose() => Client.Dispose();
}
