# How should commands, collectors and infrastructure be composed in idiomatic C#?

Type: prototype
Blocked by: 14, 20, 22

## Question

[PipelineSteps](../../../src/Telltale.Pipeline/PipelineSteps.cs) constructs host collectors and coordinates collection, derivation, reporting and owner SQL. Its environment carries HTTP, secrets, time, output streams and a directory. Compare that design with use-case handlers composed explicitly in the CLI, and with built-in .NET dependency injection or Generic Host where lifetime or configuration needs justify it. Show who owns each dependency, interface and lifetime. Keep domain logic independent of CLI, SQLite and network mechanics.

Trace `run` with a failed host and successful report, and offline `query` with no network grant. Compare direct calls with command/query separation on the same SQLite store, a mediator or decorators for repeated policy, and explicit versus registered collector strategies. Show where workspace authorization, cancellation, locking, credential selection, HTTP disposal, transaction ownership and safe notices happen exactly once. Preserve D170/D171 checks at each send and D178's distinction between read outcomes and committed effects. Avoid implicit configuration sources for secrets.

Show a small before/after call graph and C# composition sketch. What would a second host or collector need to know? Compare a use-specific store port with a generic repository or unit of work over existing batch transactions. For mediation, domain events, durable messaging, event sourcing or a process split, identify a concrete problem solved, costs to ordering, replay, privacy and failure recovery, or a reason not to use it. Do not equate common terminology with requiring a package. No packages, infrastructure or production changes. Route any credible new package candidate through D177 before selection.
