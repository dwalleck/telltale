using System.Globalization;
using System.Text.Json;
using Telltale.Collectors.Http;
using Telltale.Core;
using Telltale.Core.Configuration;
using Telltale.Core.Evidence;
using Telltale.Core.Secrets;
using Telltale.Core.Storage;

namespace Telltale.Collectors.Jira;

/// <summary>
/// A read of Jira's development links that failed, with what it had read by then: the issues it came to,
/// each with its links or as one whose links could not be read, so that the next read asks about the others
/// first. It stopped part-way, or it came to its end and Jira had given the links of none of the issues it
/// was asked about. <see cref="Read"/> records the source as <see cref="LinkReadStates.Failed"/>, and the
/// message says what was kept.
/// </summary>
public sealed class DevelopmentLinksReadStoppedException : UserFacingException
{
    public DevelopmentLinksReadStoppedException(string message, DevelopmentLinkBatch read, Exception? innerException = null)
        : base(message, innerException!)
    {
        if (read.Source.State != LinkReadStates.Failed)
        {
            throw new ArgumentException("What a stopped read gives to be stored must record the source as failed.", nameof(read));
        }

        Read = read;
    }

    /// <summary>What to store: the issues read by then, their links, and the source recorded as failed.</summary>
    public DevelopmentLinkBatch Read { get; }
}

/// <summary>
/// Reads the pull requests Jira lists among each stored issue's development links (GLOSSARY: Issue; owner
/// decisions D119 and D121), read-only. Jira has no supported API for them: they come from the endpoint
/// behind the issue's Development panel (<c>rest/dev-status</c>), which Atlassian treats as internal and may
/// change without notice. The owner accepted that. So this is a step of its own, run only while the
/// first-commit evidence is on and after Jira's own data is stored, and everything that goes wrong here is a
/// source that was not read, never an issue without links.
/// <para>
/// Of an answer only two things are read: which connected tools list pull requests for the issue, and the
/// address of each pull request. What is kept is less still: the issue's ID with the store's identity of each
/// pull request of a configured repository (<see cref="PullRequestAddresses"/>), and for a pull request of
/// any other repository only that there is one. The title, the branch names, the status and the names of the
/// author and the reviewers that Jira sends with a pull request never leave this class, and the address is
/// not kept. A linked branch, repository or commit is not a link to a pull request and is not asked for.
/// </para>
/// </summary>
public sealed class JiraDevelopmentLinkCollector
{
    // How many issues one after another may fail to give their links before the read is stopped as failed:
    // the third such failure in a row stops it. A few issues in a row is the endpoint failing, not an issue.
    private const int MaxUnreadIssuesInARow = 3;

    // The kind of development data that is a pull request, in the summary and as the detail's dataType.
    private const string PullRequests = "pullrequest";

    private readonly HttpMessageHandler _handler;
    private readonly JiraConfig _config;
    private readonly CollectionSecrets _secrets;
    private readonly TimeProvider _clock;
    private readonly TextWriter _notices;
    private readonly PullRequestAddresses _addresses;

    /// <param name="secrets">The Jira account's email and API token.</param>
    /// <param name="clock">Times the waits before a failed request is sent again (see <see cref="HostClient"/>).</param>
    /// <param name="notices">Where each such wait, and each issue whose links could not be read, is announced: standard error.</param>
    /// <param name="addresses">Tells which pull request of a configured repository an address names.</param>
    public JiraDevelopmentLinkCollector(HttpMessageHandler handler, JiraConfig config, CollectionSecrets secrets, TimeProvider clock, TextWriter notices, PullRequestAddresses addresses)
    {
        _handler = handler;
        _config = config;
        _secrets = secrets;
        _clock = clock;
        _notices = notices;
        _addresses = addresses;
    }

