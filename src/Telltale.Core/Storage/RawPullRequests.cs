namespace Telltale.Core.Storage;

/// <summary>The values of a pull request row's host. A pull request is identified by host, repository and number.</summary>
public static class PullRequestHosts
{
    public const string GitHub = "github";

    /// <summary>Azure DevOps.</summary>
    public const string Ado = "ado";
}

/// <summary>
/// The fields kept from a pull request (ADR-0002): when it was opened, merged and closed, and its author only
/// as a salted hash (ADR-0003). No title, branch name, description or login: a title and a branch are free
/// text and can carry an issue key or a name.
/// </summary>
public sealed record RawPullRequest
{
    /// <summary>One of <see cref="PullRequestHosts"/>.</summary>
    public required string Host { get; init; }

    /// <summary>The repository as the host's collector names it; for GitHub <c>owner/name</c> in lower case.</summary>
    public required string Repository { get; init; }

    /// <summary>The host's number of the pull request within the repository.</summary>
    public required long Number { get; init; }

    /// <summary>When the pull request was first opened, also for one opened as a draft or reopened since.</summary>
    public required DateTimeOffset Opened { get; init; }

    /// <summary>When it was merged. Null while it is not, and for one closed without a merge.</summary>
    public required DateTimeOffset? Merged { get; init; }

    /// <summary>When it was closed, merged or not. Null while it is open.</summary>
    public required DateTimeOffset? Closed { get; init; }

    /// <summary>
    /// When the host says the pull request last changed; null when it does not say. It is kept to ask less of
    /// the host: a pull request whose list entry is as stored has no event the store does not hold.
    /// </summary>
    public required DateTimeOffset? Updated { get; init; }

    /// <summary>The author as a salted hash. Null when the host names no author (a deleted account).</summary>
    public required string? AuthorHash { get; init; }

    /// <summary>
    /// One of <see cref="PullRequestHistoryStates"/>: whether the events this row was written with are in the
    /// store. A collector sets it only for a row it writes without having read the pull request's events.
    /// </summary>
    public string History { get; init; } = PullRequestHistoryStates.Read;

    /// <summary>
    /// One of <see cref="PullRequestCommitStates"/>: what the store holds of the pull request's commit
    /// history (<see cref="RawPullRequestCommit"/>). A collector sets it only for a pull request whose commits
    /// it asked for or holds; every other row says they were not read.
    /// </summary>
    public string Commits { get; init; } = PullRequestCommitStates.NotRead;
}

/// <summary>The values of <see cref="RawPullRequest.Commits"/>. Only under <see cref="Read"/> is the earliest stored author time the earliest of the pull request.</summary>
public static class PullRequestCommitStates
{
    /// <summary>The store holds every commit the host listed for the pull request when its row was written, however few.</summary>
    public const string Read = "read";

    /// <summary>
    /// The host's list cannot be shown to be whole, so a commit may be missing and the earliest one is not
    /// known (owner decision D126): on GitHub a list of exactly 250 commits, the most it gives. The commits
    /// that were listed are stored.
    /// </summary>
    public const string Truncated = "truncated";

    /// <summary>
    /// The commits were asked for and the host did not give them: it refused or failed the request, its
    /// answer was not understood, or its list did not come to an end. None is stored, and they are asked for
    /// again at the next sync.
    /// </summary>
    public const string Failed = "failed";

    /// <summary>
    /// The commits were not asked for: the first-commit evidence was off when the row was written, or
    /// nothing named an issue for the pull request (owner decision D122), or the read stopped before it
    /// came to them. None is stored.
    /// </summary>
    public const string NotRead = "not read";
}

/// <summary>
/// An issue key found for a pull request, and where (owner decision D119): this is all that is kept of a
/// branch name or a title, which are read in memory and never stored. A pull request has one row for each
/// distinct key and route. A key is kept whether or not the store holds an issue with it: one that names no
/// stored issue still counts against the attribution.
/// </summary>
/// <param name="Route">One of <see cref="IssueKeyRoutes"/>: where the key was found.</param>
/// <param name="IssueKey">The key as Jira spells it, in upper case (<c>PAY-12</c>).</param>
public sealed record RawPullRequestIssueKey(string Host, string Repository, long Number, string Route, string IssueKey);

