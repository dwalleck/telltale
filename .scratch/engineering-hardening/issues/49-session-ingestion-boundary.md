# What boundaries must future session ingestion respect?

Type: grilling
Blocked by: 05, 08, 09

## Question

Establish only the constraints today's architecture must support. Compare local extraction of aggregate facts with a versioned allowlist of minimal session summaries. Raw transcripts must never reach central processing, even temporarily. Where must filtering happen before transfer, and what independent checks can the receiver enforce without reading raw logs?

Reconcile ADR-0005's session IDs, branch text and reliance on assignee information with D173 and ADR-0009. Compare local extraction of a work reference with transferring branch text. Examine accidental identity, linkability across exports, unknown fields, schema evolution, older exports, duplicate imports and unsafe diagnostics. Show a synthetic accepted and refused case with no prompts, code, names or credentials. Identify which changes would require explicit ADR amendments.

Account for retention, disposal and recovery of summaries that cannot be fetched again. Define the security and privacy review needed before collection. Leave consent and AI grouping undecided; do not introduce participant keys, design the full exporter, process real sessions or authorize collection.