    /// <summary>
    /// Asks Jira about every issue in <paramref name="stored"/> whose links the store does not hold as they
    /// are now: an issue never asked about, one whose links could not be read, one that changed since they
    /// were read, and every issue after a backfill (<see cref="RawIssueLinkRead.IsCurrentFor"/>). Under
    /// another scope than the stored links were matched against, that is every issue, and the batch replaces
    /// what the store holds.
    /// </summary>
    /// <remarks>
    /// One issue whose links Jira refuses (403, 404) or gives in a shape the tool does not know is stored
    /// without them (<see cref="LinkReadStates.Failed"/>), is asked about again at every read, and does not
    /// stop the others from being read. The third such issue in a row stops the read; one the store already
    /// holds as failed is not counted among them, since its failing again says nothing new. A client that
    /// gave up (<see cref="HostGaveUpException"/>) is never about one issue and stops the read at once. The
    /// issue a read stops at is stored as failed too, and the issues whose last read failed are asked about
    /// after all the others: an issue that stops every read cannot keep the issues after it unread.
    /// <para>
    /// A read that does not stop is still a failed read of the source when a few issues or more were asked
    /// about and Jira gave the links of none: an endpoint that refuses every issue is not a read that came
    /// to its end, however often it is asked (owner decision D121). One or two issues that cannot be read
    /// are those issues' failure, not the source's. A read that failed in either way throws a
    /// <see cref="DevelopmentLinksReadStoppedException"/>, which carries what was read to be stored.
    /// </para>
    /// </remarks>
    public async Task<DevelopmentLinkBatch> FetchAsync(RawData stored, CancellationToken cancellationToken)
    {
        var scope = _addresses.Scope;
        var replaces = stored.DevelopmentLinkSource is { } source && source.Scope != scope;
        var known = replaces ? [] : stored.IssueLinkReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);
        bool FailedBefore(RawIssue issue) => known.GetValueOrDefault(issue.IssueId)?.State == LinkReadStates.Failed;
        var notCurrent = stored.Issues.Where(issue => !(known.TryGetValue(issue.IssueId, out var read) && read.IsCurrentFor(issue))).ToList();

        // Those whose last read failed come after all the others: one of them may stop this read as it stopped the last.
        List<RawIssue> toRead = [.. notCurrent.Where(issue => !FailedBefore(issue)), .. notCurrent.Where(FailedBefore)];

        var reads = new List<RawIssueLinkRead>();
        var links = new List<RawPullRequestLink>();
        var storedWithoutLinks = new List<string>();
        var (readWhole, unreadInARow) = (0, 0);
        DevelopmentLinkBatch Batch(string state) => new(reads, links, new RawDevelopmentLinkSource(state, scope)) { ReplacesScope = replaces };

        using var jira = HostClient.ForJira(_handler, _config.SiteUrl, _secrets.JiraEmail, _secrets.JiraApiToken, _clock, _notices);
        try
        {
            foreach (var issue in toRead)
            {
                try
                {
                    var (itsLinks, outsideScope) = await LinksOfAsync(jira, issue.IssueId, cancellationToken);
                    links.AddRange(itsLinks);
                    reads.Add(new RawIssueLinkRead(issue.IssueId, LinkReadStates.Read, issue.Updated, outsideScope));
                    (readWhole, unreadInARow) = (readWhole + 1, 0);
                }
                catch (HostGaveUpException)
                {
                    // The client gave up: that is never one issue's failure, and the read stops here. The
                    // issue is stored as one whose links could not be read all the same, so that the next
                    // read comes to it last.
                    reads.Add(new RawIssueLinkRead(issue.IssueId, LinkReadStates.Failed, issue.Updated, PullRequestOutsideScope: false));
                    throw;
                }
                catch (UserFacingException exception)
                {
                    reads.Add(new RawIssueLinkRead(issue.IssueId, LinkReadStates.Failed, issue.Updated, PullRequestOutsideScope: false));
                    if (!FailedBefore(issue) && ++unreadInARow >= MaxUnreadIssuesInARow)
                    {
                        throw new UserFacingException($"{exception.Message} It was the third issue in a row whose development links could not be read, so the read was stopped.", exception);
                    }

                    storedWithoutLinks.Add(
                        $"Jira: the development links of an issue could not be read ({exception.Message}). "
                        + "It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.");
                }
            }
        }
        catch (UserFacingException failure)
        {
            // The issues stored without their links are stored by a read that stops, too.
            await SayAsync(storedWithoutLinks);
            throw new DevelopmentLinksReadStoppedException(
                $"{failure.Message} "
                + $"The development links of {readWhole.ToString(CultureInfo.InvariantCulture)} of {toRead.Count.ToString(CultureInfo.InvariantCulture)} issues were read before that and are stored, and the next sync reads the rest. "
                + UntilAReadFinishes,
                Batch(LinkReadStates.Failed),
                failure);
        }

        await SayAsync(storedWithoutLinks);

        // The read came to its end, and Jira gave the links of none of the issues it was asked about. That
        // is the endpoint failing, not those issues: without this, once every issue is stored as failed none
        // counts toward the three in a row, and an endpoint that refuses everything would read as read.
        if (toRead.Count >= MaxUnreadIssuesInARow && readWhole == 0)
        {
            throw new DevelopmentLinksReadStoppedException(
                $"Jira gave the development links of none of the {toRead.Count.ToString(CultureInfo.InvariantCulture)} issues it was asked about, so the read of them failed. "
                + "Each is stored without its links and is asked about again at the next sync. "
                + UntilAReadFinishes,
                Batch(LinkReadStates.Failed));
        }

