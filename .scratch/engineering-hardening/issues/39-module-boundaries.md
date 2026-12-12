# Which module and project boundaries should Telltale establish before the pilot?

Type: prototype
Blocked by: 20, 22

## Question

Revisit [D186](22-metric-ownership.md#answer) from a clean design perspective. If we started today, where would we draw the boundaries? Compare the current technical layers, feature-oriented vertical slices in a modular monolith, and a modular monolith with selected boundaries enforced by C# assemblies and inward-facing ports. These choices can be combined. Do not assume the current project graph, a project per metric or a single Core assembly is the right answer.

Sketch project references, public versus internal types, ownership of contracts and a concrete file layout for each viable option. Walk one first-commit coverage change from collection through storage, derivation, guarded SQL, report and tests. Then try a second change such as replacing the CLI host without implementing AWS. Where does source-specific knowledge leak? Which modules must be edited, referenced, rebuilt or retested? What prevents a renderer from reaching private facts? Distinguish essential coordination from incidental change across projects.

Show how each design handles shared business rules, embedded SQL identity and ordering, compiled freshness checks when rules move assemblies, and one atomic rebuild. Compare enforcement through project references, internal visibility and focused architecture checks. Explain how a contributor locates a rule and detects an illegal dependency. Use synthetic diagrams or small throwaway C# sketches, no production changes. Identify which D184/D186 choices should stand or be explicitly superseded and which moves are cheaper before live stores exist.
