# Does Polly.Core remove enough retry machinery without changing host behavior?

Type: prototype
Blocked by: 12, 15

## Question

Compare the existing loop and one Polly.Core replacement, never stacked retries. Use the [versioned evidence](../research/http-evidence.md) and an owner-reviewed synthetic timeline. Separate parity with current behavior from [the two deliberate timing changes](15-transport-choices.md#answer). Which counters, decisions, callbacks and ownership rules disappear, and which must remain local?

Drive scripted status, transport and timeout sequences with a fake clock. Show contact, per-call counters, cross-call host expenditure, delay and sent requests after each step. Cover first timeout versus 503 then timeout, 407, mixed retry limits, 899+1 versus 899+2 seconds, the single-wait cap, conflicting GitHub deadlines, skew and fallback, and Azure DevOps successful-response pacing with elapsed time, no next request, malformed or duplicate delays. Include cancellation, revocation or expiry during waits, fresh read-only POST bodies, response disposal, body truncation, callback failures and safe diagnostics. Distinguish real request timeout behavior from simulated waits.

No installation or production changes. Identify what must be demonstrated with the actual package and published handler before adoption under [the dependency policy](12-dependency-policy.md#answer). Record remaining custom behavior, regression risks and a route back. This comparison does not depend on the Link parser.