        return Batch(LinkReadStates.Read);
    }

    // What every failed read's message ends with: what a report says until a read comes to its end.
    private const string UntilAReadFinishes = "Until a read of Jira's development links finishes, a report says that the first commit evidence rests on sources that were not all read.";

    private async Task SayAsync(IEnumerable<string> notices)
    {
        foreach (var notice in notices)
        {
            await _notices.WriteLineAsync(notice);
        }
    }

    /// <summary>
    /// The pull requests of configured repositories that Jira lists for one issue, and whether it lists one
    /// of any other repository. The summary says which connected tools have pull requests for the issue; the
    /// records are asked for under each of those, by the name the summary itself gives the tool: asked under
    /// any other name, Jira answers with an empty list and no error, which would read as an issue without
    /// links. So an answer that gives no pull request where the summary counted some is not understood, and
    /// is never taken for none.
    /// </summary>
    private async Task<(IReadOnlyList<RawPullRequestLink> Links, bool OutsideScope)> LinksOfAsync(HostClient jira, string issueId, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> tools;
        using (var summary = await jira.GetAsync($"rest/dev-status/latest/issue/summary?issueId={issueId}", cancellationToken))
        {
            tools = Read("development summary", () => ToolsWithPullRequests(summary.RootElement));
        }

        var links = new HashSet<RawPullRequestLink>();
        var outsideScope = false;
        foreach (var tool in tools)
        {
            using var detail = await jira.GetAsync(
                $"rest/dev-status/latest/issue/detail?issueId={issueId}&applicationType={Uri.EscapeDataString(tool)}&dataType={PullRequests}", cancellationToken);
            // An address that points into a configured repository and is no pull request's is not understood
            // either (PullRequestAddresses.Resolve): it is neither a link nor a pull request somewhere else.
            foreach (var named in Read("development detail", () => PullRequestAddressesIn(detail.RootElement).Select(_addresses.Resolve).ToList()))
            {
                if (named is var (host, repository, number))
                {
                    links.Add(new RawPullRequestLink(issueId, host, repository, number));
                }
                else
                {
                    outsideScope = true;
                }
            }
        }

        return ([.. links], outsideScope);
    }

    /// <summary>
    /// The connected tools the summary says have pull requests for the issue, each by the name the summary
    /// gives it (a key of <c>byInstanceType</c>), which is what the detail is asked under.
    /// </summary>
    private static IReadOnlyList<string> ToolsWithPullRequests(JsonElement summary)
    {
        RequireNoErrors(summary, "errors");
        RequireNoErrors(summary, "configErrors");
        var pullRequests = summary.GetProperty("summary").GetProperty(PullRequests);
        var tools = pullRequests.GetProperty("byInstanceType").EnumerateObject()
            .Where(tool => tool.Value.GetProperty("count").GetInt32() > 0)
            .Select(tool => tool.Name)
            .ToList();

        // The name goes into a request's address and, with it, into a message: nothing but an identifier may travel in it.
        if (tools.Any(tool => tool.Length == 0 || !tool.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')))
        {
            throw new FormatException("A connected tool's name is not an identifier.");
        }

        // Pull requests counted and no tool named for them: there is nothing to ask under, and that is not none.
        return tools.Count > 0 || pullRequests.GetProperty("overall").GetProperty("count").GetInt32() == 0
            ? tools
            : throw new FormatException("The summary counts pull requests and names no tool that has them.");
    }

    /// <summary>The address of each pull request in a detail answer. Nothing else of a record is read.</summary>
    private static IReadOnlyList<string> PullRequestAddressesIn(JsonElement detail)
    {
        RequireNoErrors(detail, "errors");
        var addresses = detail.GetProperty("detail").EnumerateArray()
            .SelectMany(tool => tool.GetProperty("pullRequests").EnumerateArray())
            .Select(pullRequest => JiraJson.Text(pullRequest, "url"))
            .ToList();
        return addresses.Count > 0 ? addresses : throw new FormatException("The detail gives no pull request where the summary counted some.");
    }

    /// <summary>
    /// An answer that carries errors of its own beside its data is not a whole list: Jira could not reach a
    /// connected tool, say. What it then lists is not taken for all there is.
    /// </summary>
    private static void RequireNoErrors(JsonElement answer, string name)
    {
        if (JiraJson.Optional(answer, name) is { } errors && errors.GetArrayLength() > 0)
        {
            throw new FormatException($"The answer carries {name}.");
        }
    }

    /// <summary>Reads one of Jira's answers; one in a shape the tool does not know fails that issue's read. The message names only the kind of failure, never a value from the answer.</summary>
    private static T Read<T>(string what, Func<T> parse)
    {
        try
        {
            return parse();
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new UserFacingException($"Jira's {what} answered in a shape this tool does not understand ({exception.GetType().Name}).", exception);
        }
    }
}