/// <summary>
/// The routes by which an issue is named for a pull request. <see cref="Branch"/> and <see cref="Title"/> are
/// the values of <see cref="RawPullRequestIssueKey.Route"/>: where a host's collector found an issue key.
/// <see cref="JiraLink"/> is the route of a <see cref="RawPullRequestLink"/>, which has a table of its own.
/// A route is added by its value here.
/// </summary>
public static class IssueKeyRoutes
{
    /// <summary>The pull request's source branch name.</summary>
    public const string Branch = "branch";

    /// <summary>The pull request's title.</summary>
    public const string Title = "title";

    /// <summary>A link to the pull request among an issue's development links in Jira: it stands for that issue's key.</summary>
    public const string JiraLink = "jira link";
}

/// <summary>
/// One commit of a pull request's commit history (owner decision D120): its SHA and when it was written, and
/// nothing else. Nothing of who wrote or committed it is kept, hashed or not, and no message.
/// </summary>
/// <param name="Sha">The commit's SHA. It is in no metric view and no report.</param>
/// <param name="Authored">
/// The commit's author time: when the change was written, never the committer time, which a rebase moves.
/// Null when the host gave the commit without one; a history with such a commit has no earliest author time
/// (owner decision D127). It is what the commit claims, not a time a host vouches for: it can lie before the
/// issue or in the future, and it never moves the as-of time.
/// </param>
public sealed record RawPullRequestCommit(string Host, string Repository, long Number, string Sha, DateTimeOffset? Authored);

/// <summary>The values of <see cref="RawPullRequest.History"/>.</summary>
public static class PullRequestHistoryStates
{
    /// <summary>The store holds the events the host had when the row was written, however few.</summary>
    public const string Read = "read";

    /// <summary>
    /// The row was written by a collection that could not read the pull request's events (for GitHub, one that
    /// could not read the Ops group's members, so no review could be classified). The events are asked for at
    /// the next sync whatever the list entry says, and until they are read no wait that rests on them is stated.
    /// </summary>
    public const string NotRead = "not read";

    /// <summary>
    /// The pull request's own events were asked for and the host did not give them: it refused or failed the
    /// request, its answer was not understood, or its list did not come to an end. Nothing of that read was
    /// stored, so events may be missing, and they are asked for again at the next sync. Until they are read
    /// no wait of this pull request that rests on them is stated, unless the events stored by earlier reads
    /// already give the event that ends it; the other pull requests of the host are not
    /// affected, which is the difference from <see cref="NotRead"/>.
    /// </summary>
    public const string Failed = "failed";
}

/// <summary>
/// One event on a pull request that can end a wait, as it was classified when it was first fetched: what it
/// was and what kind of actor it came from. Who the actor is never reaches the store, hashed or not, so the
/// classification is made by the collector and is not made again: <see cref="Actor"/> says what the actor was
/// at the sync that first stored the event (for the Ops group, by the membership read at that sync).
/// </summary>
public sealed record RawPullRequestEvent
{
    public required string Host { get; init; }

    public required string Repository { get; init; }

    public required long Number { get; init; }

    /// <summary>One of <see cref="PullRequestEventKinds"/>.</summary>
    public required string Kind { get; init; }

    /// <summary>The host's ID of the event within its kind (a review's ID): what makes a repeat of the event the same row.</summary>
    public required string EventId { get; init; }

    /// <summary>One of <see cref="PullRequestEventOutcomes"/>.</summary>
    public required string Outcome { get; init; }

    /// <summary>One of <see cref="PullRequestEventActors"/>.</summary>
    public required string Actor { get; init; }

    public required DateTimeOffset At { get; init; }
}

/// <summary>The values of <see cref="RawPullRequestEvent.Kind"/>. Another host's events (a vote, a comment on a file) are further values.</summary>
public static class PullRequestEventKinds
{
    /// <summary>A submitted review.</summary>
    public const string Review = "review";

