using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using Telltale.Core;
using Telltale.Core.Identity;
using Telltale.Core.Storage;

namespace Telltale.Storage.Sqlite;

/// <summary>
/// The store as one SQLite file. The schema lives in the embedded scripts under <c>Sql/</c>; this
/// class runs them and maps rows. Scripts in a folder run in file-name order.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>Sql/Migrations</c>: raw tables. Each script runs once per database, recorded by file name. Never edit one
/// that has been merged; add a new file. Raw data is costly to refetch, so these tables are never dropped.
/// Their rows are added and updated by Jira's own IDs (<see cref="WriteRawAsync"/>),
/// except for a batch with <see cref="RawBatch.ReplacesEverything"/>: a backfill removes every issue, change and sprint and writes what it
/// fetched in their place, so a row for something that has left Jira does not stay. Statuses are only ever added and updated.</item>
/// <item><c>Sql/Derived</c>: derived tables, and internal views over them that no query may read (they are not
/// metric views). Every rebuild drops what the last one created and runs every script, so a
/// changed definition needs no migration (ADR-0002). A script only creates; it never drops.
/// The order the scripts of a folder run in means nothing, and no script's name is chosen for it: see
/// <see cref="ReplaceDerivedAsync"/>.</item>
/// <item><c>Sql/Views</c>: metric views, the only thing Reporting and ad hoc SQL read. Rebuilt the same way, after the
/// derived tables. A metric view gives no person hash and no issue ID, which the tables under it hold (ADR-0009).</item>
/// <item>Tables and views the scripts create are recorded in <c>derived_object</c>, with their kind: <c>table</c>,
/// <c>internal view</c> or <c>view</c> (a metric view). Anything else in the database
/// (a view the owner saved by hand) is left alone.</item>
/// </list>
/// Times are stored as UTC text (<see cref="StoredTime"/>).
/// </remarks>
public sealed class SqliteStore : ITelltaleStore
{
    private readonly string _connectionString;
    private readonly string _readOnlyConnectionString;

    static SqliteStore()
    {
        // Process-wide Dapper setting: issue_id maps to IssueId. Set once here, never in a test.
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public SqliteStore(string databasePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // No pooling: a pooled connection keeps the file open after dispose, and a command-line run gains nothing from a pool.
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
            ForeignKeys = true,
        }.ToString();

        // Queries over the metric views cannot write to the file, whatever SQL they are given.
        _readOnlyConnectionString = ReadOnlyConnectionString(databasePath);
    }

    /// <summary>
    /// The migrations after which the file is rebuilt (VACUUM). <c>secure_delete</c> overwrites what a
    /// connection of this version deletes; it does nothing for what an earlier version deleted or dropped and
    /// left in the file's free pages: person hashes under an old salt, the rows of issues that left scope,
    /// issue keys. The migration that drops the issue key is where a store from such a version arrives.
    /// </summary>
    private static readonly HashSet<string> RebuildFileAfter = ["0007_drop_issue_key.sql"];

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        await connection.ExecuteAsync(Command(
            cancellationToken,
            """
            CREATE TABLE IF NOT EXISTS schema_migration (name TEXT PRIMARY KEY) STRICT;
            CREATE TABLE IF NOT EXISTS derived_object (name TEXT PRIMARY KEY, kind TEXT NOT NULL) STRICT;
            """));
        var applied = (await connection.QueryAsync<string>(Command(cancellationToken, "SELECT name FROM schema_migration;"))).ToHashSet(StringComparer.Ordinal);

