# What earns a dependency and how is a release trusted?

Type: grilling
Status: resolved
Blocked by: 03

## Question

What evidence must a package supply before it replaces a working implementation? Production directly uses System.CommandLine, Microsoft.Data.Sqlite and Dapper. Compare using an existing dependency, a build-only generator, a new runtime package, a test-only package and a native distribution. Require named behavior removed, remaining custom policy, support for .NET 11/C# 15 and TUnit where applicable, licensing, maintenance, transitive risk, failure modes and a route back. No package is approved by the review.

In light of [managed-device policy](03-managed-device-constraints.md), which controls belong to this repository versus the managed build environment? Consider approved sources and source mapping, lock files and locked restores, transitive auditing, dependency updates, secret scanning, signing and an SBOM. Establish how checks work behind the proxy without sending organizational data away, who handles unavailable feeds or advisories and what blocks release. Compare minimum controls for current dependencies with gates for future adoption; do not make unrelated research wait on rollout tooling.

Name the acceptance evidence and a verifiable independent release-policy slice. Apply that bar at spec handoff even where a local comparison favors adoption.

## Answer

**Owner decision D177, 2026-12-12.** Require a concrete maintenance or correctness benefit for adoption. Prove release checks independently on the existing projects before the first hardened release. Comparisons can proceed now. No package, version, scanner or release tool is selected here.

### Evidence and adoption rule

The [CLI](../../../src/Telltale.Cli/Telltale.Cli.csproj) references System.CommandLine; [storage](../../../src/Telltale.Storage.Sqlite/Telltale.Storage.Sqlite.csproj) references Microsoft.Data.Sqlite and Dapper. The projects declare direct versions, but inspection found no tracked NuGet lock files or repository feed configuration. [SDK selection](../../../global.json) allows feature-band roll-forward, so record the actual SDK. These observations do not establish what the managed build already enforces; [device policy](03-managed-device-constraints.md#answer) remains unconfirmed.

At [package selection](25-package-dispositions.md) and spec handoff, compare against keeping the implementation and reusing an approved dependency. Name the behavior and maintenance burden removed or correctness risk addressed, the custom policy still needed and the failure modes. Show parity with independent fixtures, measure performance where material, and document the version evaluated, license and redistribution terms, maintenance and support, transitive changes, compatibility with .NET 11, C# 15 and TUnit as applicable, and a practical route back. Fewer lines or popularity alone do not justify a switch. Defer proposals missing evidence and name what would reopen them.

| Candidate | Additional evidence |
| --- | --- |
| Existing dependency | Prefer adequate reuse. Verify new behavior and failure handling; an existing reference does not approve an upgrade. |
| Build-only generator | Review code executed during builds, generated output and SDK compatibility. Verify what reaches the published artifact. |
| Runtime library | Exercise published behavior, failure paths, deployment impact and removal without losing required data or policy. |
| Test-only package | Demonstrate useful test plumbing removed, TUnit compatibility and equivalent fault detection. Check build-time exposure and absence from production output. |
| Native distribution | Verify provenance, architecture, loading of the intended binary, support, redistribution, standard-user deployment and recovery on the published Windows host. |

### Release responsibilities

- **Repository:** commit reviewed lock files and require locked restores for all projects, including tests and tooling. Restrict restore to approved sources and map packages to sources when several feeds exist. Review direct and transitive changes. Run checks on the actual graph used to publish; do not let a subsequent restore silently change it.
- **Managed environment:** supply authorized feeds, mappings that identify private infrastructure, credentials, advisory access and approved local tools outside the public tree. Use system proxy and certificate trust without elevation or bypass. Keep organizational data, operational files and sensitive diagnostics off public services. Confirm application control, signing and distribution requirements before relying on the build path.
- **Operator:** review updates at each release and on advisory or support changes. Inspect lock diffs and rerun checks; no automatic merge or mandatory update service. Audit direct and transitive packages across all projects. Block high and critical advisories and any other applicable vulnerability threatening protected data or build integrity. Record the assessment of lower-risk findings. If a required feed or audit is unavailable, hold release and retry through the approved route or mirror. A previous pass is not current evidence. Synthetic work may continue.
- **Public pushes and release contents:** scan outgoing changes before pushing and staged release files before distribution with approved local tooling. Block the affected action on unresolved findings or unavailable checks. Redact output; a release scan cannot undo public exposure.
- **Release record:** keep the source revision, actual SDK, check results, component inventory including native files and artifact hashes in a trusted local location independent of the files being checked. Verify the distributed files against it. Require verified signing and a formal software bill of materials when organizational rules mandate them; the local record does not substitute for either. Revisit tooling if those requirements change.

### Independent verification

Using the current graph and a standard-user build, demonstrate a clean locked restore, build, tests and publish with a matching release record. In isolated synthetic cases, show refusal for lock drift, an unapproved source, unavailable feed or advisory service, a transitive high-severity finding and a lower-severity applicable integrity risk. Check documented treatment of a lower-risk finding. Exercise harmless scanner fixtures separately in outgoing changes and staged artifacts, missing scanner, redacted diagnostics and an altered published file against the trusted record. Verify conditional signing and inventory requirements where applicable. Confirm the intended action is blocked, not merely warned about. No package replacement is needed to prove this work. These are delivery gates, not checks performed during planning.