    /// <summary>A reviewer's vote on Azure DevOps, other than a reset to no vote: its time is the vote's own thread's, never the reviewer's current vote, which has none.</summary>
    public const string Vote = "vote";

    /// <summary>A text comment on a file on Azure DevOps. A comment on the pull request as a whole is general conversation and is not stored.</summary>
    public const string FileComment = "file comment";
}

/// <summary>The values of <see cref="RawPullRequestEvent.Outcome"/>: what the event said, as the host reported it when the event was first fetched.</summary>
public static class PullRequestEventOutcomes
{
    public const string Approved = "approved";
    public const string ChangesRequested = "changes requested";
    public const string Commented = "commented";

    /// <summary>A review that had been dismissed by the time it was first fetched: a review, and not by itself an approval.</summary>
    public const string Dismissed = "dismissed";

    /// <summary>An outcome this version of the tool does not know.</summary>
    public const string Unknown = "unknown";
}

/// <summary>The values of <see cref="RawPullRequestEvent.Actor"/>. Only <see cref="Human"/> ends a wait for code review.</summary>
public static class PullRequestEventActors
{
    /// <summary>A person who is neither the author nor in the Ops group.</summary>
    public const string Human = "human";

    /// <summary>The pull request's own author.</summary>
    public const string Author = "author";

    /// <summary>A member of the configured Ops group at the sync that first stored the event.</summary>
    public const string Ops = "ops";

    /// <summary>An account the host marks as automation.</summary>
    public const string Automation = "automation";

    /// <summary>The host named no actor, or one of a type this version does not know: the event cannot be classified.</summary>
    public const string Unknown = "unknown";
}

/// <summary>
/// A closing of a pull request that the store saw and that no longer stands: a collection found the pull
/// request listed with no closing time (reopened, reactivated) or with another one, where the store held
/// <see cref="Closed"/>. <see cref="RawPullRequest.Closed"/> is only the closing that stands now, so this is
/// what lets a sprint that closed while the pull request was closed still be told so.
/// </summary>
/// <param name="Closed">The closing time the store held.</param>
/// <param name="ReopenedBy">
/// The time of the collection that found that closing gone (<see cref="PullRequestBatch.CollectedAt"/>). A
/// host's list does not say when a pull request was opened again: it was before this moment, and how long
/// before is not known. A closing that was made and undone between two collections was never seen at all.
/// </param>
public sealed record RawPullRequestPastClosure(string Host, string Repository, long Number, DateTimeOffset Closed, DateTimeOffset ReopenedBy)
{
    /// <summary>
    /// When the pull request was opened again, as the host says it (GitHub: the <c>reopened</c> issue event
    /// that followed the closing); null when no such time was read, which is always so on Azure DevOps. With
    /// it the closing has an exact end: an event made between <see cref="Closed"/> and this moment was made
    /// while the pull request was closed. Without it only <see cref="ReopenedBy"/> is known, and an event
    /// before that moment may as well have been made after the reopening.
    /// </summary>
    public DateTimeOffset? Reopened { get; init; }

    /// <summary>The moment up to which the pull request counts as closed under this closing: the reopening where the host gave it, and otherwise the collection that saw the closing gone.</summary>
    public DateTimeOffset Until => Reopened ?? ReopenedBy;

    /// <summary>
    /// Whether <paramref name="at"/> is a moment at which the pull request is known to have been closed under
    /// this closing: after it, and before the reopening the host gave. A closing whose reopening is known
    /// only as a bound holds no such moment, since the pull request may have been open again by any of them.
    /// </summary>
    public bool KnownToHold(DateTimeOffset at) => Reopened is { } reopened && Closed < at && at < reopened;
}

