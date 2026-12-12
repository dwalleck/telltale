# Which protections does the managed Windows environment actually provide?

Type: task
Status: resolved
Blocked by: None

## Question

Which controls are guaranteed by the organization, which may Telltale rely on, and which remain unknown? This is a human policy check, not a request to configure the laptop. Assume only standard user access throughout. Confirm what is already available without elevation, including whether that user can create and run a scheduled task under the enrolled identity. Consulting an administrator about policy does not imply access to administrator privileges or an administrator performing setup.

Obtain only non-sensitive conclusions from approved administrators or policy: disk encryption when offline, permitted non-synced per-user storage, inherited permissions and scheduled identity, Credential Manager availability and DPAPI restrictions, backup/restore custody, retention and erasure obligations, allowed authentication methods, package sources, native code and signing requirements. Distinguish required policy from an observation on a single laptop. Use the [connected checklist](../../../docs/runbooks/connected-environment-checklist.md) for what was not yet verified.

Record each category as guaranteed, disallowed, optional or unknown, with the kind of authority and who must settle an unknown. No machine inventories, policy documents, organization identifiers, paths, tokens or real data here. If operational verification becomes necessary, follow [research spike rules](../../../docs/agents/research-spikes.md) and keep details in the connected environment. Do not change any controls.

## Answer

**Planning result, 2026-12-11.** The owner has no confirmed organizational policy conclusions yet. Standard Windows user access only is an owner constraint, not evidence that a particular capability is available. Plan conditionally. No control below is known to be guaranteed, disallowed or optional by policy. Unknown means neither approved nor prohibited. This resolves the inventory for planning, not a deployment approval.

### Evidence and limits

- [First real run in a connected environment](../../jira-flow-report/issues/13-first-real-run-in-a-connected-environment.md) records a working Windows build, Credential Manager use and a successful Jira run through the proxy. A disposable vault check observed missing-entry error 1168 and successful write and read-back. It did not establish behavior under a policy refusal, native buffer cleanup or console paste handling. Error 1312 alone would not establish a policy ban ([credential research](../research/authentication-options.md)).
- The [connected checklist](../../../docs/runbooks/connected-environment-checklist.md) records prior host reads and an upgrade. Neither success nor a local backup made during an upgrade establishes approved grants, recovery custody, standard-user installation rights or unattended access. No new checks ran.
- The [laptop design](../../../docs/context/system-design.md#host-and-operations-laptop-phase) makes manual runs first-class. [Who authorizes a credential destination?](02-destination-trust.md#answer) requires the same enrolled identity for a scheduled run. Neither assumes permission to create a task.

### Human checklist before relying on a control

Ask the relevant policy owner for a disposition (guaranteed, disallowed, optional or unknown) and the kind of authority (approved policy or administrator confirmation). The roles below are suggested contacts, not claims about how the organization is staffed. Return only non-sensitive conclusions, not policy text, identifiers or machine details.

| Control | Policy status | Who can settle it and what to confirm |
| --- | --- | --- |
| Offline disk protection | Unknown | Endpoint security: is encryption enforced for the storage used by the workspace, temporary files and local copies? Do not infer backup protection. |
| Per-user storage and synchronization | Unknown | Endpoint management: is a local, non-synced, non-redirected workspace permitted for these data and reports? |
| Inherited access and enrollment | Unknown | Endpoint management: which inherited access is permitted, and can a standard user verify the root and restrict access without elevation? |
| Scheduled identity | Unknown | Endpoint management: may the enrolled user create and run a non-elevated task, and under which sign-in conditions are the profile, vault and proxy available? Manual runs remain available by design. |
| Credential Manager | Unknown | Endpoint security: are per-user generic entries permitted, including for the intended sign-in mode? |
| DPAPI | Unknown | Endpoint security: is user-scoped protected storage allowed for secrets and approval records, and what restrictions apply to recovery? Do not assume a fallback is permitted. |
| Backup and restore custody | Unknown | Backup and security owners: which copies are allowed, who may restore them and how is recovery material held separately? |
| Retention and erasure | Unknown | Records and data owners: which obligations apply to raw and derived data, reports, diagnostic captures, temporary files and backups, including after restore? |
| Authentication and permissions | Unknown | Identity and source administrators: which credentials, read grants, renewal methods and endpoints are authorized per source, including discovery and unattended use? |
| Proxy and certificate trust | Unknown | Network security: is the existing system route and OS trust available in each intended execution context? No bypass or machine-wide change. |
| Package sources | Unknown | Build and security owners: which feeds, restore and audit routes may be used behind the proxy? |
| Native code | Unknown | Application control: may the standard user run the published application and load its native dependencies, including any replacement SQLite provider? |
| Signing and distribution | Unknown | Release and application control: what signing, publisher, install and update requirements apply to a user-level deployment? |

### What this blocks

- **Planning can continue.** Compare user-level alternatives without assuming that the observed laptop configuration is a guarantee. Do not choose an administrator-installed workaround, infer approval from a successful test or invent retention and recovery rules.
- **Delivery depends on the affected controls.** Before relying on a control, obtain its disposition and independently exercise the chosen path as a standard user with disposable synthetic fixtures. Check install/update and native loading, directory identity and access, protected storage and refusal, and recovery as applicable. Check scheduled execution separately before enabling it; lack of scheduling alone does not block manual use. No unprotected secret fallback, unapproved authentication, automatic reset or assumed right to copy or erase data.
- If a required capability is unavailable or cannot be verified, use a verified permitted alternative or block the affected rollout. Revisit the relevant planning question when policy is supplied or a check contradicts an assumption. A concrete incompatibility without a covered alternative warrants a new question on the map. Keep any operational verification in the connected environment under the [research rules](../../../docs/agents/research-spikes.md).
