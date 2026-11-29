-- What the store holds of each source the first-commit evidence is read from (FirstCommitEvidence.cs): one
-- row per configured pull request host, and no row when the firstCommitEvidence setting is off. position is
-- the order the sources are listed in. state is one of:
--   'read'        the host's last collection ended, went through every configured repository, and looked
--                 at every listed pull request for issue keys (in its branch name; on Azure DevOps in its
--                 title as well);
--   'failed read' the host's last collection failed: the store holds what earlier collections read, and
--                 what the failed one had read whole when it stopped;
--   'not read'    the host is configured and no collection of it has ever ended or failed;
--   'partial'     the host's last collection ended, and either a repository configured now was not one it
--                 went through, or it ran without the setting, so no pull request was looked at for keys.
-- Under anything but 'read' an issue without an attributed pull request is not an issue the source was
-- searched for. collect_from is the start date the host's stored pull requests were collected under
-- (pull_request_host.collect_from), null when none bounded them: a pull request last active before it is not
-- in the store, which makes the state a matter of the sprint as well. The metric view applies that.
CREATE TABLE first_commit_source (
    source       TEXT PRIMARY KEY,
    position     INTEGER NOT NULL,
    state        TEXT NOT NULL,
    collect_from TEXT NULL
) STRICT;
