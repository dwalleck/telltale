-- What the store holds of each source the first-commit evidence is read from (FirstCommitEvidence.cs): one
-- row per configured pull request host and, after them, one for Jira's development links (source is 'jira
-- development links': the pull requests Jira lists for an issue) and one for the commits Jira lists (source
-- is 'jira commit links'); no row when the firstCommitEvidence setting is off. position is the order the sources
-- are listed in. For a host, state is one of:
--   'read'        the host's last collection ended, went through every configured repository, and looked
--                 at every listed pull request for issue keys (in its branch name and in its title);
--   'failed read' the host's last collection failed: the store holds what the failed one had read whole when
--                 it stopped and, of the pull requests it did not write, what earlier collections read; one
--                 it stored as a pull request whose commits could not be read is held without them;
--   'not read'    the host is configured and no collection of it has ever ended or failed;
--   'partial'     the host's last collection ended, and either a repository configured now was not one it
--                 went through, or it ran without the setting, so no pull request was looked at for keys.
-- For Jira's development links it is 'read' (their last read ended, and the store holds every stored issue's
-- links as the issue is now), 'failed read' (their last read stopped part-way, or came to its end with the
-- links of none of the three or more issues it asked about), 'not read' (they were never read) or
-- 'partial' (their last read ended, and some issue's links are not held as the issue is now: they could not
-- be read for it, or the issue was fetched or changed since; or they were matched against other configured
-- repositories or host addresses than the configuration has now, and are held for no issue). The commits Jira lists have the same four
-- states by their own reads: they are read beside the pull request links and on their own (owner decision
-- D142), so one of the two rows can be 'failed read' or 'partial' while the other is 'read'. Only the numbers
-- of what the search for those commits came to rest on that row.
-- Under anything but 'read' in a row other than that of the commits, an issue without an attributed pull
-- request is not an issue the source was searched for. collect_from is the start date the host's stored pull requests were collected under
-- (pull_request_host.collect_from), null when none bounded them: a pull request last active before it is not
-- in the store, which makes the state a matter of the sprint as well. What Jira lists is a matter of the
-- sprint too: 'partial' here says that some stored issue's links are not held, and only the rows of the
-- sprint that issue was delivered in are read in part for it (owner decision D138). The metric view
-- first_commit_source_per_sprint applies both, and is what a report and the other metric view read.
CREATE TABLE first_commit_source (
    source       TEXT PRIMARY KEY,
    position     INTEGER NOT NULL,
    state        TEXT NOT NULL,
    collect_from TEXT NULL
) STRICT;