/// <summary>
/// What the last collection from a pull request host came to. A host with no row was never read. Whether a
/// host is configured is not here: the configuration says that.
/// </summary>
/// <param name="Host">One of <see cref="PullRequestHosts"/>.</param>
/// <param name="State">One of <see cref="PullRequestHostStates"/>: how the last read of the host's pull requests ended.</param>
/// <param name="Roster">One of <see cref="PullRequestRosterStates"/>: how the last read of the Ops group's members ended.</param>
public sealed record RawPullRequestHost(string Host, string State, string Roster)
{
    /// <summary>
    /// The start date the host's stored pull requests were collected under (the host's <c>collectFrom</c>
    /// setting), as the collection that last read the host's list recorded it; null when no start date
    /// bounded what was collected. A pull request last active before it may be missing from the store, so a
    /// sprint that began before it is not covered in full. It is not the setting as it is now: moving the
    /// setting back changes what the store holds only once a collection has read the whole list again, and a
    /// collection that failed leaves it as it was.
    /// </summary>
    public DateTimeOffset? CollectFrom { get; init; }

    /// <summary>
    /// The repositories the last read of the host that ended went through, as the host's collector names them
    /// (<see cref="RawPullRequest.Repository"/>), in the order they were configured then. A read that failed
    /// leaves it as it was. A repository that is configured now and is not here was added since: no read has
    /// gone through its list, so what the store lacks of it is not known, and is not nothing. Null when the
    /// store does not record it (a row written before it was recorded): nothing is concluded from that.
    /// </summary>
    public IReadOnlyList<string>? Repositories { get; init; }

    /// <summary>
    /// Where the host's stored pull requests were read from (<see cref="PullRequestSource.Address"/>), as the
    /// collection that last wrote them recorded it. A read that failed leaves it as it was. Null when the
    /// store does not record it (a row written before it was recorded): the source is then taken to be the
    /// configured one, and the next read of the host records it.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>
    /// Whether the last read of the host that ended looked at every pull request it listed for issue keys, in
    /// its branch name and in its title: it ran with the first-commit evidence
    /// turned on. A read that failed leaves it as it was. While it is false the store's pull requests may lack
    /// keys that their branches or titles hold (they were stored before the evidence was turned on, or while
    /// it was off), so the next read with the evidence on goes through every whole list, and the evidence
    /// counts the host as read in part.
    /// </summary>
    public bool IssueKeysRead { get; init; }
}

/// <summary>
/// Where a configured host's pull requests are read from. A pull request is one by host, repository and number
/// (<see cref="RawPullRequest"/>), and none of the three says which server or organization it is of: rows read
/// from one source would be continued, and overwritten, by another that has the same repository names. So the
/// store records the source with the host's rows (<see cref="RawPullRequestHost.Source"/>), and every rule
/// about it is a comparison made here, as <see cref="CollectionScope"/> does for Jira.
/// </summary>
/// <param name="Host">One of <see cref="PullRequestHosts"/>.</param>
/// <param name="HostName">The host's name as a message words it.</param>
/// <param name="Address">The address every request to the host is relative to. It is recorded in the store and never put into a message.</param>
/// <param name="Settings">The settings that decide the address, as a message names them.</param>
/// <param name="AnotherSource">What rows of another address are of, as a message words it.</param>
public sealed record PullRequestSource(string Host, string HostName, string Address, string Settings, string AnotherSource)
{
    /// <summary>
    /// Whether the store's rows of the host were read from another source than this one. A host that was
    /// never read has none, and rows that do not say where they were read from are taken to be this source's.
    /// </summary>
    public bool DiffersFrom(RawPullRequestHost? recorded) => recorded?.Source is { } source && source != Address;

    /// <summary>
    /// Stops when the store's rows of the host were read from another source: a sync would write this
    /// source's pull requests over them, and a rebuild or a report would pass them off as this source's. Only
    /// a backfill, which removes them and reads the host whole, makes the store this source's. The message
    /// names the settings and neither address.
    /// </summary>
    public void RequireSameAs(RawPullRequestHost? recorded)
    {
        if (DiffersFrom(recorded))
        {
            throw new UserFacingException(
                $"{Settings} in the configuration file changed since the store's {HostName} pull requests were last read, so the store holds the pull requests of {AnotherSource}. Run backfill.");
        }
    }
}

