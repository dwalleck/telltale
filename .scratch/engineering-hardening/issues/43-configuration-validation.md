# What should own configuration validation and domain construction?

Type: grilling
Blocked by: 01, 12, 21, 40

## Question

Trace `ConfigFile`, `SettingRules`, `TelltaleSettings` and `discover` through loading, repair and use. Who checks JSON structure, individual values, cross-setting invariants and environment-dependent conditions? Who constructs a valid domain object and who translates failures into safe operator messages? Show which checks a non-CLI caller could bypass.

Compare explicit C# checks, validated types and factories, and FluentValidation for the parts it can actually replace. Use versioned primary sources for any library claims. Compare adding a calendar setting and changing a rule involving two settings. Count duplicate rules and required edits; show how unknown keys, invalid values, conflicting settings and unavailable system rules fail without exposing submitted text. Preserve D169, accepted configurations, duplicate and removed-key handling, first-fault semantics and discovery repair behavior.

Recommend ownership independently of the package. Identify synthetic acceptance, refusal and disclosure checks, the fallback and what an executable trial would have to prove under D177. No installation or production changes.
