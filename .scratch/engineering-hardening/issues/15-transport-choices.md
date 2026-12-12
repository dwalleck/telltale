# Which HTTP changes are worth adopting independently?

Type: grilling
Status: resolved
Blocked by: 02, 13

## Question

Given the [protocol evidence](13-http-evidence.md) and [Who authorizes a credential destination?](02-destination-trust.md#answer) (D170), decide separately how GitHub pagination should parse a next link and whether any generic retry machinery earns its cost. A malformed next link must not silently turn an incomplete read into success. Preserve base-path and destination authorization, loop bounds, safe messages, hidden continuation tokens, and the distinction between no more pages and no new work. Connection retries must preserve the host-wide budget, real timeouts and fake waits.

Compare the small existing parser with a focused library; compare keeping the current retry loop with adopting Polly.Core only where it removes state. A first recommendation is to avoid a standard handler wholesale or layered retries. ADR-0004 rules out a Jira SDK for history. Price Octokit and an Azure DevOps client against the raw JSON needed for precision, incremental stopping, classification and partial histories; defer if they merely duplicate the shared transport. No SDK proposal should bypass the proxy or expose raw payloads.

Under D170, what proves an alternative page route names the same collection, resource, operation and filters? Include a changed route with an unverified mapping, an authorization change during a wait and a production handler with redirects and cookies disabled.

What happens when a Link field mixes a malformed entry with a valid next, supplies conflicting targets, changes context with `anchor` or gives a query-only relative reference? Decide whether to pace the next ADO request after a successful response with Retry-After, and what wins when GitHub reset and Retry-After disagree. Separate intentional policy changes from library parity; neither case calls for replaying a successful request.

Give each option a disposition, parity cases against synthetic host handlers and a trigger for revisiting deferrals. Keep protocol parsing independently deliverable from retry changes, collector outcomes and host SDK adoption.

## Answer

**Owner decision D179, 2026-12-12.** Fix GitHub continuation handling independently of retry changes. Change two host timing policies. Retain direct HTTP collection. Compare two libraries separately; neither is selected.

### GitHub continuation

[HostClient](../../../src/Telltale.Collectors/Http/HostClient.cs) splits on commas and semicolons and can miss a continuation or mistake quoted text for one. [Protocol research](../research/http-evidence.md) shows why Meziantou's first-match helper and even enumeration after discarded input cannot prove completeness. These are synthetic edge cases, not reports of observed GitHub responses.

- Inspect every Link field before accepting completion or an incremental stop. Handle quoted punctuation, multiple relations and case-insensitive registered relations. A malformed entry anywhere fails the read, even alongside a valid next. Reject conflicting next targets and a next with changed context (`anchor`). Accept duplicate next targets only when they unambiguously resolve to the same destination.
- Resolve relative references against the actual current page, not the configured base. A query-only reference keeps the path; still verify the resulting filters. Under D170 require the approved base including enterprise path, same collection, resource, operation and non-paging filters. Allow an alternate route only with an explicit independently verified mapping, such as trusted evidence that a numeric ID denotes the selected repository. Neither a matching origin nor the Link itself proves this. Refuse unknown equivalence before sending.
- Preserve [GitHubCollector](../../../src/Telltale.Collectors/GitHub/GitHubCollector.cs) loop detection and 10,000-page bound. Empty with next continues; valid absence of next ends even on a full page. A permitted nonempty incremental stop means no further work is needed, not that no more pages exist. Retain endpoint-specific truncation rules including D126. Never expose continuation tokens or raw request targets.

### Timing policy, not library defaults

- **Azure DevOps:** keep a successful answer. A success with Retry-After sets a deadline for the next request to that host only. Never replay success or wait if no further send is needed. Charge only the remaining scheduled wait to the existing shared 900-second failure budget, not the successful request time or a retry count. Allow equality at the 300-second single-wait and 900-second cumulative limits; stop before sending if exceeded. A malformed or repeated value blocks the next send, not consumption of the successful answer. Do not apply GitHub reset semantics here.
- **GitHub:** on qualifying exhausted-limit responses, use the later of valid Retry-After and the skew-adjusted reset deadline rather than preferring Retry-After. Retain existing server Date margin, local-clock fallback, repeated-exhaustion floors and limits. An unreadable Retry-After still permits a valid qualifying reset. Never shorten a required delay to fit a cap. Preserve ordinary refusals outside the throttle rules.
- **Unchanged:** D111 contact rules per host, five rate retries and five transient retries per call with at most three timeout retries within the transient five, elapsed failed-attempt accounting across calls, real HTTP timeouts, cancellable clock-driven waits and response disposal. Rebuild requests and bodies only for eligible reads, including the known read-only Jira POSTs. Do not layer retries. Preserve D178's distinction between an item refusal and stopping a read.

### Dispositions and independent verification

- Compare [Meziantou and a focused local parser](27-link-parser-comparison.md) and [Polly.Core and the existing loop](28-polly-comparison.md) independently. Model now using synthetic cases and versioned source; neither package was found in the local cache checked. No package trial or installation occurred. Require actual candidate execution and D177 evidence before adoption. Correctness changes need not wait for either library or the collector interface migration.
- Reject the standard resilience handler for this scope: its default eligibility, timeout, buffering and disposal semantics differ. Revisit only if a single replacement can demonstrate parity and materially reduce custom policy machinery. Defer Octokit and the Azure DevOps SDK until a concrete maintenance burden warrants comparison and raw precision, incremental stops, classification, partial history, proxy and send control can be preserved without duplicate transport. ADR-0004 stands for Jira history.
- Use scripted host handlers and a fake clock to compare the linked scenario sets. Inspect sent URI, method, body, count, disposal, clock charges, final facts, source states and both streams. Verify production handler redirects and cookies are disabled separately; retain system proxy and certificate trust. Recheck destination, enrollment and token validity after waits and before every send. Exercise revocation, expiry, cancellation, redirects and hidden token markers. No unauthorized replay, no success inferred from a malformed page and no new send after a blocked wait. These checks remain delivery requirements.
