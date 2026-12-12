# Does Meziantou simplify strict GitHub pagination enough to replace a local parser?

Type: prototype
Blocked by: 12, 15

## Question

Compare a focused local parser with Meziantou.Framework.Http plus the validation needed for [the HTTP decisions](15-transport-choices.md#answer). Use the [versioned evidence](../research/http-evidence.md) and an owner-reviewed synthetic model. Show where input can be discarded before the caller sees it. Compare the full enumeration and first-match helper against the original fields. What logic would adoption actually remove?

Trace multiple fields, punctuation in targets and quoted parameters, mixed-case and multiple relations, repeated relation parameters, malformed-plus-valid in either order, identical and conflicting targets, changed anchor context, query-only links and changed routes with and without verified equivalence. Show parse result, final authorized destination or refusal, sends, safe notices and collector completeness. Include empty pages with next, full pages without next, an unchanged page with a broken link, a cycle and the page bound. Keep authorization and incremental stopping separate from syntax.

No installation or production changes. Distinguish modeled predictions from observed results. Identify the real-package comparison required before adoption under [the dependency policy](12-dependency-policy.md#answer), remaining local rules, failure modes and the route back. A library that silently loses malformed input cannot establish completion on its own. This comparison does not depend on Polly.
