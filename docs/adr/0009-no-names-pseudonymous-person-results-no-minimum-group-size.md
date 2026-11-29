# No name is stored or shown, results grouped by person are pseudonymous, and there is no minimum group size

Supersedes [ADR-0008](0008-minimum-group-size-is-a-configurable-default.md) and the aggregates-only part of [ADR-0003](0003-pseudonymized-aggregates-only.md). Decided by the project owner on 2026-11-28 (owner decision D115).

The privacy rule of this project is that no name is stored or shown. A person is a salted hash in the store, as ADR-0003 has it, and a stable person label in any result. Jira and pull request figures may be grouped by person under that label, so that a person's change over time can be shown. Such results are kept out of the leadership-facing sprint report and Confluence page, and a label is never resolved to a name for anyone but the person it stands for. The minimum group size is removed: no figure is withheld for the number of people behind it.

## The owner's reason

- The minimum group size was meant to keep names out of reporting, and the salted hash already does that (owner decision D114).
- Jira and pull request data are visible to the team and to the leaders involved. From those sources the tool adds no new information about a person.
- The owner's deployment runs with both checks turned off, and no other team uses the tool. ADR-0008 kept the rule as the default for other teams that might need it; there are none.
- With the checks off the rule still had a cost. Every new Jira figure had to implement it, be tested with it on and off, and account for what shown figures give away about withheld ones.
- The owner wants to show a person's own growth. A figure about one person is exactly what the rule withholds, so the two cannot both stand.

## What stays of ADR-0003

- A person is stored only as a salted hash computed at import. The salt lives in the secret store, no name-to-hash table is kept, and no command resolves a hash to a person.
- No name, email address or account name is stored or shown.
- No issue key appears beside a person's results, since anyone can look up an issue's assignee. The same now holds for a pull request number and a branch name.
- The two case studies are the only place a person is named, each with that person's consent. They are not built.
- ADR-0005 is unaffected.

## What is superseded

- **In ADR-0003:** that only aggregates of five or more people are reported, that the tool cannot produce a per-person report, the three-assignee rule for results grouped by issue attributes, and the volunteer cohort's exception, which was an exception only for the cohort's size.
- **ADR-0008, whole:** the `minimumGroupSize` setting, and with it the exemption of pull request figures (D114), which has nothing left to exempt them from.

## Consequences

- **Pseudonymous is not anonymous.** In a team of six, a line under one label can be recognised by anyone who knows who worked on what. The documents say "pseudonymous" and never "anonymous".
- **"Never resolved" is a commitment, not a barrier.** The owner holds the salt and could compute a known person's hash. Nothing in the tool prevents that; the rule does. Dev managers read the same pseudonymous results as the team, and a manager learns whose a label is only from that person.
- **The team is told before any per-person result is used.** This is the owner's commitment. The tool does not enforce it.
- **No per-person figure is built by this decision.** How the team and dev managers get such results, and how a label is made, is a later spec.
- **Sprint and status names are Jira's text.** They are stored and printed as typed, so a name someone typed into one is in the store and in the report. The hash covers person fields: assignees and pull request authors.
- **AI usage is undecided.** Whether agent session data may be grouped by person, and what consent the structured versus ad hoc comparison needs, is decided when sessions are built. ADR-0003 was written with that data in mind, and nobody can see it on a Jira board.
- **The evaluation does not change.** No metric definition and no success criterion changes, and the comparison stays with the whole-team trend. This decision was made after results had been seen.
- **The code follows.** The rule was removed from the metric views, the report and the configuration on the day of this decision (`.scratch/remove-minimum-group-size`). A configuration file that still has `minimumGroupSize` is refused with a message that says the setting was removed, and a store built before needs one `derive`.

## Alternatives considered

- **Freezing the rule:** existing Jira figures keep it and nothing new adds it. Rejected: it leaves the rule in the views, the report text and the tests, for a deployment that has it turned off.
- **Keeping it configurable, as ADR-0008 had it.** Rejected: every new figure keeps paying for a rule nobody uses, and it forbids results grouped by person.
