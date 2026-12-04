using System.Globalization;
using Telltale.Collectors.Ado;
using Telltale.Collectors.GitHub;
using Telltale.Collectors.Jira;
using Telltale.Collectors.PullRequests;
using Telltale.Core;
using Telltale.Core.Configuration;
using Telltale.Core.Derive;
using Telltale.Core.Identity;
using Telltale.Core.Secrets;
using Telltale.Core.Storage;
using Telltale.Reporting;

namespace Telltale.Pipeline;

/// <summary>
/// What a host gives the pipeline from the outside world, besides the settings and the store: the command
/// line builds it from its services, and another host (a scheduled job, a service) would build its own.
/// </summary>
/// <param name="HttpHandler">Carries every call to Jira.</param>
/// <param name="Clock">The source of "now": the as-of time of a rebuild, and the waits Jira asks for.</param>
/// <param name="Secrets">Where the hashing salt is read from by a command that does not fetch.</param>
/// <param name="Out">Where a step says what it did: the report it wrote, what a backfill replaced, a query's rows.</param>
/// <param name="Notices">Where a step says what the operator should know and no result depends on: changelog anomalies, a wait, a sprint without a window.</param>
/// <param name="ReportDirectory">Where reports are written, one file per sprint.</param>
public sealed record PipelineEnvironment(HttpMessageHandler HttpHandler, TimeProvider Clock, ISecretStore Secrets, TextWriter Out, TextWriter Notices, string ReportDirectory);

/// <summary>
/// The pipeline's steps and every rule about when one may run, over checked settings and an opened store:
/// collect (backfill or sync), derive, report, query. A host only chooses the steps: <c>run</c> is sync,
/// derive, report. The rules are here and not in a host: the as-of time, when derived data is stale, when
/// a store was filled under other settings or another salt, and which sprints the store covers. A refusal is
/// a <see cref="UserFacingException"/> that names what repairs it.
/// </summary>
public sealed class PipelineSteps
{
    private readonly PipelineEnvironment _environment;
    private readonly TelltaleSettings _settings;
    private readonly ITelltaleStore _store;
    private readonly CollectionSecrets? _secrets;
    private readonly Lazy<string?> _saltAtHand;

    /// <param name="environment">The outside world.</param>
    /// <param name="settings">The checked configuration.</param>
    /// <param name="store">The store, initialised, and this pipeline's alone for as long as it is used.</param>
    /// <param name="secrets">The secrets a collection needs; null for a host that will only derive, report or query.</param>
    public PipelineSteps(PipelineEnvironment environment, TelltaleSettings settings, ITelltaleStore store, CollectionSecrets? secrets)
    {
        _environment = environment;
        _settings = settings;
        _store = store;
        _secrets = secrets;

        // Read at most once, whichever steps ask for it: a host that fetches has read it already.
        _saltAtHand = new Lazy<string?>(() => secrets?.HashingSalt ?? (environment.Secrets.Get(SecretName.HashingSalt) is { } salt && !string.IsNullOrWhiteSpace(salt) ? salt.Trim() : null));
    }

