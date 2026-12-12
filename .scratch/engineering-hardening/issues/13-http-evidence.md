# Which HTTP mechanics can be delegated without losing pages or retry policy?

Type: research
Status: resolved
Blocked by: None

## Question

Check the [RFC 8288 grammar](https://www.rfc-editor.org/rfc/rfc8288), vendor paging and throttling documentation, .NET handler behavior and versioned package sources. Produce separate findings for parsing and retries; neither package requires the other. Use only public documents and invented examples.

`HostClient.NextPage` splits on commas and semicolons and recognizes a single exact relation. Valid URI punctuation, quoted parameters and multiple relations can defeat that assumption. Check [Meziantou.Framework.Http](https://github.com/meziantou/Meziantou.Framework/blob/d1409b5fd299eb950d4dd07ec5c1bb5e7b795f66/src/Meziantou.Framework.Http/LinkHeaderValue.cs) and its relation helper against multiple header values, relative URLs, malformed targets silently skipped, duplicate next links and empty final pages. Distinguish possible syntax from observed GitHub behavior. Parsing must not authorize a URI.

Compare Polly.Core retry hooks and TimeProvider, Microsoft.Extensions.Http.Resilience defaults and the local loop. Check D111 first-contact behavior, separate rate/transient/timeout counts, elapsed failed-request time plus waits across calls per host, malformed Retry-After, GitHub reset clock skew vs ADO semantics, cancellation, replay of read-only POSTs, response disposal and sanitized notices. Identify remaining custom state and any defaults that change the contract. Cite primary sources and mark what needs a synthetic comparison.

## Answer

[HTTP pagination and retry behavior](../research/http-evidence.md) compares the current code with RFCs, vendor documents and versioned sources. The unusual Link examples are synthetic, not observations of GitHub.

- Meziantou.Framework.Http 2.0.4 handles quoted punctuation and relation lists better than splitting strings, but parsing can discard malformed entries and the helper hides later matches. Neither a null result nor a parsed URL proves completion or authorization. Context, ambiguity, actual destination, loop bounds and early stops remain local concerns.
- Polly.Core 8.9.1 can schedule waits, not decide D111 contact, independent retry counts, cross-call expenditure or safe replay. Microsoft.Extensions.Http.Resilience 11.1.0 defaults change eligibility, timeout scope, buffering and disposal. ADO guidance on pacing after a successful response differs from current behavior. These findings do not approve a policy change.

[Independent HTTP choices](15-transport-choices.md) should compare parser and retry changes separately with scripted responses and a fake clock. Verify final coverage, outgoing destinations and bodies, cancellation, terminal accounting, disposal and redacted output. Neither package was installed or executed.
