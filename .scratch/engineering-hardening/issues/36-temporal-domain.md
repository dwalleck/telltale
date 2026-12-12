# Would NodaTime improve temporal domain modeling, reproducibility and cross-platform consistency?

Type: prototype
Blocked by: 12, 18, 21

## Question

Would NodaTime earn its cost beyond [calendar boundary correctness](24-calendar-parity.md)? Compare three approaches with the owner:

1. Keep .NET types and `TimeZoneInfo`, make conversions explicit and investigate fingerprinting the effective system rules.
2. Use NodaTime selectively for domain calculations and team-local dates, retaining the current collector and SQLite contracts.
3. Model broader adoption across collection, domain, storage mappings and reporting. Price the conversion and compatibility burden; do not implement a rewrite.

Trace the same synthetic Jira and PR events through source parsing, UTC millisecond storage, sprint membership, business-day and elapsed waits, pooled baseline and local report dates. Show one concrete mistake each approach prevents or leaves possible. Distinguish instants, local dates, elapsed durations and calendar periods. Preserve UTC collection cutoffs, half-open intervals, existing Windows and IANA identifier acceptance, holidays, eligibility, rounding and [ADR-0001](../../../reference/adr/0001-business-days-not-clock-time.md). Keep `TimeProvider` for retries and fake waits. Reuse the calendar probe's boundary cases; isolate algorithm differences from zone-data differences. Document numerical changes separately, never approve them here.

Compare system rules with bundled TZDB on the managed Windows target and development platform, identifying what would also need proof on a future Linux host. Vary the rules while keeping the zone ID fixed. What provider, mapping or effective-rule evidence would detect relevant drift under [freshness checks](21-freshness.md#answer) and explain the inputs behind [a publication](18-publication-proof.md#answer)? Distinguish an identifier from data sufficient for replay. Show how derivation and rendering stay consistent after a rules update, including existing stores with no recorded rules version.

Use versioned primary sources and an owner-reviewed synthetic comparison. Separate executed observations from modeled outcomes. No package installation, production changes or AWS setup during planning. Identify the executable parity trials, deployment compatibility, maintenance and rollback costs required by [the dependency policy](12-dependency-policy.md#answer). Recommend retention, targeted adoption, broader investigation or deferral with a trigger for [package selection](25-package-dispositions.md).