    /// <summary>
    /// Fetches everything from the configured start date and replaces the store's issues, changes and sprints
    /// with it, then says how many of each the store held before and holds now. A backfill removes what it
    /// did not fetch, so the counts are how the user sees one that replaced much with little.
    /// </summary>
    /// <param name="allowEmpty">Lets the backfill replace stored issues or sprints with none (<c>--allow-empty</c>).</param>
    public async Task BackfillAsync(bool allowEmpty, CancellationToken cancellationToken)
    {
        // The store is this pipeline's alone (the host sees to it), so nothing changes it between the counts and the write.
        var before = await _store.CountRawAsync(cancellationToken);
        using var jira = OpenJira();
        await CollectFromJiraAsync(jira, CollectionMode.Backfill, allowEmpty, cancellationToken);

        // Said as soon as Jira's batch is committed, and before any pull request host is asked: a host that
        // then fails ends the command, and what the backfill replaced must not go unsaid with it.
        var now = await _store.CountRawAsync(cancellationToken);
        await _environment.Out.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"The store now holds what Jira returned. Issues: {before.Issues} before, {now.Issues} now. Sprints: {before.Sprints} before, {now.Sprints} now. Changes: {before.Changes} before, {now.Changes} now."));
        await CollectBesideJiraAsync(jira, CollectionMode.Backfill, cancellationToken);
    }

    /// <summary>
    /// The whole pipeline: sync, derive, and the report of <paramref name="sprintId"/> or, without one, of the
    /// most recently completed sprint. When there is no sprint to report, the store has still been brought up
    /// to date, and that is said, not failed (owner decision D28).
    /// <para>
    /// A Jira failure stops the run there, as it stops a sync. A pull request host that cannot be read does
    /// not, and neither do Jira's development links: by then Jira's batch is stored and so is the failure,
    /// with whatever the read had read whole, and the report has words for exactly that (the host's rows say
    /// its last read failed, and the first-commit section's table of what was read says it of what Jira
    /// lists). So the run still derives and writes the report, and then fails with the
    /// message of what could not be read, so that the exit code says the store is not up to date.
    /// </para>
    /// </summary>
    public async Task RunAsync(long? sprintId, CancellationToken cancellationToken)
    {
        await RequireConfiguredPullRequestSourcesAsync(cancellationToken);
        UserFacingException? hostFailure = null;
        using (var jira = OpenJira())
        {
            await CollectFromJiraAsync(jira, CollectionMode.Incremental, allowEmpty: false, cancellationToken);
            try
            {
                await CollectBesideJiraAsync(jira, CollectionMode.Incremental, cancellationToken);
            }
            catch (UserFacingException failure)
            {
                hostFailure = failure;
            }
        }

        try
        {
            await DeriveAsync(cancellationToken);
            await ReportAsync(sprintId, needsSprint: false, cancellationToken);
        }
        catch (UserFacingException refusal) when (hostFailure is not null)
        {
            // Both are said: the host's failure is why the command fails either way.
            throw new UserFacingException($"{hostFailure.Message}{Environment.NewLine}{refusal.Message}", new AggregateException(hostFailure, refusal));
        }

        if (hostFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(hostFailure).Throw();
        }
    }

    /// <summary>Brings the raw tables up to date with what changed in Jira since the last sync or backfill.</summary>
    public async Task SyncAsync(CancellationToken cancellationToken)
    {
        await RequireConfiguredPullRequestSourcesAsync(cancellationToken);
        using var jira = OpenJira();
        await CollectFromJiraAsync(jira, CollectionMode.Incremental, allowEmpty: false, cancellationToken);
        await CollectBesideJiraAsync(jira, CollectionMode.Incremental, cancellationToken);
    }

    /// <summary>The secrets a collection needs, which a host that collects passes in.</summary>
    private CollectionSecrets SecretsOfACollection =>
        _secrets ?? throw new InvalidOperationException("This command was started without the secrets a collection needs.");

    /// <summary>
    /// The one client a command reads Jira through, for Jira's own data and for its development links alike:
    /// what it learns of the site (that Jira has answered, owner decision D111) and the time it spends on
    /// failures hold for the command, not for each read.
    /// </summary>
    private JiraConnection OpenJira() => new(_environment.HttpHandler, _settings.Jira, SecretsOfACollection, _environment.Clock, _environment.Notices);

    /// <summary>
    /// Jira is read first, before any pull request host (<see cref="CollectPullRequestsAsync"/>): the sprints
    /// come from its board, and its batch settles which salt the store's people are hashed with.
    /// </summary>
    private Task CollectFromJiraAsync(JiraConnection jira, CollectionMode mode, bool allowEmpty, CancellationToken cancellationToken) =>
        new JiraCollector(jira, _settings.Jira, SecretsOfACollection, keepsIssueKeys: _settings.FirstCommitEvidence is not null)
            .BringUpToDateAsync(_store, mode, allowEmpty, cancellationToken);

    /// <summary>
    /// Everything that is read once Jira's batch is stored: Jira's development links, while the first-commit
    /// evidence is on, and then each configured pull request host. The links come first because a host's
    /// collector reads the commit history of a pull request that Jira links to (owner decision D122). A
    /// failure of the links' read loses nothing else (D121): the hosts are still read, and the command then
    /// fails with what each read that failed said.
    /// </summary>
    private async Task CollectBesideJiraAsync(JiraConnection jira, CollectionMode mode, CancellationToken cancellationToken)
    {
        UserFacingException? linksFailure = null;
        try
        {
            await CollectDevelopmentLinksAsync(jira, cancellationToken);
        }
        catch (UserFacingException failure)
        {
            linksFailure = failure;
        }

        try
        {
            await CollectPullRequestsAsync(mode, cancellationToken);
        }
        catch (UserFacingException hostFailure) when (linksFailure is not null)
        {
            throw new UserFacingException($"{linksFailure.Message}{Environment.NewLine}{hostFailure.Message}", new AggregateException(linksFailure, hostFailure));
        }

        if (linksFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(linksFailure).Throw();
        }
    }

    /// <summary>
    /// Jira's development links, read only while the first-commit evidence is on (owner decision D121): the
    /// pull requests and the commits Jira lists for each stored issue of which the store does not hold one
    /// or the other as the issue is now. The two kinds are read apart (owner decision D142).
    /// What the read came to is stored either way: a read that stops stores the issues it had read by then
    /// and records itself as failed, and then fails this step with its message.
    /// </summary>
    private async Task CollectDevelopmentLinksAsync(JiraConnection jira, CancellationToken cancellationToken)
    {
        if (_settings.PullRequestAddresses is not { } addresses)
        {
            return;
        }

        var collector = new JiraDevelopmentLinkCollector(jira, _environment.Notices, addresses);
        try
        {
            await _store.WriteDevelopmentLinksAsync(await collector.FetchAsync(await _store.ReadRawAsync(cancellationToken), cancellationToken), cancellationToken);
        }
        catch (DevelopmentLinksReadStoppedException stopped)
        {
            await _store.WriteDevelopmentLinksAsync(stopped.Read, cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Each configured pull request host, once Jira's batch is stored. A backfill reads each host's whole
    /// list, where a sync stops once it reaches pull requests that have not changed. It removes no pull
    /// request of a host that is still read from where its rows were read from; for a host whose source
    /// changed it removes what the store holds of the host and says so (<see cref="PullRequestSource"/>).
    /// A host that cannot be read fails this step after the store has recorded that, with the host's message.
    /// </summary>
    private Task CollectPullRequestsAsync(CollectionMode mode, CancellationToken cancellationToken)
    {
        var secrets = SecretsOfACollection;
        return PullRequestCollection.BringUpToDateAsync(PullRequestCollectors(secrets), _store, everything: mode == CollectionMode.Backfill, IdentityHash.SaltFingerprint(secrets.HashingSalt), _environment.Clock, _environment.Out, cancellationToken);
    }

    /// <summary>
    /// What every command but a backfill asks before it reads or writes anything of a pull request host: the
    /// store's rows of each configured host were read from where the configuration reads the host now. Rows
    /// of another server or organization would be continued by a sync and passed off as the configured one's
    /// by a rebuild or a report. A sync asks before Jira is read, so a refused sync changes nothing. A host
    /// that is no longer configured is not asked about: its rows are in no figure.
    /// </summary>
    private async Task RequireConfiguredPullRequestSourcesAsync(CancellationToken cancellationToken)
    {
        if (_settings.PullRequestSources is not { Count: > 0 } sources)
        {
            return;
        }

        var hosts = await _store.ReadPullRequestHostsAsync(cancellationToken);
        foreach (var source in sources)
        {
            source.RequireSameAs(hosts.FirstOrDefault(host => host.Host == source.Host));
        }
    }

    /// <summary>
    /// The collector of each pull request host that is configured, in the order they are read; none for a
    /// Jira-only configuration, which then makes no pull request call at all. Another host is another entry.
    /// </summary>
    private IEnumerable<IPullRequestCollector> PullRequestCollectors(CollectionSecrets secrets)
    {
        if (_settings.GitHub is { } github)
        {
            yield return new GitHubCollector(
                _environment.HttpHandler, github,
                secrets.GitHubToken ?? throw new InvalidOperationException("This command was started without the GitHub token a collection from GitHub needs."),
                secrets.HashingSalt, _environment.Clock, _environment.Notices, _settings.IssueKeys);
        }

        if (_settings.Ado is { } ado)
        {
            yield return new AdoCollector(
                _environment.HttpHandler, ado,
                secrets.AdoToken ?? throw new InvalidOperationException("This command was started without the Azure DevOps token a collection from Azure DevOps needs."),
                secrets.HashingSalt, _environment.Clock, _environment.Notices, _settings.IssueKeys);
        }
    }

    /// <summary>
    /// Rebuilds every derived table and metric view from the raw tables, and logs the changelog anomalies it
    /// found to standard error: one line with the totals, then one line for each anomaly (an issue and a kind)
    /// the previous rebuild did not have. The store's <c>anomaly</c> table holds the full list. A line holds the
    /// Jira issue ID and the kind's fixed message, never the key. Derive is the step that builds the timelines,
    /// so it is the one that logs.
    /// </summary>
    public async Task DeriveAsync(CancellationToken cancellationToken)
    {
        var completeFrom = await RequireFilledUnderTheConfigurationAsync(cancellationToken);
        await RequireStoredSaltAsync(cancellationToken);
        var raw = await _store.ReadRawAsync(cancellationToken);
        RequireBaselineSprints(raw, completeFrom);
        var derived = Derivation.Derive(raw, _settings.Derivation, AsOf(raw));
        var previous = await _store.ReadAnomaliesAsync(cancellationToken);
        var source = await SourceAsync(cancellationToken);
        await _store.ReplaceDerivedAsync(derived, source, cancellationToken);

        // Owner decision D51: such a sprint stops nothing. It is in no figure, and the console says so.
        foreach (var sprintId in derived.ClosedSprintsWithoutAnEnd)
        {
            await _environment.Notices.WriteLineAsync($"{SprintWindows.ClosedWithoutAnEnd(sprintId)}: no delivery is counted in it, and it cannot be reported or be a baseline sprint.");
        }

        if (derived.Anomalies.Count == 0)
        {
            return;
        }

        // The totals and the per-issue lines go to the operator, who holds the store and its per-issue derived
        // tables anyway. The report's footer gives the count of issues alone.

        var unseen = derived.Anomalies.Where(anomaly => !previous.Contains((anomaly.IssueId, anomaly.Message))).ToList();
        var issues = derived.Anomalies.Select(anomaly => anomaly.IssueId).Distinct(StringComparer.Ordinal).Count();
        await _environment.Notices.WriteLineAsync(
            $"Changelog anomalies: {derived.Anomalies.Count} across {issues} {(issues == 1 ? "issue" : "issues")}, {unseen.Count} new since the previous derive.");
        foreach (var anomaly in unseen)
        {
            await _environment.Notices.WriteLineAsync($"Changelog anomaly: issue {anomaly.IssueId}: {anomaly.Message}.");
        }
    }

    /// <summary>
    /// What a rebuild from the stored raw data under the current configuration is built from. The store
    /// keeps the digest of its raw data, so this reads one row and no raw row.
    /// </summary>
    private async Task<DerivedSource> SourceAsync(CancellationToken cancellationToken) =>
        _settings.DerivedFrom(await _store.ReadRawDigestAsync(cancellationToken) ?? "");

    /// <summary>
    /// Derive and report read what the store holds, and the store holds what the settings it was last filled
    /// under asked for. Under other settings (another site, board, projects, start date or history fields)
    /// its figures would be the old settings', so the command stops, as a sync does. A store nothing was ever
    /// fetched into has nothing of another setting's.
    /// Returns the moment from which the store holds every issue (the start date it was last filled from; null
    /// when it names none), so a step reads what the store was filled from once and passes this on.
    /// </summary>
    private async Task<DateTimeOffset?> RequireFilledUnderTheConfigurationAsync(CancellationToken cancellationToken)
    {
        if (await _store.ReadWatermarkAsync(JiraCollector.WatermarkName, cancellationToken) is not { } filled)
        {
            return null;
        }

        filled.Scope.RequireSameAs(JiraCollector.ScopeOf(_settings.Jira));

        // The same of each pull request host: its rows are what the source they were read from has.
        await RequireConfiguredPullRequestSourcesAsync(cancellationToken);
        return JiraCollector.CompleteFrom(filled.Scope);
    }

    /// <summary>
    /// Derive and report need no secret. But when the salt is at hand and is not the one the stored people
    /// were hashed with, the store is about to be filled under two salts, under which one person is two
    /// people in it, until a backfill settles it: the command stops, as a sync would.
    /// </summary>
    private async Task RequireStoredSaltAsync(CancellationToken cancellationToken)
    {
        if (_saltAtHand.Value is { } salt)
        {
            IdentityHash.RequireSaltOf(await _store.ReadSaltFingerprintAsync(cancellationToken), salt);
        }
    }

    /// <summary>
    /// The as-of time that closes open intervals and the active sprint's window: the clock, read when
    /// derive starts, so after any sync in the same command. It is never earlier than the newest
    /// thing a host reported, because a host's clock can run ahead of this machine's; otherwise an issue
    /// finished moments ago would fall outside the active sprint, and a merge or a review made moments ago
    /// would be missing from the report of the run that collected it. That holds of Jira and of every pull
    /// request host alike: when a pull request was opened, merged and closed, when each of its events was
    /// made, and the times of a closing that no longer stands all count toward that newest moment.
    /// </summary>
    private DateTimeOffset AsOf(RawData raw)
    {
        var now = _environment.Clock.GetUtcNow();
        var newest = raw.Changes.Select(change => (DateTimeOffset?)change.At)
            .Concat(raw.Issues.Select(issue => (DateTimeOffset?)issue.Updated))
            .Concat(raw.PullRequests.SelectMany(pullRequest => new[] { pullRequest.Opened, pullRequest.Merged, pullRequest.Closed }))
            .Concat(raw.PullRequestEvents.Select(happened => (DateTimeOffset?)happened.At))
            .Concat(raw.PullRequestPastClosures.SelectMany(closure => new[] { closure.Closed, closure.ReopenedBy, closure.Reopened }))
            .Max() ?? DateTimeOffset.MinValue;

        // Windows are half-open, so the as-of time must be after the newest moment, not equal to it.
        // Stored times have millisecond precision.
        return newest >= now ? newest.AddMilliseconds(1) : now;
    }

    /// <summary>
    /// Writes one sprint's report and says where. Without <paramref name="sprintId"/> it is the most recently
    /// completed sprint's. When no sprint has completed, <paramref name="needsSprint"/> decides: a command whose
    /// only job is the report fails; one that also updated the store says no report was written and succeeds
    /// (owner decision D28).
    /// </summary>
    public async Task ReportAsync(long? sprintId, bool needsSprint, CancellationToken cancellationToken)
    {
        var (completeFrom, derivedFrom) = await RequireCurrentDerivedDataAsync(cancellationToken);

        var sprint = sprintId?.ToString(CultureInfo.InvariantCulture)
            ?? await SprintReport.MostRecentlyCompletedSprintAsync(_store, cancellationToken);
        if (sprint is null)
        {
            if (needsSprint)
            {
                throw new UserFacingException("No sprint in the store has completed yet. Name a sprint with --sprint.");
            }

            await _environment.Out.WriteLineAsync("The store is up to date. No sprint has completed yet, so no report was written.");
            return;
        }

        // When each sprint with a window started, from the views: a report reads no raw row unless it has to
        // explain a refusal.
        var starts = (await _store.QueryViewsAsync<(string SprintId, string Started)>("SELECT sprint_id, started FROM delivered_per_sprint;", cancellationToken: cancellationToken))
            .Select(window => (window.SprintId, StoredTime.FromStored(window.Started)))
            .ToList();
        if (starts.All(window => window.SprintId != sprint)
            && (await _store.ReadRawAsync(cancellationToken)).Sprints.FirstOrDefault(stored => stored.SprintId == sprint) is { } named
            && SprintWindows.IsClosedWithoutAnEnd(named))
        {
            throw new UserFacingException($"{SprintWindows.ClosedWithoutAnEnd(sprint)} and no figures. No report was written.");
        }

        // Asked at every report, not only when the list or the raw data changed: a backfill from a later
        // start date can leave both as they were and still make a sprint one the store no longer covers.
        try
        {
            FetchedRange.RequireReportable(sprint, starts, completeFrom);
        }
        catch (UserFacingException refusal) when (sprintId is null && !needsSprint)
        {
            // The owner named no sprint and the store was updated: that the last completed sprint cannot be
            // reported is said, like "no sprint has completed" (owner decision D28), and is not a failure.
            await _environment.Out.WriteLineAsync($"The store is up to date. {refusal.Message}");
            return;
        }

        BaselineSprintRules.RequireWithinWhatWasFetched(starts, _settings.BaselineSprintIds, completeFrom);

        var (path, summaryPath) = await SprintReport.WriteAsync(_store, sprint, _settings.TimeZone, [.. _settings.BaselineSprintIds.Order(StringComparer.Ordinal)], derivedFrom, _environment.ReportDirectory, cancellationToken);
        await _environment.Out.WriteLineAsync($"Wrote {path}");
        await _environment.Out.WriteLineAsync($"Wrote {summaryPath}");
    }

    /// <summary>
    /// Runs the owner's SQL over the metric views and prints the rows as a markdown table (owner decision
    /// D48). It is refused wherever a report would be: the views answer from the derived data as it is, so
    /// derived data that is missing, stale or from other settings would be passed off as current.
    /// </summary>
    public async Task QueryAsync(string sql, CancellationToken cancellationToken)
    {
        await RequireCurrentDerivedDataAsync(cancellationToken);
        try
        {
            await _environment.Out.WriteAsync(Markdown.Table(await _store.QueryViewRowsAsync(sql, cancellationToken)));
        }
        catch (InvalidOperationException refusal) when (refusal.InnerException is System.Data.Common.DbException)
        {
            // The guard's refusal: the SQL asked for something that is not a metric view.
            throw new UserFacingException(refusal.Message, refusal);
        }
    }

    /// <summary>
    /// What every command that reads the metric views asks first: the store was filled under the configured
    /// collection settings, its people are hashed with the salt at hand, and the derived data was built from
    /// the raw data and the settings as they are now. Each refusal names the command that repairs it.
    /// Returns the moment from which the store holds every issue (see <see cref="RequireFilledUnderTheConfigurationAsync"/>),
    /// and the record of what the derived data was built from, which then equals what a rebuild would record now.
    /// </summary>
    /// <remarks>
    /// A refusal that names derive as the remedy (<see cref="DeriveFirstException"/>, also the store's own
    /// for derived data another version built) is not enough on one path: the first-commit evidence is on and an
    /// issue in the store has no key (the setting was turned on over a store filled without it), so derive
    /// would stop and ask for a backfill (owner decision D123). The refusal then says so as well. The raw
    /// rows are read only to explain a refusal, never for a command that goes through.
    /// </remarks>
    private async Task<(DateTimeOffset? CompleteFrom, DerivedSource DerivedFrom)> RequireCurrentDerivedDataAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await RequireDerivedDataAsItIsAsync(cancellationToken);
        }
        catch (DeriveFirstException refusal) when (_settings.FirstCommitEvidence is not null)
        {
            var withoutKey = FirstCommitEvidence.IssuesWithoutKey((await _store.ReadRawAsync(cancellationToken)).Issues);
            if (withoutKey == 0)
            {
                throw;
            }

            throw new UserFacingException($"{refusal.Message} {FirstCommitEvidence.BackfillBeforeDerive(withoutKey)}", refusal);
        }
    }

    /// <summary>The checks of <see cref="RequireCurrentDerivedDataAsync"/>, each with the refusal it gives when the derived data is all that is out of date.</summary>
    private async Task<(DateTimeOffset? CompleteFrom, DerivedSource DerivedFrom)> RequireDerivedDataAsItIsAsync(CancellationToken cancellationToken)
    {
        var completeFrom = await RequireFilledUnderTheConfigurationAsync(cancellationToken);
        await RequireStoredSaltAsync(cancellationToken);
        var derivedFrom = await _store.ReadDerivedSourceAsync(cancellationToken)
            ?? throw new DeriveFirstException("The store has no derived data yet.");

        // The views would answer from the old derived tables without a sign, so the report checks first.
        var current = await SourceAsync(cancellationToken);
        if (derivedFrom.RawDigest != current.RawDigest)
        {
            throw new DeriveFirstException("The raw data changed since the derived data was built.");
        }

        // The stored business days were counted in the old time zone, around the old holidays.
        if (derivedFrom.TimeZone != current.TimeZone || derivedFrom.Holidays != current.Holidays)
        {
            throw new DeriveFirstException("The time zone or the holidays in the configuration changed since the derived data was built.");
        }

        // What is delivered, when a cycle starts and what a reopen is were decided with the old roles and resolutions.
        if (derivedFrom.StatusRoles != current.StatusRoles || derivedFrom.AbandonedResolutionIds != current.AbandonedResolutionIds)
        {
            throw new DeriveFirstException("statusRoles or abandonedResolutionIds in the configuration file changed since the derived data was built.");
        }

        // The baseline views were built from the list as it was at the last derive. A report under another
        // list would print the old baseline as if it were the configured one. This is the one check: a list
        // equal to the derived one passed derive's checks against this same raw data.
        if (derivedFrom.BaselineSprintIds != current.BaselineSprintIds)
        {
            // Deriving again is the remedy only for a list derive would accept; otherwise say what derive would.
            RequireBaselineSprints(await _store.ReadRawAsync(cancellationToken), completeFrom);
            throw new DeriveFirstException("baselineSprintIds in the configuration file changed since the derived data was built.");
        }

        // brief_visit and the view over it were built under the thresholds the last derive recorded. Deriving
        // again is all it takes: the thresholds decide nothing about what is fetched.
        if (derivedFrom.BriefVisitThresholds != current.BriefVisitThresholds)
        {
            throw new DeriveFirstException("briefVisitThresholds in the configuration file changed since the derived data was built.");
        }

        // The measured time in status was built under the treatment the last derive recorded, and the report
        // states that treatment. Deriving again is all it takes: the treatment decides nothing about what is fetched.
        if (derivedFrom.BriefVisitTreatment != current.BriefVisitTreatment)
        {
            throw new DeriveFirstException("briefVisitTreatment in the configuration file changed since the derived data was built.");
        }

        // Which pull requests have a wait was decided by the repositories listed at the last derive. Deriving
        // again is all it takes for the figures; a repository that was never read is the next sync's to read.
        if (derivedFrom.PullRequestRepositories != current.PullRequestRepositories)
        {
            throw new DeriveFirstException("The pull request repositories in the configuration file changed since the derived data was built.");
        }

        // The first-commit evidence was built, or left out, under the setting the last derive recorded, with
        // the issue types it left out. Deriving again is the remedy for the figures; with the setting turned
        // on over a store filled without it, the refusal goes on to say that a backfill is needed before
        // that (RequireCurrentDerivedDataAsync).
        if (derivedFrom.FirstCommitEvidence != current.FirstCommitEvidence)
        {
            throw new DeriveFirstException($"{FirstCommitEvidenceSettings.Name} in the configuration file changed since the derived data was built.");
        }

        // Each check above compares the fields it knows and says which setting changed. This one compares the
        // two records whole, so that a field added later and forgotten above still stops the command: the
        // message is less exact, and stale derived data is never passed off as current.
        if (derivedFrom != current)
        {
            throw new DeriveFirstException("The configuration or the raw data changed since the derived data was built.");
        }

        return (completeFrom, derivedFrom);
    }

    /// <summary>
    /// What the raw data can say against the baseline sprint list: every baseline sprint is a completed sprint
    /// with a sprint window, and none started before the start date the store was last filled from.
    /// </summary>
    private void RequireBaselineSprints(RawData raw, DateTimeOffset? completeFrom)
    {
        BaselineSprintRules.RequireCompleted(raw.Sprints, _settings.BaselineSprintIds);
        BaselineSprintRules.RequireWindow(raw.Sprints, _settings.BaselineSprintIds);
        if (_settings.BaselineSprintIds.Count > 0)
        {
            BaselineSprintRules.RequireWithinWhatWasFetched(
                raw.Sprints.Where(sprint => sprint.Start is not null).Select(sprint => (sprint.SprintId, sprint.Start!.Value)),
                _settings.BaselineSprintIds,
                completeFrom);
        }
    }
}
