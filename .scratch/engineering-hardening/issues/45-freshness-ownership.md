# Should metrics own their freshness declarations?

Type: grilling
Blocked by: 21, 22, 36, 39, 43

## Question

D185 groups effective inputs while retaining the run format. Compare this with metric-owned declarations, a typed derivation manifest, generated or compile-time-checked registration and canonical serialization with fingerprints. Which choices combine? Separate ownership of rules from how inputs are stored, compared and explained.

Walk a shared calendar change, a metric-only setting and a presentation-only change through each design. Show all required edits, how omitted registration is detected, how shared inputs avoid drift and how an operator learns whether to backfill, sync, derive or render. Test equivalent reordered selections, meaningful ordering, changed time-zone rules, historical as-of times and older stores. Distinguish a changed fingerprint from an explanation of what changed.

Compare migration, rollback, review burden and failure modes. Preserve conservative raw, compiled and SQL checks unless equivalent protection is demonstrated. Specify independent omission and stale-read checks, including changed code with unchanged settings. Keep secrets out of recorded inputs and diagnostics. Identify any change to D185 requiring approval.