        var rebuildFile = false;
        foreach (var (name, sql) in Scripts.InFolder("Migrations").Where(script => !applied.Contains(script.Name)))
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await connection.ExecuteAsync(Command(cancellationToken, sql, transaction: transaction));
            await connection.ExecuteAsync(Command(cancellationToken, "INSERT INTO schema_migration (name) VALUES (@name);", new { name }, transaction));
            await transaction.CommitAsync(cancellationToken);
            rebuildFile |= RebuildFileAfter.Contains(name);
        }

        // Once, after such a migration: VACUUM writes the file anew from its live rows, so nothing that was
        // deleted before this version set secure_delete stays in a free page. It cannot run in a transaction.
        if (rebuildFile)
        {
            await connection.ExecuteAsync(Command(cancellationToken, "VACUUM;"));
        }
    }

    public async Task<RawCounts> CountRawAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        return await connection.QuerySingleAsync<RawCounts>(Command(
            cancellationToken,
            "SELECT (SELECT COUNT(*) FROM issue) AS Issues, (SELECT COUNT(*) FROM sprint) AS Sprints, (SELECT COUNT(*) FROM change) AS Changes;"));
    }

    public async Task WriteRawAsync(RawBatch batch, CancellationToken cancellationToken = default)
    {
        var (rows, reached, replaceAll) = (batch.Rows, batch.Reached, batch.ReplacesEverything);
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var hashedWithBefore = await ReadSaltFingerprintAsync(connection, transaction, cancellationToken);

        // A batch added to the stored rows must be hashed with their salt, whoever the caller is: the rows it
        // does not touch keep their hashes, and two salts make one person two. A batch that replaces every
        // row brings its own salt.
        if (!replaceAll)
        {
            IdentityHash.RequireSameSalt(hashedWithBefore, batch.SaltFingerprint);
        }

        // A backfill's batch is everything Jira holds now, so whatever else the raw tables hold has left Jira,
        // or was fetched under settings or a salt that no longer apply (owner decision D4). Inside the
        // transaction, so a failed write leaves the rows that were there. The status table is not cleared:
        // it gives a status ID its name, and stored history can name a status Jira no longer lists.
        if (replaceAll)
        {
            await connection.ExecuteAsync(Command(cancellationToken, "DELETE FROM change; DELETE FROM issue; DELETE FROM sprint;", transaction: transaction));

            // Pull request rows are not Jira's and stay. But a batch that replaces everything may bring another
            // salt, and then no stored hash may be left under the old one: the authors are forgotten here, and
            // the pull request collector, which runs after Jira's in the same command, hashes them again.
            if (hashedWithBefore != batch.SaltFingerprint)
            {
                await connection.ExecuteAsync(Command(cancellationToken, "UPDATE pull_request SET author_hash = NULL WHERE author_hash IS NOT NULL;", transaction: transaction));
            }
        }

        // A backfill with the first-commit evidence turned off (owner decision D128): what the evidence
        // stored of pull requests goes with the issue keys, in the batch's transaction. Every pull request,
        // of every host, also one this backfill's read of the hosts will not write again: one the host no
        // longer lists, or one of a host that is no longer configured. The deleted rows are overwritten
        // (secure_delete), so no key and no SHA stays in the file.
        if (batch.RemovesFirstCommitEvidence)
        {
            await connection.ExecuteAsync(Command(
                cancellationToken,
                """
                DELETE FROM pull_request_issue_key;
                DELETE FROM pull_request_commit;
                DELETE FROM jira_pull_request_link;
                DELETE FROM jira_commit_link;
                DELETE FROM jira_commit_read;
                DELETE FROM jira_link_read;
                DELETE FROM jira_link_source;
                UPDATE pull_request SET commits = 'not read' WHERE commits <> 'not read';
                UPDATE pull_request_host SET issue_keys_read = 0 WHERE issue_keys_read <> 0;
                """,
                transaction: transaction));
        }

        // An issue that is out of scope now may have been stored while it was in scope (owner decision D13).
        // Its rows go in the same transaction as the batch, so the store never holds half of the change.
        // One statement per table, however many issues: the IDs travel as one JSON array.
        // After a replace nothing of such an issue is left to delete.
        var outOfScope = new { issueIds = JsonSerializer.Serialize(replaceAll ? [] : batch.OutOfScopeIssueIds) };
        await connection.ExecuteAsync(Command(cancellationToken, "DELETE FROM change WHERE issue_id IN (SELECT value FROM json_each(@issueIds));", outOfScope, transaction));
        await connection.ExecuteAsync(Command(cancellationToken, "DELETE FROM issue WHERE issue_id IN (SELECT value FROM json_each(@issueIds));", outOfScope, transaction));

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO issue (issue_id, issue_type_id, created, status_id, resolution_id, story_points, assignee_hash, updated, sprint_ids, issue_key)
            VALUES (@issueId, @issueTypeId, @created, @statusId, @resolutionId, @storyPoints, @assigneeHash, @updated, @sprintIds, @issueKey)
            ON CONFLICT (issue_id) DO UPDATE SET
                issue_type_id = excluded.issue_type_id,
                created = excluded.created,
                status_id = excluded.status_id,
                resolution_id = excluded.resolution_id,
                story_points = excluded.story_points,
                assignee_hash = excluded.assignee_hash,
                updated = excluded.updated,
                sprint_ids = excluded.sprint_ids,
                issue_key = excluded.issue_key;
            """,
            ["@issueId", "@issueTypeId", "@created", "@statusId", "@resolutionId", "@storyPoints", "@assigneeHash", "@updated", "@sprintIds", "@issueKey"],
            rows.Issues.Select(issue => new object?[]
            {
                issue.IssueId, issue.IssueTypeId, StoredTime.ToStored(issue.Created), issue.StatusId, issue.ResolutionId,
                issue.StoryPoints, issue.AssigneeHash, StoredTime.ToStored(issue.Updated), issue.SprintIds, issue.IssueKey,
            }),
            cancellationToken);

        // A changelog entry never changes once written, so a repeat is ignored.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO change (history_id, field, issue_id, at, from_value, to_value)
            VALUES (@historyId, @field, @issueId, @at, @from, @to)
            ON CONFLICT (history_id, field) DO NOTHING;
            """,
            ["@historyId", "@field", "@issueId", "@at", "@from", "@to"],
            rows.Changes.Select(change => new object?[] { change.HistoryId, change.Field, change.IssueId, StoredTime.ToStored(change.At), change.From, change.To }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO sprint (sprint_id, board_id, name, state, started, planned_end, completed)
            VALUES (@sprintId, @boardId, @name, @state, @started, @plannedEnd, @completed)
            ON CONFLICT (sprint_id) DO UPDATE SET
                board_id = excluded.board_id,
                name = excluded.name,
                state = excluded.state,
                started = excluded.started,
                planned_end = excluded.planned_end,
                completed = excluded.completed;
            """,
            ["@sprintId", "@boardId", "@name", "@state", "@started", "@plannedEnd", "@completed"],
            rows.Sprints.Select(sprint => new object?[]
            {
                sprint.SprintId, sprint.BoardId, sprint.Name, sprint.State,
                StoredTime.ToStored(sprint.Start), StoredTime.ToStored(sprint.PlannedEnd), StoredTime.ToStored(sprint.Completed),
            }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO status (status_id, name, category)
            VALUES (@statusId, @name, @category)
            ON CONFLICT (status_id) DO UPDATE SET name = excluded.name, category = excluded.category;
            """,
            ["@statusId", "@name", "@category"],
            rows.Statuses.Select(status => new object?[] { status.StatusId, status.Name, status.Category }),
            cancellationToken);

        // What Jira's development links gave is of the issues the store holds. The links of an issue that is
        // gone (deleted, out of scope, or not fetched again by a backfill) go with it. After a backfill
        // every issue is to be asked about again, as a backfill asks for everything: the links read before
        // stay until then, and their rows say that they were read before it, keeping the issue's update
        // time they were read at, so that a read that gives up at the issue, or whose answer Jira refuses, can
        // tell whether it has changed since (owner decisions D154 and D156). A kept row says that it was kept
        // before it, so that the backfill's read still asks about it after the others and does not count its
        // failing again toward three in a row (owner decision D160).
        await connection.ExecuteAsync(Command(
            cancellationToken,
            """
            DELETE FROM jira_pull_request_link WHERE issue_id NOT IN (SELECT issue_id FROM issue);
            DELETE FROM jira_commit_link WHERE issue_id NOT IN (SELECT issue_id FROM issue);
            DELETE FROM jira_commit_read WHERE issue_id NOT IN (SELECT issue_id FROM issue);
            DELETE FROM jira_link_read WHERE issue_id NOT IN (SELECT issue_id FROM issue);
            """,
            transaction: transaction));
        if (replaceAll)
        {
            await connection.ExecuteAsync(Command(
                cancellationToken,
                """
                UPDATE jira_link_read SET state = CASE state WHEN 'kept' THEN 'kept before backfill' ELSE 'read before backfill' END WHERE state IN ('read', 'kept');
                UPDATE jira_commit_read SET state = CASE state WHEN 'kept' THEN 'kept before backfill' ELSE 'read before backfill' END WHERE state IN ('read', 'kept');
                """,
                transaction: transaction));
        }

        // Set, not raised: a batch that reaches less far (a backfill starting over) leaves a watermark that
        // makes the next sync fetch more, which is always safe.
        await connection.ExecuteAsync(Command(
            cancellationToken,
            """
            INSERT INTO watermark (collector, site_url, board_id, project_keys, start_date, history_fields, updated_through)
            VALUES (@Collector, @SiteUrl, @BoardId, @ProjectKeys, @StartDate, @HistoryFields, @UpdatedThrough)
            ON CONFLICT (collector) DO UPDATE SET
                site_url = excluded.site_url,
                board_id = excluded.board_id,
                project_keys = excluded.project_keys,
                start_date = excluded.start_date,
                history_fields = excluded.history_fields,
                updated_through = excluded.updated_through;
            """,
            new
            {
                reached.Collector,
                reached.Scope.SiteUrl,
                reached.Scope.BoardId,
                reached.Scope.ProjectKeys,
                StartDate = reached.Scope.StoredStartDate,
                reached.Scope.HistoryFields,
                UpdatedThrough = StoredTime.ToStored(reached.UpdatedThrough),
            },
            transaction));

        await RecordSaltAsync(connection, transaction, batch.SaltFingerprint, hashedWithBefore, cancellationToken);

        // What the raw tables hold now, identified. Written with the batch, so the digest is never of anything
        // but the stored rows, and whoever asks whether the raw data changed reads one row.
        // Every write reads all raw rows back for this, so its cost grows with the store and not with the
        // batch. That is accepted: the store is one team's board (thousands of rows), a fetch is one batch,
        // and a digest of the whole raw set is what makes "the raw data changed" reliable.
        await RecordDigestAsync(connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task RecordDigestAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var digest = DigestOf(await ReadRawAsync(connection, transaction, cancellationToken));
        await connection.ExecuteAsync(Command(cancellationToken, "DELETE FROM raw_state; INSERT INTO raw_state (digest) VALUES (@digest);", new { digest }, transaction));
    }

    public async Task WritePullRequestsAsync(PullRequestBatch batch, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The batch is added to what the store holds, so its authors must be hashed with the stored people's salt.
        var hashedWithBefore = await ReadSaltFingerprintAsync(connection, transaction, cancellationToken);
        IdentityHash.RequireSameSalt(hashedWithBefore, batch.SaltFingerprint);

        // The host's stored rows were read from another source than the batch's (PullRequestSource): nothing of
        // them is this source's, and a pull request of the same repository name and number would be written
        // over one of them and keep its events and closures. They go, in the batch's transaction, so a write
        // that fails leaves what was there. Only this host's rows: another host's are of another source anyway.
        if (batch.ReplacesHost)
        {
            await connection.ExecuteAsync(Command(
                cancellationToken,
                "DELETE FROM pull_request_past_closure WHERE host = @Host; DELETE FROM pull_request_event WHERE host = @Host; DELETE FROM pull_request_issue_key WHERE host = @Host; DELETE FROM pull_request_commit WHERE host = @Host; DELETE FROM pull_request WHERE host = @Host;",
                new { batch.HostState.Host },
                transaction));
        }

        // pull_request keeps only the closing that stands now. A closing the store holds and the batch's row
        // no longer has (the host lists the pull request as open again, or closed at another time) was
        // nevertheless seen, and the sprints that closed under it are rebuilt from it: it is kept, with this
        // collection's time as the moment by which the pull request was open again. Before the rows are
        // replaced, and for every writer of a batch, so no collector can forget it.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO pull_request_past_closure (host, repository, pr_number, closed, reopened_by)
            SELECT host, repository, pr_number, closed, @reopenedBy FROM pull_request
            WHERE host = @host AND repository = @repository AND pr_number = @number AND closed IS NOT NULL AND closed IS NOT @closed
            ON CONFLICT (host, repository, pr_number, closed) DO NOTHING;
            """,
            ["@host", "@repository", "@number", "@closed", "@reopenedBy"],
            batch.PullRequests.Select(pullRequest => new object?[]
            {
                pullRequest.Host, pullRequest.Repository, pullRequest.Number, StoredTime.ToStored(pullRequest.Closed), StoredTime.ToStored(batch.CollectedAt),
            }),
            cancellationToken);

        // The closings the host itself told of, with the reopening that ended each. One kept just above, or by
        // an earlier write, gets its exact end and keeps the collection time it has; one the store never saw
        // (made and undone between two collections) is added, with this collection as the one that knew of it.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO pull_request_past_closure (host, repository, pr_number, closed, reopened_by, reopened)
            VALUES (@host, @repository, @number, @closed, @reopenedBy, @reopened)
            ON CONFLICT (host, repository, pr_number, closed) DO UPDATE SET reopened = excluded.reopened;
            """,
            ["@host", "@repository", "@number", "@closed", "@reopenedBy", "@reopened"],
            batch.PastClosures.Select(closure => new object?[]
            {
                closure.Host, closure.Repository, closure.Number, StoredTime.ToStored(closure.Closed), StoredTime.ToStored(batch.CollectedAt), StoredTime.ToStored(closure.Reopened),
            }),
            cancellationToken);

        // What a pull request is now replaces what it was: it can be merged, closed or reopened since.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO pull_request (host, repository, pr_number, opened, merged, closed, updated, author_hash, history, commits)
            VALUES (@host, @repository, @number, @opened, @merged, @closed, @updated, @authorHash, @history, @commits)
            ON CONFLICT (host, repository, pr_number) DO UPDATE SET
                opened = excluded.opened,
                merged = excluded.merged,
                closed = excluded.closed,
                updated = excluded.updated,
                author_hash = excluded.author_hash,
                history = excluded.history,
                commits = excluded.commits;
            """,
            ["@host", "@repository", "@number", "@opened", "@merged", "@closed", "@updated", "@authorHash", "@history", "@commits"],
            batch.PullRequests.Select(pullRequest => new object?[]
            {
                pullRequest.Host, pullRequest.Repository, pullRequest.Number, StoredTime.ToStored(pullRequest.Opened),
                StoredTime.ToStored(pullRequest.Merged), StoredTime.ToStored(pullRequest.Closed), StoredTime.ToStored(pullRequest.Updated), pullRequest.AuthorHash,
                pullRequest.History, pullRequest.Commits,
            }),
            cancellationToken);

        // The issue keys found for a pull request and its commits are part of what it is now, and are
        // replaced with it: what the store held of them for a pull request of the batch goes, and what the
        // batch gives comes in its place. So a key no longer found, or a history that could not be read
        // again, leaves no row behind, and a row written while the first-commit evidence is off takes the
        // pull request's keys and commits with it. Pull requests the batch does not write keep theirs.
        foreach (var table in new[] { "pull_request_issue_key", "pull_request_commit" })
        {
            await ExecuteForEachRowAsync(
                connection,
                transaction,
                $"DELETE FROM {table} WHERE host = @host AND repository = @repository AND pr_number = @number;",
                ["@host", "@repository", "@number"],
                batch.PullRequests.Select(pullRequest => new object?[] { pullRequest.Host, pullRequest.Repository, pullRequest.Number }),
                cancellationToken);
        }

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO pull_request_issue_key (host, repository, pr_number, route, issue_key) VALUES (@host, @repository, @number, @route, @issueKey);",
            ["@host", "@repository", "@number", "@route", "@issueKey"],
            batch.IssueKeys.Select(found => new object?[] { found.Host, found.Repository, found.Number, found.Route, found.IssueKey }),
            cancellationToken);

        // A host lists a commit once; one given twice, as can happen when the list changes while it is read, is one.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO pull_request_commit (host, repository, pr_number, sha, authored) VALUES (@host, @repository, @number, @sha, @authored)
            ON CONFLICT (host, repository, pr_number, sha) DO NOTHING;
            """,
            ["@host", "@repository", "@number", "@sha", "@authored"],
            batch.Commits.Select(commit => new object?[] { commit.Host, commit.Repository, commit.Number, commit.Sha, StoredTime.ToStored(commit.Authored) }),
            cancellationToken);

        // An event is stored as it was first classified and is not classified again (RawPullRequestEvent): the
        // store keeps nothing of who acted, so a later answer could only be judged by a later roster.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO pull_request_event (host, repository, pr_number, kind, event_id, outcome, actor, at)
            VALUES (@host, @repository, @number, @kind, @eventId, @outcome, @actor, @at)
            ON CONFLICT (host, repository, pr_number, kind, event_id) DO NOTHING;
            """,
            ["@host", "@repository", "@number", "@kind", "@eventId", "@outcome", "@actor", "@at"],
            batch.Events.Select(happened => new object?[]
            {
                happened.Host, happened.Repository, happened.Number, happened.Kind, happened.EventId, happened.Outcome, happened.Actor, StoredTime.ToStored(happened.At),
            }),
            cancellationToken);

        await connection.ExecuteAsync(Command(
            cancellationToken,
            """
            INSERT INTO pull_request_host (host, state, roster, collect_from, repositories, source, issue_keys_read) VALUES (@Host, @State, @Roster, @CollectFrom, @Repositories, @Source, @IssueKeysRead)
            ON CONFLICT (host) DO UPDATE SET state = excluded.state, roster = excluded.roster, collect_from = excluded.collect_from, repositories = excluded.repositories, source = excluded.source, issue_keys_read = excluded.issue_keys_read;
            """,
            new
            {
                batch.HostState.Host,
                batch.HostState.State,
                batch.HostState.Roster,
                CollectFrom = StoredTime.ToStored(batch.HostState.CollectFrom),
                Repositories = batch.HostState.Repositories is { } repositories ? JsonSerializer.Serialize(repositories) : null,
                batch.HostState.Source,
                IssueKeysRead = batch.HostState.IssueKeysRead ? 1L : 0L,
            },
            transaction));

        await RecordSaltAsync(connection, transaction, batch.SaltFingerprint, hashedWithBefore, cancellationToken);
        await RecordDigestAsync(connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task WriteDevelopmentLinksAsync(DevelopmentLinkBatch batch, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The stored links were matched against another scope than the batch's (PullRequestAddresses.Scope):
        // none of them says anything under this one, so they all go, in the batch's transaction.
        if (batch.ReplacesScope)
        {
            await connection.ExecuteAsync(Command(cancellationToken, "DELETE FROM jira_pull_request_link; DELETE FROM jira_commit_link; DELETE FROM jira_link_read; DELETE FROM jira_commit_read;", transaction: transaction));
        }

        // An issue's links are what Jira lists for it now: what the store held of an issue of the batch goes,
        // and what the batch gives comes in its place. An issue whose read failed is left with none. The
        // pull requests and the commits are two reads (owner decision D142): each replaces its own rows of
        // the issues it asked about, and leaves the other's alone.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "DELETE FROM jira_pull_request_link WHERE issue_id = @issueId;",
            ["@issueId"],
            batch.Issues.Select(issue => new object?[] { issue.IssueId }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "DELETE FROM jira_commit_link WHERE issue_id = @issueId;",
            ["@issueId"],
            batch.CommitReads.Select(issue => new object?[] { issue.IssueId }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO jira_commit_read (issue_id, state, issue_updated, attempt) VALUES (@issueId, @state, @issueUpdated, @attempt)
            ON CONFLICT (issue_id) DO UPDATE SET state = excluded.state, issue_updated = excluded.issue_updated, attempt = excluded.attempt;
            """,
            ["@issueId", "@state", "@issueUpdated", "@attempt"],
            batch.CommitReads.Select(issue => new object?[] { issue.IssueId, issue.State, StoredTime.ToStored(issue.IssueUpdated), issue.Attempt }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO jira_link_read (issue_id, state, issue_updated, outside_scope, attempt) VALUES (@issueId, @state, @issueUpdated, @outsideScope, @attempt)
            ON CONFLICT (issue_id) DO UPDATE SET state = excluded.state, issue_updated = excluded.issue_updated, outside_scope = excluded.outside_scope, attempt = excluded.attempt;
            """,
            ["@issueId", "@state", "@issueUpdated", "@outsideScope", "@attempt"],
            batch.Issues.Select(issue => new object?[] { issue.IssueId, issue.State, StoredTime.ToStored(issue.IssueUpdated), issue.PullRequestOutsideScope ? 1L : 0L, issue.Attempt }),
            cancellationToken);

        // Jira can list one pull request twice for an issue, under two connected tools: it is one link.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO jira_pull_request_link (issue_id, host, repository, pr_number) VALUES (@issueId, @host, @repository, @number)
            ON CONFLICT (issue_id, host, repository, pr_number) DO NOTHING;
            """,
            ["@issueId", "@host", "@repository", "@number"],
            batch.PullRequestLinks.Select(link => new object?[] { link.IssueId, link.Host, link.Repository, link.Number }),
            cancellationToken);

        // Jira can list one commit twice for an issue, in two repositories or under two connected tools: it is one commit.
        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO jira_commit_link (issue_id, sha) VALUES (@issueId, @sha)
            ON CONFLICT (issue_id, sha) DO NOTHING;
            """,
            ["@issueId", "@sha"],
            batch.CommitLinks.Select(link => new object?[] { link.IssueId, link.Sha }),
            cancellationToken);

        await connection.ExecuteAsync(Command(
            cancellationToken,
            "DELETE FROM jira_link_source; INSERT INTO jira_link_source (state, scope, commits) VALUES (@State, @Scope, @Commits);",
            new { batch.Source.State, batch.Source.Scope, batch.Source.Commits },
            transaction));

        await RecordDigestAsync(connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<string?> ReadSaltFingerprintAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        return await ReadSaltFingerprintAsync(connection, transaction: null, cancellationToken);
    }

    /// <summary>What a store that holds people says when it does not record which salt hashed them. No fingerprint equals it.</summary>
    private const string UnknownSalt = "unknown";

    private static async Task<string?> ReadSaltFingerprintAsync(DbConnection connection, DbTransaction? transaction, CancellationToken cancellationToken) =>
        await connection.QuerySingleOrDefaultAsync<string?>(Command(cancellationToken, "SELECT salt_fingerprint FROM person_hashing;", transaction: transaction))
        ?? (await connection.ExecuteScalarAsync<long>(Command(cancellationToken, HoldsHashedPeopleSql, transaction: transaction)) > 0 ? UnknownSalt : null);

    /// <summary>Whether any raw row holds a person's hash: an issue's assignee or a pull request's author. The one place that lists where hashes are kept.</summary>
    private const string HoldsHashedPeopleSql =
        "SELECT EXISTS (SELECT 1 FROM issue WHERE assignee_hash IS NOT NULL) OR EXISTS (SELECT 1 FROM pull_request WHERE author_hash IS NOT NULL);";

    /// <summary>
    /// Records the salt a batch was hashed with, after the batch's rows are written. A batch under another
    /// salt than the store's people were hashed with comes only from a backfill, which replaces every issue
    /// (<see cref="RawBatch.ReplacesEverything"/>), so no row is left with a hash of the old salt. A batch that is added
    /// under another salt was refused before anything was written.
    /// </summary>
    private static async Task RecordSaltAsync(DbConnection connection, DbTransaction transaction, string fingerprint, string? hashedWithBefore, CancellationToken cancellationToken)
    {
        if (fingerprint == hashedWithBefore)
        {
            return;
        }

        await connection.ExecuteAsync(Command(cancellationToken, "DELETE FROM person_hashing;", transaction: transaction));
        await connection.ExecuteAsync(Command(cancellationToken, "INSERT INTO person_hashing (salt_fingerprint) VALUES (@fingerprint);", new { fingerprint }, transaction));
    }

    public async Task<Watermark?> ReadWatermarkAsync(string collector, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<WatermarkRow>(Command(
            cancellationToken,
            "SELECT site_url, board_id, project_keys, start_date, history_fields, updated_through FROM watermark WHERE collector = @collector;",
            new { collector }));
        return row is null
            ? null
            : new Watermark(
                collector,
                new CollectionScope(
                    row.SiteUrl,
                    row.BoardId,
                    row.ProjectKeys,
                    row.StartDate is null ? null : DateOnly.ParseExact(row.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    row.HistoryFields),
                StoredTime.FromStoredOrNull(row.UpdatedThrough));
    }

    public async Task<string?> ReadRawDigestAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<string?>(Command(cancellationToken, "SELECT digest FROM raw_state;"));
    }

    /// <summary>
    /// Identifies raw data by its content: equal raw data gives an equal digest, whenever and however often
    /// it was written. It covers every field of every raw row, so a field added to the raw records is covered
    /// without a change here. The rows must be in the store's fixed reading order.
    /// </summary>
    private static string DigestOf(RawData raw) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(raw)));

    public async Task<RawData> ReadRawAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        return await ReadRawAsync(connection, transaction: null, cancellationToken);
    }

    private static async Task<RawData> ReadRawAsync(DbConnection connection, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        var issues = await connection.QueryAsync<IssueRow>(Command(cancellationToken, "SELECT * FROM issue ORDER BY issue_id;", transaction: transaction));
        var changes = await connection.QueryAsync<ChangeRow>(Command(cancellationToken, "SELECT * FROM change ORDER BY issue_id, at, history_id;", transaction: transaction));
        var sprints = await connection.QueryAsync<SprintRow>(Command(cancellationToken, "SELECT * FROM sprint ORDER BY sprint_id;", transaction: transaction));
        var statuses = await connection.QueryAsync<StatusRow>(Command(cancellationToken, "SELECT * FROM status ORDER BY status_id;", transaction: transaction));
        var pullRequests = await connection.QueryAsync<PullRequestRow>(Command(cancellationToken, "SELECT * FROM pull_request ORDER BY host, repository, pr_number;", transaction: transaction));
        var pullRequestEvents = await connection.QueryAsync<PullRequestEventRow>(Command(cancellationToken, "SELECT * FROM pull_request_event ORDER BY host, repository, pr_number, kind, event_id;", transaction: transaction));
        var pullRequestPastClosures = await connection.QueryAsync<PullRequestPastClosureRow>(Command(cancellationToken, "SELECT * FROM pull_request_past_closure ORDER BY host, repository, pr_number, closed;", transaction: transaction));
        var pullRequestHosts = await ReadPullRequestHostsAsync(connection, transaction, cancellationToken);
        var pullRequestIssueKeys = await connection.QueryAsync<PullRequestIssueKeyRow>(Command(cancellationToken, "SELECT * FROM pull_request_issue_key ORDER BY host, repository, pr_number, route, issue_key;", transaction: transaction));
        var pullRequestCommits = await connection.QueryAsync<PullRequestCommitRow>(Command(cancellationToken, "SELECT * FROM pull_request_commit ORDER BY host, repository, pr_number, sha;", transaction: transaction));
        var issueLinkReads = await connection.QueryAsync<IssueLinkReadRow>(Command(cancellationToken, "SELECT * FROM jira_link_read ORDER BY issue_id;", transaction: transaction));
        var pullRequestLinks = await connection.QueryAsync<PullRequestLinkRow>(Command(cancellationToken, "SELECT * FROM jira_pull_request_link ORDER BY issue_id, host, repository, pr_number;", transaction: transaction));
        var issueCommitReads = await connection.QueryAsync<IssueCommitReadRow>(Command(cancellationToken, "SELECT * FROM jira_commit_read ORDER BY issue_id;", transaction: transaction));
        var commitLinks = await connection.QueryAsync<CommitLinkRow>(Command(cancellationToken, "SELECT * FROM jira_commit_link ORDER BY issue_id, sha;", transaction: transaction));
        var developmentLinkSource = await connection.QuerySingleOrDefaultAsync<DevelopmentLinkSourceRow>(Command(cancellationToken, "SELECT * FROM jira_link_source;", transaction: transaction));

        return new RawData(
            [.. issues.Select(row => new RawIssue
            {
                IssueId = row.IssueId,
                IssueTypeId = row.IssueTypeId,
                Created = StoredTime.FromStored(row.Created),
                StatusId = row.StatusId,
                ResolutionId = row.ResolutionId,
                StoryPoints = row.StoryPoints,
                AssigneeHash = row.AssigneeHash,
                Updated = StoredTime.FromStored(row.Updated),
                SprintIds = row.SprintIds,
                IssueKey = row.IssueKey,
            })],
            [.. changes.Select(row => new RawChange(row.HistoryId, row.IssueId, StoredTime.FromStored(row.At), row.Field, row.FromValue, row.ToValue))],
            [.. sprints.Select(row => new RawSprint(row.SprintId, row.BoardId, row.Name, row.State, StoredTime.FromStoredOrNull(row.Started), StoredTime.FromStoredOrNull(row.PlannedEnd), StoredTime.FromStoredOrNull(row.Completed)))],
            [.. statuses.Select(row => new RawStatus(row.StatusId, row.Name, row.Category))])
        {
            PullRequests = [.. pullRequests.Select(row => new RawPullRequest
            {
                Host = row.Host,
                Repository = row.Repository,
                Number = row.PrNumber,
                Opened = StoredTime.FromStored(row.Opened),
                Merged = StoredTime.FromStoredOrNull(row.Merged),
                Closed = StoredTime.FromStoredOrNull(row.Closed),
                Updated = StoredTime.FromStoredOrNull(row.Updated),
                AuthorHash = row.AuthorHash,
                History = row.History,
                Commits = row.Commits,
            })],
            PullRequestEvents = [.. pullRequestEvents.Select(row => new RawPullRequestEvent
            {
                Host = row.Host,
                Repository = row.Repository,
                Number = row.PrNumber,
                Kind = row.Kind,
                EventId = row.EventId,
                Outcome = row.Outcome,
                Actor = row.Actor,
                At = StoredTime.FromStored(row.At),
            })],
            PullRequestPastClosures = [.. pullRequestPastClosures.Select(row => new RawPullRequestPastClosure(row.Host, row.Repository, row.PrNumber, StoredTime.FromStored(row.Closed), StoredTime.FromStored(row.ReopenedBy))
            {
                Reopened = row.Reopened is { } reopened ? StoredTime.FromStored(reopened) : null,
            })],
            PullRequestHosts = pullRequestHosts,
            PullRequestIssueKeys = [.. pullRequestIssueKeys.Select(row => new RawPullRequestIssueKey(row.Host, row.Repository, row.PrNumber, row.Route, row.IssueKey))],
            PullRequestCommits = [.. pullRequestCommits.Select(row => new RawPullRequestCommit(row.Host, row.Repository, row.PrNumber, row.Sha, StoredTime.FromStoredOrNull(row.Authored)))],
            IssueLinkReads = [.. issueLinkReads.Select(row => new RawIssueLinkRead(row.IssueId, row.State, StoredTime.FromStoredOrNull(row.IssueUpdated), row.OutsideScope != 0) { Attempt = row.Attempt })],
            PullRequestLinks = [.. pullRequestLinks.Select(row => new RawPullRequestLink(row.IssueId, row.Host, row.Repository, row.PrNumber))],
            IssueCommitReads = [.. issueCommitReads.Select(row => new RawIssueCommitRead(row.IssueId, row.State, StoredTime.FromStoredOrNull(row.IssueUpdated)) { Attempt = row.Attempt })],
            CommitLinks = [.. commitLinks.Select(row => new RawCommitLink(row.IssueId, row.Sha))],
            DevelopmentLinkSource = developmentLinkSource is null ? null : new RawDevelopmentLinkSource(developmentLinkSource.State, developmentLinkSource.Scope) { Commits = developmentLinkSource.Commits },
        };
    }

    public async Task<IReadOnlyList<RawPullRequestHost>> ReadPullRequestHostsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        return await ReadPullRequestHostsAsync(connection, transaction: null, cancellationToken);
    }

    private static async Task<IReadOnlyList<RawPullRequestHost>> ReadPullRequestHostsAsync(DbConnection connection, DbTransaction? transaction, CancellationToken cancellationToken) =>
    [
        .. (await connection.QueryAsync<PullRequestHostRow>(Command(cancellationToken, "SELECT * FROM pull_request_host ORDER BY host;", transaction: transaction)))
            .Select(row => new RawPullRequestHost(row.Host, row.State, row.Roster)
            {
                CollectFrom = StoredTime.FromStoredOrNull(row.CollectFrom),
                Repositories = row.Repositories is null ? null : JsonSerializer.Deserialize<string[]>(row.Repositories),
                Source = row.Source,
                IssueKeysRead = row.IssueKeysRead != 0,
            }),
    ];

    public async Task ReplaceDerivedAsync(DerivedData derived, DerivedSource source, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Drop what the previous rebuild created, and only that: a table or view the owner made by hand is
        // not the tool's to drop, and one whose script has since been removed must not linger.
        // Views go first, because they read the derived tables.
        var previous = await connection.QueryAsync<(string Name, string Kind)>(Command(cancellationToken, "SELECT name, kind FROM derived_object ORDER BY kind = 'view' DESC, kind = 'internal view' DESC, name;", transaction: transaction));
        foreach (var (name, kind) in previous)
        {
            await connection.ExecuteAsync(Command(cancellationToken, $"DROP {(kind == "table" ? "TABLE" : "VIEW")} IF EXISTS {Quoted(name)};", transaction: transaction));
        }

        await connection.ExecuteAsync(Command(cancellationToken, "DELETE FROM derived_object;", transaction: transaction));
        var before = (await connection.QueryAsync<string>(Command(cancellationToken, AllTablesAndViews, transaction: transaction))).ToHashSet(StringComparer.Ordinal);

        // The order of the scripts, stated here once. Every Derived script runs before the tables are filled,
        // and every Views script after: that much is fixed, because what a Derived script creates is internal
        // and what a Views script creates is a metric view (below). Within a folder the scripts run in the order
        // of their names, and that order means nothing: a script only creates, and SQLite looks up the tables
        // and views a view names when the view is read, not when it is created. So a view may read one that a
        // later script creates, in its own folder (duration_figures reads duration_sample, which reads
        // time_in_status_issue) or in the other (duration_sample reads the metric view baseline_sprint).
        // Nothing is read through a view until the transaction has created them all.
        foreach (var (_, sql) in Scripts.InFolder("Derived"))
        {
            await connection.ExecuteAsync(Command(cancellationToken, sql, transaction: transaction));
        }

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO sprint_window (sprint_id, started, ended) VALUES (@sprintId, @started, @ended);",
            ["@sprintId", "@started", "@ended"],
            derived.SprintWindows.Select(window => new object?[] { window.SprintId, StoredTime.ToStored(window.Start), StoredTime.ToStored(window.End) }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO status_interval (issue_id, status_id, started, ended) VALUES (@issueId, @statusId, @started, @ended);",
            ["@issueId", "@statusId", "@started", "@ended"],
            derived.StatusIntervals.Select(interval => new object?[] { interval.IssueId, interval.StatusId, StoredTime.ToStored(interval.Start), StoredTime.ToStored(interval.End) }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO issue_cycle (issue_id, cycle_start, cycle_end, calendar_days, business_days, point_bucket, delivered, delivery_sprint_id, reopen_count, starts_with_brief_visit)
            VALUES (@issueId, @cycleStart, @cycleEnd, @calendarDays, @businessDays, @pointBucket, @delivered, @deliverySprintId, @reopenCount, @startsWithBriefVisit);
            """,
            ["@issueId", "@cycleStart", "@cycleEnd", "@calendarDays", "@businessDays", "@pointBucket", "@delivered", "@deliverySprintId", "@reopenCount", "@startsWithBriefVisit"],
            derived.IssueCycles.Select(cycle => new object?[]
            {
                cycle.IssueId, StoredTime.ToStored(cycle.Cycle?.Start), StoredTime.ToStored(cycle.CycleEnd), cycle.Cycle?.CalendarDays, cycle.Cycle?.BusinessDays,
                cycle.PointBucket, cycle.Delivered ? 1L : 0L, cycle.DeliverySprintId, (long)cycle.ReopenCount, cycle.StartsWithBriefVisit ? 1L : 0L,
            }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO membership_interval (issue_id, sprint_id, started, ended) VALUES (@issueId, @sprintId, @started, @ended);",
            ["@issueId", "@sprintId", "@started", "@ended"],
            derived.MembershipIntervals.Select(interval => new object?[] { interval.IssueId, interval.SprintId, StoredTime.ToStored(interval.Start), StoredTime.ToStored(interval.End) }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO sprint_status_time (issue_id, sprint_id, status_id, calendar_seconds, business_seconds, business_days, measured_business_days)
            VALUES (@issueId, @sprintId, @statusId, @calendarSeconds, @businessSeconds, @businessDays, @measuredBusinessDays);
            """,
            ["@issueId", "@sprintId", "@statusId", "@calendarSeconds", "@businessSeconds", "@businessDays", "@measuredBusinessDays"],
            derived.SprintStatusTimes.Select(time => new object?[] { time.IssueId, time.SprintId, time.StatusId, time.CalendarTime.TotalSeconds, time.BusinessTime.TotalSeconds, time.BusinessDays, time.MeasuredBusinessDays }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO board_status (status_id, position, is_done, is_work) VALUES (@statusId, @position, @isDone, @isWork);",
            ["@statusId", "@position", "@isDone", "@isWork"],
            derived.BoardStatuses.Select(status => new object?[] { status.StatusId, (long)status.Position, status.IsDone ? 1L : 0L, status.IsWork ? 1L : 0L }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO run (as_of, raw_digest, time_zone, holidays, baseline_sprint_ids, status_roles, abandoned_resolution_ids, brief_visit_thresholds, brief_visit_treatment, pull_request_repositories, first_commit_evidence, objects_version)
            VALUES (@asOf, @rawDigest, @timeZone, @holidays, @baselineSprintIds, @statusRoles, @abandonedResolutionIds, @briefVisitThresholds, @briefVisitTreatment, @pullRequestRepositories, @firstCommitEvidence, @objectsVersion);
            """,
            ["@asOf", "@rawDigest", "@timeZone", "@holidays", "@baselineSprintIds", "@statusRoles", "@abandonedResolutionIds", "@briefVisitThresholds", "@briefVisitTreatment", "@pullRequestRepositories", "@firstCommitEvidence", "@objectsVersion"],
            [[
                StoredTime.ToStored(derived.AsOf), source.RawDigest, source.TimeZone, source.Holidays, source.BaselineSprintIds, source.StatusRoles, source.AbandonedResolutionIds,
                source.BriefVisitThresholds, source.BriefVisitTreatment, source.PullRequestRepositories, source.FirstCommitEvidence, DerivedObjectsVersion,
            ]],
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO pr_wait (host, repository, pr_number, measure, opened, ended, elapsed_days, business_days, sprint_id)
            VALUES (@host, @repository, @number, @measure, @opened, @ended, @elapsedDays, @businessDays, @sprintId);
            """,
            ["@host", "@repository", "@number", "@measure", "@opened", "@ended", "@elapsedDays", "@businessDays", "@sprintId"],
            derived.PullRequestWaits.Select(wait => new object?[]
            {
                wait.Host, wait.Repository, wait.Number, wait.Measure, StoredTime.ToStored(wait.Opened), StoredTime.ToStored(wait.Ended),
                wait.ElapsedDays, wait.BusinessDays, wait.SprintId,
            }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO pr_measure (measure, position) VALUES (@measure, @position);",
            ["@measure", "@position"],
            derived.PullRequestMeasures.Select((measure, index) => new object?[] { measure, (long)index + 1 }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO pr_without_review (sprint_id, host, repository, pr_number, state, activity) VALUES (@sprintId, @host, @repository, @number, @state, @activity);",
            ["@sprintId", "@host", "@repository", "@number", "@state", "@activity"],
            derived.PullRequestsWithoutReview.Select(row => new object?[] { row.SprintId, row.Host, row.Repository, row.Number, row.State, row.Activity }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO pr_host_coverage (host, position, measure, coverage, collect_from) VALUES (@host, @position, @measure, @coverage, @collectFrom);",
            ["@host", "@position", "@measure", "@coverage", "@collectFrom"],
            derived.PullRequestCoverage.Select(coverage => new object?[] { coverage.Host, coverage.Position, coverage.Measure, coverage.Coverage, StoredTime.ToStored(coverage.CollectFrom) }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO first_commit_issue (issue_id, first_work_entry, attributed_pr_count, opened_by_delivery_pr_count, first_commit, reason, commit_predates_creation, commit_after_delivery, work_observed_by, offset_days,
                                            linked_commit_count, candidate_pr_count, corroborating_pr_count, candidate_lookup, candidate_search_whole, links_not_held, commits_not_held, links_kept, commits_kept)
            VALUES (@issueId, @firstWorkEntry, @attributed, @openedByDelivery, @firstCommit, @reason, @commitPredatesCreation, @commitAfterDelivery, @workObservedBy, @offsetDays,
                    @linkedCommits, @candidates, @corroborating, @candidateLookup, @candidateSearchWhole, @linksNotHeld, @commitsNotHeld, @linksKept, @commitsKept);
            """,
            [
                "@issueId", "@firstWorkEntry", "@attributed", "@openedByDelivery", "@firstCommit", "@reason", "@commitPredatesCreation", "@commitAfterDelivery", "@workObservedBy", "@offsetDays",
                "@linkedCommits", "@candidates", "@corroborating", "@candidateLookup", "@candidateSearchWhole", "@linksNotHeld", "@commitsNotHeld", "@linksKept", "@commitsKept",
            ],
            derived.FirstCommitIssues.Select(issue => new object?[]
            {
                issue.IssueId, StoredTime.ToStored(issue.FirstWorkEntry), (long)issue.AttributedPullRequests, (long)issue.OpenedByDelivery, StoredTime.ToStored(issue.FirstCommit),
                issue.Reason, issue.CommitPredatesCreation ? 1L : 0L, issue.CommitAfterDelivery ? 1L : 0L, StoredTime.ToStored(issue.WorkObservedBy), issue.OffsetDays,
                (long)issue.LinkedCommits, (long)issue.CandidatePullRequests, (long)issue.CorroboratingPullRequests, issue.CandidateLookup, issue.CandidateSearchWhole ? 1L : 0L,
                issue.LinksNotHeld ? 1L : 0L, issue.CommitsNotHeld ? 1L : 0L, issue.LinksKept ? 1L : 0L, issue.CommitsKept ? 1L : 0L,
            }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO first_commit_issue_route (issue_id, route) VALUES (@issueId, @route);",
            ["@issueId", "@route"],
            derived.FirstCommitIssueRoutes.Select(route => new object?[] { route.IssueId, route.Route }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO first_commit_candidate (issue_id, host, repository, pr_number, attributed) VALUES (@issueId, @host, @repository, @number, @attributed);",
            ["@issueId", "@host", "@repository", "@number", "@attributed"],
            derived.FirstCommitCandidates.Select(candidate => new object?[] { candidate.IssueId, candidate.Host, candidate.Repository, candidate.Number, candidate.Attributed ? 1L : 0L }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            """
            INSERT INTO first_commit_pr (host, repository, pr_number, issue_id, opened, opened_after_delivery, commits, earliest_commit, selected, key_in_branch, key_in_title, jira_link)
            VALUES (@host, @repository, @number, @issueId, @opened, @openedAfterDelivery, @commits, @earliestCommit, @selected, @keyInBranch, @keyInTitle, @jiraLink);
            """,
            ["@host", "@repository", "@number", "@issueId", "@opened", "@openedAfterDelivery", "@commits", "@earliestCommit", "@selected", "@keyInBranch", "@keyInTitle", "@jiraLink"],
            derived.FirstCommitPullRequests.Select(pullRequest => new object?[]
            {
                pullRequest.Host, pullRequest.Repository, pullRequest.Number, pullRequest.IssueId, StoredTime.ToStored(pullRequest.Opened), pullRequest.OpenedAfterDelivery ? 1L : 0L,
                pullRequest.Commits, StoredTime.ToStored(pullRequest.EarliestCommit), pullRequest.Selected ? 1L : 0L,
                pullRequest.Routes.KeyInBranch ? 1L : 0L, pullRequest.Routes.KeyInTitle ? 1L : 0L, pullRequest.Routes.JiraLink ? 1L : 0L,
            }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO first_commit_source (source, position, state, collect_from) VALUES (@source, @position, @state, @collectFrom);",
            ["@source", "@position", "@state", "@collectFrom"],
            derived.FirstCommitSources.Select(source => new object?[] { source.Source, source.Position, source.State, StoredTime.ToStored(source.CollectFrom) }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO brief_visit (issue_id, sprint_id, status_id) VALUES (@issueId, @sprintId, @statusId);",
            ["@issueId", "@sprintId", "@statusId"],
            derived.BriefVisits.Select(visit => new object?[] { visit.IssueId, visit.SprintId, visit.StatusId }),
            cancellationToken);

        await ExecuteForEachRowAsync(
            connection,
            transaction,
            "INSERT INTO anomaly (issue_id, message) VALUES (@issueId, @message);",
            ["@issueId", "@message"],
            derived.Anomalies.Select(anomaly => new object?[] { anomaly.IssueId, anomaly.Message }),
            cancellationToken);

        // A view a Derived script creates is internal: the metric views read it, and nothing else may. Only
        // what the Views scripts create is a metric view.
        var internalViews = (await connection.QueryAsync<string>(Command(cancellationToken, "SELECT name FROM sqlite_master WHERE type = 'view' AND name NOT IN @before;", new { before }, transaction))).AsList();
        foreach (var (_, sql) in Scripts.InFolder("Views"))
        {
            await connection.ExecuteAsync(Command(cancellationToken, sql, transaction: transaction));
        }

        // Whatever the scripts created is the tool's, and is what the next rebuild drops.
        await connection.ExecuteAsync(Command(
            cancellationToken,
            "INSERT INTO derived_object (name, kind) SELECT name, CASE WHEN name IN @internalViews THEN 'internal view' ELSE type END FROM sqlite_master WHERE type IN ('table', 'view') AND name NOT IN @before;",
            new { before, internalViews },
            transaction));

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<DerivedSource?> ReadDerivedSourceAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);

        // The table is itself derived: before the first rebuild it does not exist.
        if (!await connection.ExecuteScalarAsync<bool>(Command(cancellationToken, "SELECT EXISTS (SELECT 1 FROM derived_object WHERE name = 'run');")))
        {
            return null;
        }

        // Another version's table can lack a column read here, so its version is asked first.
        await RequireDerivedByThisVersionAsync(connection, cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<DerivedSource?>(Command(
            cancellationToken,
            "SELECT raw_digest, time_zone, holidays, baseline_sprint_ids, status_roles, abandoned_resolution_ids, brief_visit_thresholds, brief_visit_treatment, pull_request_repositories, first_commit_evidence FROM run;"));
    }

    /// <summary>
    /// Stops when the derived tables and metric views were created by other scripts than this version's.
    /// Their columns and rules are then not the ones this version reads and relies on. Deriving again repairs it.
    /// </summary>
    private static async Task RequireDerivedByThisVersionAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        // Derived data from before the version was recorded has no such column.
        var recordsVersion = await connection.ExecuteScalarAsync<bool>(Command(cancellationToken, "SELECT EXISTS (SELECT 1 FROM pragma_table_info('run') WHERE name = 'objects_version');"));
        var version = recordsVersion ? await connection.QuerySingleOrDefaultAsync<string?>(Command(cancellationToken, "SELECT objects_version FROM run;")) : null;
        if (version != DerivedObjectsVersion)
        {
            throw new DeriveFirstException("The derived data in the store was built by another version of this tool.");
        }
    }

    public async Task<IReadOnlySet<(string IssueId, string Message)>> ReadAnomaliesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_connectionString, cancellationToken);

        // Before the first rebuild there is no anomaly table, and so no anomaly the store has seen.
        if (!await connection.ExecuteScalarAsync<bool>(Command(cancellationToken, "SELECT EXISTS (SELECT 1 FROM derived_object WHERE name = 'anomaly');")))
        {
            return new HashSet<(string, string)>();
        }

        return (await connection.QueryAsync<(string, string)>(Command(cancellationToken, "SELECT issue_id, message FROM anomaly;"))).ToHashSet();
    }

    public async Task<IReadOnlyList<T>> QueryViewsAsync<T>(string sql, object? parameters = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_readOnlyConnectionString, cancellationToken);
        var views = await LimitToMetricViewsAsync(connection, sql, cancellationToken);
        try
        {
            return (await connection.QueryAsync<T>(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken))).AsList();
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == raw.SQLITE_AUTH)
        {
            throw NotAMetricView(views, exception);
        }
    }

    public async Task<ViewRows> QueryViewRowsAsync(string sql, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(_readOnlyConnectionString, cancellationToken);
        var views = await LimitToMetricViewsAsync(connection, sql, cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using var reader = await ExecuteWithoutParametersAsync(command, cancellationToken);
            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
            var rows = new List<IReadOnlyList<object?>>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var values = new object?[reader.FieldCount];
                reader.GetValues(values!);
                rows.Add([.. values.Select(value => value is DBNull ? null : value)]);
            }

            // Whatever follows the first statement is prepared here, so the guard refuses it before a row is
            // given back; and a second result would have no place in the answer.
            if (await reader.NextResultAsync(cancellationToken))
            {
                throw new UserFacingException("The SQL holds more than one statement. Give one query at a time.");
            }

            return new ViewRows(columns, rows);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == raw.SQLITE_AUTH)
        {
            throw NotAMetricView(views, exception);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == raw.SQLITE_ERROR)
        {
            // A fault in the SQL itself. SQLite's message names what it could not read, never a row's data.
            throw new UserFacingException($"The query could not be run: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Runs the owner's SQL, which is given no parameter values. SQL that holds a parameter (<c>@id</c>,
    /// <c>$id</c>, <c>:id</c>) is refused by the provider before it runs; that is said plainly here.
    /// </summary>
    private static async Task<DbDataReader> ExecuteWithoutParametersAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        try
        {
            return await command.ExecuteReaderAsync(cancellationToken);
        }
        catch (InvalidOperationException exception) when (exception.InnerException is null)
        {
            throw new UserFacingException(
                "The query could not be run: the SQL holds a parameter (a name after @, $ or :), and a query is given no values for one. Write the value into the SQL.",
                exception);
        }
    }

    /// <summary>
    /// Prepares a connection for a query over the metric views. The query will run against copies of the
    /// metric views' rows in the connection's temporary schema, and from here on the connection may read
    /// nothing else. So a query sees only what the metric views give, which is no person hash and no issue
    /// ID (ADR-0009), whatever SQL it is given. An unqualified view name finds the copy first.
    /// Returns the names of the metric views.
    /// </summary>
    private static async Task<HashSet<string>> LimitToMetricViewsAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        var views = await CopyMetricViewsAsync(connection, sql, cancellationToken);
        var rc = raw.sqlite3_set_authorizer(connection.Handle, MetricViewsOnly, views);
        if (rc != raw.SQLITE_OK)
        {
            throw new InvalidOperationException($"SQLite did not accept the guard that limits a query to the metric views (result code {rc}), so the query was not run.");
        }

        return views;
    }

    private static InvalidOperationException NotAMetricView(HashSet<string> views, SqliteException exception) =>
        new($"This query reads only the metric views ({string.Join(", ", views.Order(StringComparer.Ordinal))}), and it asked for something else: {exception.Message}", exception);

    /// <summary>
    /// The compiled code that computes derived rows: the rules in Telltale.Core and this store, which writes them.
    /// The SDK builds deterministically, so a module's ID is a digest of what was compiled: it changes with any
    /// change to the code, and can change with a comment or a moved line, which shift the debug information.
    /// </summary>
    internal static readonly IReadOnlyList<Guid> DerivingCode =
        [typeof(Telltale.Core.Derive.Derivation).Module.ModuleVersionId, typeof(SqliteStore).Module.ModuleVersionId];

    /// <summary>
    /// Identifies what built the derived tables and the metric views: the scripts that create them, and the code
    /// that computes their rows. A rebuild stores it, so a store that another version of the tool derived is
    /// told apart without anyone keeping a version number up to date.
    /// </summary>
    private static readonly string DerivedObjectsVersion =
        DerivedObjectsVersionOf(Scripts.InFolder("Derived").Concat(Scripts.InFolder("Views")), DerivingCode);

    /// <summary>A digest of the scripts' names and text and of the code's module IDs.</summary>
    internal static string DerivedObjectsVersionOf(IEnumerable<(string Name, string Sql)> scripts, IEnumerable<Guid> derivingCode) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Concat(scripts.Select(script => $"{script.Name}\n{script.Sql}\n"))
            + string.Concat(derivingCode.Select(module => $"module\n{module:D}\n")))));

    /// <summary>
    /// Checks that the metric views are the ones this version of the tool creates and that all of them are
    /// there, then copies the rows of each view <paramref name="sql"/> names into a temporary table of the same
    /// name. Returns the names of all metric views: what the last rebuild recorded as its views.
    /// </summary>
    /// <remarks>
    /// Throws <see cref="UserFacingException"/> when the views cannot be trusted or read; deriving again repairs each case.
    /// A view counts as named when its name is anywhere in the text. That can copy a view the query does not
    /// read, and never misses one it does.
    /// </remarks>
    private static async Task<HashSet<string>> CopyMetricViewsAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        if (!await connection.ExecuteScalarAsync<bool>(Command(cancellationToken, "SELECT EXISTS (SELECT 1 FROM derived_object WHERE name = 'run');")))
        {
            throw new DeriveFirstException("The store has no derived data yet.");
        }

        await RequireDerivedByThisVersionAsync(connection, cancellationToken);

        // SQLite matches table names without regard to case, and so must the guard.
        var views = (await connection.QueryAsync<string>(Command(cancellationToken, "SELECT name FROM derived_object WHERE kind = 'view' ORDER BY name;"))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var present = (await connection.QueryAsync<string>(Command(cancellationToken, "SELECT name FROM sqlite_master WHERE type = 'view';"))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (views.FirstOrDefault(view => !present.Contains(view)) is { } missing)
        {
            throw new DeriveFirstException($"The metric view {missing} is not in the store.");
        }

        foreach (var view in views.Where(view => sql.Contains(view, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                await connection.ExecuteAsync(Command(cancellationToken, $"CREATE TEMP TABLE {Quoted(view)} AS SELECT * FROM main.{Quoted(view)};"));
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode == raw.SQLITE_ERROR)
            {
                // SQLITE_ERROR is a fault in the statement, here in the view: a table it reads is gone or changed.
                // A locked or damaged file has other codes and is reported as what it is.
                throw new DeriveFirstException($"The metric view {view} could not be read.", exception);
            }
        }

        return views;
    }

    /// <summary>
    /// SQLite's authorizer for a query over the metric views. It allows a SELECT, the functions it calls and
    /// reads of the temporary schema, which holds the copies and nothing else, also in a recursive query. Every other action is denied:
    /// a read of a raw or derived table or of the schema, a write, a PRAGMA, an ATTACH.
    /// </summary>
    private static int MetricViewsOnly(object userData, int action, string? first, string? second, string? database, string? accessor)
    {
        var allowed = action switch
        {
            // A recursive query grants no read of its own: each table it names is still asked about below.
            raw.SQLITE_SELECT or raw.SQLITE_FUNCTION or raw.SQLITE_RECURSIVE => true,

            // A read that names no column (COUNT(*), EXISTS) comes without a schema name. The table's name
            // decides then: the metric views' names are all it may be.
            raw.SQLITE_READ => database == "temp" || (string.IsNullOrEmpty(second) && first is not null && ((HashSet<string>)userData).Contains(first)),
            _ => false,
        };

        return allowed ? raw.SQLITE_OK : raw.SQLITE_DENY;
    }

    /// <summary>
    /// Whether the database at this path holds at least one hashed person. A hash is only worth something with
    /// the salt that made it, so this is what a missing or new salt would break. The file is opened read-only
    /// and never created: no file, or one from before the raw tables existed, holds nobody.
    /// </summary>
    public static async Task<bool> HoldsHashedPeopleAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(databasePath))
        {
            return false;
        }

        await using var connection = await OpenAsync(ReadOnlyConnectionString(databasePath), cancellationToken);
        // A file from before a table existed holds nobody in it. The file is not upgraded here: it is only read.
        foreach (var (table, column) in new[] { ("issue", "assignee_hash"), ("pull_request", "author_hash") })
        {
            var exists = await connection.ExecuteScalarAsync<long>(Command(cancellationToken, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = @table;", new { table }));
            if (exists > 0 && await connection.ExecuteScalarAsync<long>(Command(cancellationToken, $"SELECT EXISTS (SELECT 1 FROM {table} WHERE {column} IS NOT NULL);")) > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A connection that cannot write, whatever SQL it is given, and never creates the file.</summary>
    private static string ReadOnlyConnectionString(string databasePath) =>
        new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false, ForeignKeys = true, Mode = SqliteOpenMode.ReadOnly }.ToString();

    private static CommandDefinition Command(CancellationToken cancellationToken, string sql, object? parameters = null, DbTransaction? transaction = null) =>
        new(sql, parameters, transaction, cancellationToken: cancellationToken);

    /// <summary>
    /// Runs one statement once per row through one command: the statement is prepared once and only the
    /// parameter values change per row. Every write of many rows goes through here: a batch of raw rows, and
    /// the derived tables, which are rebuilt in full on every run.
    /// </summary>
    private static async Task ExecuteForEachRowAsync(DbConnection connection, DbTransaction transaction, string sql, string[] parameterNames, IEnumerable<object?[]> rows, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var name in parameterNames)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            command.Parameters.Add(parameter);
        }

        var prepared = false;
        foreach (var row in rows)
        {
            for (var index = 0; index < row.Length; index++)
            {
                command.Parameters[index].Value = row[index] ?? DBNull.Value;
            }

            if (!prepared)
            {
                await command.PrepareAsync(cancellationToken);
                prepared = true;
            }

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private const string AllTablesAndViews = "SELECT name FROM sqlite_master WHERE type IN ('table', 'view');";

    private static string Quoted(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <summary>
    /// Opens a connection. One that can write overwrites what it deletes (<c>secure_delete</c>): without it a
    /// deleted row stays readable in the file's free pages, and a backfill under a new salt, or the removal
    /// of an issue, would leave the old person hashes in the file for anyone who holds it. The setting is
    /// per connection, so it is set on every one.
    /// </summary>
    private static async Task<SqliteConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        if (!IsReadOnly(connectionString))
        {
            await connection.ExecuteAsync(Command(cancellationToken, "PRAGMA secure_delete = ON;"));
        }

        return connection;
    }

    private static bool IsReadOnly(string connectionString) =>
        new SqliteConnectionStringBuilder(connectionString).Mode == SqliteOpenMode.ReadOnly;

    // Row shapes as stored. Times are text; StoredTime converts them.
    private sealed class IssueRow
    {
        public string IssueId { get; init; } = "";
        public string IssueTypeId { get; init; } = "";
        public string Created { get; init; } = "";
        public string StatusId { get; init; } = "";
        public string? ResolutionId { get; init; }
        public double? StoryPoints { get; init; }
        public string? AssigneeHash { get; init; }
        public string Updated { get; init; } = "";
        public string? SprintIds { get; init; }
        public string? IssueKey { get; init; }
    }

    private sealed class ChangeRow
    {
        public string HistoryId { get; init; } = "";
        public string Field { get; init; } = "";
        public string IssueId { get; init; } = "";
        public string At { get; init; } = "";
        public string? FromValue { get; init; }
        public string? ToValue { get; init; }
    }

    private sealed class SprintRow
    {
        public string SprintId { get; init; } = "";
        public long BoardId { get; init; }
        public string Name { get; init; } = "";
        public string State { get; init; } = "";
        public string? Started { get; init; }
        public string? PlannedEnd { get; init; }
        public string? Completed { get; init; }
    }

    private sealed class WatermarkRow
    {
        public string SiteUrl { get; init; } = "";
        public long BoardId { get; init; }
        public string ProjectKeys { get; init; } = "";
        public string? StartDate { get; init; }
        public string HistoryFields { get; init; } = "";
        public string? UpdatedThrough { get; init; }
    }

    private sealed class PullRequestRow
    {
        public string Host { get; init; } = "";
        public string Repository { get; init; } = "";
        public long PrNumber { get; init; }
        public string Opened { get; init; } = "";
        public string? Merged { get; init; }
        public string? Closed { get; init; }
        public string? Updated { get; init; }
        public string? AuthorHash { get; init; }
        public string History { get; init; } = "";
        public string Commits { get; init; } = "";
    }

    private sealed class PullRequestIssueKeyRow
    {
        public string Host { get; init; } = "";
        public string Repository { get; init; } = "";
        public long PrNumber { get; init; }
        public string Route { get; init; } = "";
        public string IssueKey { get; init; } = "";
    }

    private sealed class PullRequestCommitRow
    {
        public string Host { get; init; } = "";
        public string Repository { get; init; } = "";
        public long PrNumber { get; init; }
        public string Sha { get; init; } = "";
        public string? Authored { get; init; }
    }

    private sealed class IssueLinkReadRow
    {
        public string IssueId { get; init; } = "";
        public string State { get; init; } = "";
        public string? IssueUpdated { get; init; }
        public long OutsideScope { get; init; }
        public long Attempt { get; init; }
    }

    private sealed class PullRequestLinkRow
    {
        public string IssueId { get; init; } = "";
        public string Host { get; init; } = "";
        public string Repository { get; init; } = "";
        public long PrNumber { get; init; }
    }

    private sealed class IssueCommitReadRow
    {
        public string IssueId { get; init; } = "";
        public string State { get; init; } = "";
        public string? IssueUpdated { get; init; }
        public long Attempt { get; init; }
    }

    private sealed class CommitLinkRow
    {
        public string IssueId { get; init; } = "";
        public string Sha { get; init; } = "";
    }

    private sealed class DevelopmentLinkSourceRow
    {
        public string State { get; init; } = "";
        public string Scope { get; init; } = "";
        public string Commits { get; init; } = "";
    }

    private sealed class PullRequestEventRow
    {
        public string Host { get; init; } = "";
        public string Repository { get; init; } = "";
        public long PrNumber { get; init; }
        public string Kind { get; init; } = "";
        public string EventId { get; init; } = "";
        public string Outcome { get; init; } = "";
        public string Actor { get; init; } = "";
        public string At { get; init; } = "";
    }

    private sealed class PullRequestPastClosureRow
    {
        public string Host { get; init; } = "";
        public string Repository { get; init; } = "";
        public long PrNumber { get; init; }
        public string Closed { get; init; } = "";
        public string ReopenedBy { get; init; } = "";
        public string? Reopened { get; init; }
    }

    private sealed class PullRequestHostRow
    {
        public string Host { get; init; } = "";
        public string State { get; init; } = "";
        public string Roster { get; init; } = "";
        public string? CollectFrom { get; init; }
        public string? Repositories { get; init; }
        public string? Source { get; init; }
        public long IssueKeysRead { get; init; }
    }

    private sealed class StatusRow
    {
        public string StatusId { get; init; } = "";
        public string Name { get; init; } = "";
        public string Category { get; init; } = "";
    }
}
