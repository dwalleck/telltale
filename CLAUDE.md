# Telltale

A .NET delivery metrics tool that collects delivery data from Jira, GitHub, local git clones and AI agent session logs into one SQLite store, and reports team-level metrics on flow, review load, seat value and quality. Its purpose is to compare structured AI use (the mattpocock/skills workflow) with ad hoc AI use, and to justify AI plan upgrades to leadership.

Start with `docs/context/handoff.md`: it explains where this project came from, what is decided, what is built, and what is still open.

## Constraints

- **Runs on one developer laptop** (Windows, managed by the organization) for the first 3–4 sprints. AWS comes later, only after buy-in. Keep the host thin so moving is a new host, not a rewrite.
- **Intercepting proxy**: outbound HTTPS on the organization's network goes through an intercepting proxy. HTTP clients must use the system proxy and trust the proxy's root certificate.
- **Secrets** (Jira, GitHub, Confluence tokens, hashing salt) live in Windows Credential Manager or DPAPI-protected storage. Never in config files or the repo.
- **.NET 11**, C# 15, nullable enabled, warnings as errors. Use union types and other C# 15 / .NET 11 features where they make the code clearer.
- **Tests use TUnit**, not xUnit.
- **The organization's data stays on the organization's systems.** Never move Jira, GitHub or session data to personal accounts or services.

## Non-negotiables

- **No names.** A person is stored only as a salted hash computed at import (ADR-0003, ADR-0005). No store, report, query result or message holds a name, an email address or an account name, and no issue key, pull request number or branch name appears beside a person's results.
- **Results grouped by person are pseudonymous and are not for leadership** (ADR-0009). A Jira or pull request figure may be grouped by person under a stable person label. Such results stay out of the sprint report and the Confluence page, and a label is never resolved to a name for anyone but that person. None is built yet. Grouping AI usage by person is undecided.
- **There is no minimum group size** (ADR-0009). No figure is withheld for the number of people behind it, and no new figure may withhold one.
- Metric definitions live in `docs/context/pilot-plan.md` and the glossary. Changing a definition is a commit with a reason, because the git history is the dated record that criteria were set before results existed.

## Working in the code

This section is kept outside "Agent skills", whose contents the `setup-matt-pocock-skills` skill updates in place when it runs again.

- **Code map:** where a change goes and what else it must touch: `docs/context/code-map.md`. Read it before adding a setting, a secret, a table, a metric view, a pull request measure or a host.
- **Implementing a spec:** Telltale's additions to the `implement-spec` skill, including the owner's rulings before the first implementer: `docs/agents/implement-spec.md`.
- **Review:** the rules a review applies to a diff: `reference/CODING_STANDARDS.md`.

## Agent skills

### Issue tracker

Local markdown under `.scratch/` (the team's real tracker is Jira, but agents work locally; tickets can be mirrored to Jira later). See `docs/agents/issue-tracker.md`.

### Triage labels

Default labels: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: `reference/GLOSSARY.md`, ADRs in `reference/adr/`. See `docs/agents/domain.md`. Owner decisions, cited as D<n>, are in `docs/decisions.md`.