/// <summary>The values of <see cref="RawPullRequestHost.State"/>.</summary>
public static class PullRequestHostStates
{
    /// <summary>The last read ended and its rows were stored, however few: an empty answer is a read.</summary>
    public const string Read = "read";

    /// <summary>The last read failed. The rows of earlier reads stay as they were.</summary>
    public const string Failed = "failed";
}

/// <summary>The values of <see cref="RawPullRequestHost.Roster"/>.</summary>
public static class PullRequestRosterStates
{
    public const string Read = "read";
    public const string Failed = "failed";

    /// <summary>The read of the host failed and does not say how far the roster's got.</summary>
    public const string NotRead = "not read";

    /// <summary>No Ops group is configured for the host, so there was nothing to read.</summary>
    public const string NotConfigured = "not configured";
}

/// <summary>
/// One write of pull request rows: what a host's collector fetched, and what the read came to, in one
/// transaction. Rows are added to the stored ones and replace those of the same pull request; an event already
/// stored is left as it is, so its classification stays the first one. Nothing is deleted by a batch, unless it replaces
/// its host's rows (<see cref="ReplacesHost"/>), apart from the issue keys and the commits of the batch's own
/// pull requests, which are replaced with the batch's (<see cref="IssueKeys"/>, <see cref="Commits"/>).
/// A stored closing time that a row of the batch no longer has is kept as a <see cref="RawPullRequestPastClosure"/>.
/// </summary>
/// <param name="SaltFingerprint">The fingerprint of the salt the authors were hashed with; a batch under another salt than the store's people were hashed with is refused.</param>
/// <param name="CollectedAt">
/// When the read that gave the batch ended, by the collectors' clock and not by the machine's: the moment by
/// which a pull request whose stored closing the batch no longer has was seen open again.
/// </param>
public sealed record PullRequestBatch(
    IReadOnlyList<RawPullRequest> PullRequests,
    IReadOnlyList<RawPullRequestEvent> Events,
    RawPullRequestHost HostState,
    string SaltFingerprint,
    DateTimeOffset CollectedAt)
{
    /// <summary>
    /// Destructive: the stored rows of the batch's host were read from another source
    /// (<see cref="PullRequestSource"/>), so the host's pull requests, events, past closures, issue keys and
    /// commits are removed and the batch is written in their place, in the same transaction. Only a backfill under a changed
    /// source writes such a batch; the rows of other hosts are not touched.
    /// </summary>
    public bool ReplacesHost { get; init; }

    /// <summary>
    /// Closings that no longer stand, as the host itself tells them, each with the reopening that ended it
    /// (<see cref="RawPullRequestPastClosure.Reopened"/>). A collector gives them for a pull request of this
    /// batch that it found open again. One the store already keeps (the same closing time) gets its exact
    /// end; one the store never saw is added. <see cref="RawPullRequestPastClosure.ReopenedBy"/> is not taken
    /// from here: it is this batch's <see cref="CollectedAt"/>.
    /// </summary>
    public IReadOnlyList<RawPullRequestPastClosure> PastClosures { get; init; } = [];

    /// <summary>
    /// The issue keys found for the pull requests of this batch (<see cref="RawPullRequestIssueKey"/>). They
    /// replace what the store holds for each pull request in <see cref="PullRequests"/>: a pull request of
    /// the batch that has none here is stored with none.
    /// </summary>
    public IReadOnlyList<RawPullRequestIssueKey> IssueKeys { get; init; } = [];

    /// <summary>
    /// The commits of the pull requests of this batch (<see cref="RawPullRequestCommit"/>). They replace what
    /// the store holds for each pull request in <see cref="PullRequests"/>, as the keys do: a collector that
    /// writes a pull request without reading its commits again gives the stored ones back here, and a row
    /// whose <see cref="RawPullRequest.Commits"/> says they were not read or could not be read has none.
    /// </summary>
    public IReadOnlyList<RawPullRequestCommit> Commits { get; init; } = [];
}
