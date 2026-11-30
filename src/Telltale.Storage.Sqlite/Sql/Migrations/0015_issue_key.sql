-- The Jira issue key again (owner decisions D113 and D118), which 0007 dropped under D52: it is what the
-- first-commit evidence matches a pull request's branch name by (GLOSSARY: First attributed PR commit). It is
-- kept only by a collection that runs with the firstCommitEvidence setting, so it is null for an issue
-- fetched without the setting, and for every issue stored before this script: D52 stands for a store that
-- never had the setting, which holds no key. With the setting on, derive refuses a store in which an issue
-- has no key, and a backfill fetches them (D123). The key is in no metric view, report or message.
-- The script is apart from 0016 because 0007 drops this same column: a store from before 0007 runs that
-- script first, which rebuilds the file, and then this one.
ALTER TABLE issue ADD COLUMN issue_key TEXT NULL;
