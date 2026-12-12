# Which domain rules should C# types enforce before data reaches storage or reporting?

Type: prototype
Blocked by: 14, 16, 22

## Question

Compare the current records, primitive IDs, state strings, flags and nullable fields with small value objects, immutable records, validated factories and closed alternatives using C# 15 unions or record hierarchies. Start with the glossary and actual invariants. Do not wrap every primitive or convert storage DTOs into domain objects by default.

Use two small examples: (1) distinguish a Jira issue ID, its optional work key and a host-scoped PR identity; (2) distinguish a skipped, refused or successful read from the evidence still held for an unchanged issue. Show a real invalid combination or accidental substitution that each alternative prevents, what remains a runtime check, and how legacy unknowns are handled. Keep [read outcomes](14-collection-outcomes.md#answer), [measurement values](16-measurement-coverage.md#answer) and provenance distinct. Reuse [temporal domain findings](36-temporal-domain.md) for time types rather than selecting a library here.

Trace a synthetic example through host DTOs, import pseudonymization, domain rules, SQLite mapping and leadership-safe output. Compare explicit translation at the edges with sharing types across layers. Assess equality, ordering, serialization, default values, error reporting, test ergonomics and conversion overhead. Which rules belong in a cohesive type, which need pure domain functions over multiple facts, and which belong at the database boundary? Name a minimal pre-pilot change and an independent check that catches a broken invariant. Do not change metric definitions or implement production types.
