# Who authorizes a credential destination?

Type: grilling
Status: resolved
Blocked by: None

## Question

What independently authorizes the first and every later use of each secret, including `discover`, a changed base address, a new workspace and an unattended run?

`SecretInfo` uses fixed per-user targets. `SettingRules.SiteUrlProblem` requires HTTPS and rejects user information, but the editable URL selects where `HostClient` authenticates. A source mismatch check protects existing rows; it does not establish initial trust. GitHub checks the next page against its configured address. The production handler uses system proxy credentials and default redirect behavior.

Compare deployment-bound credential targets, an independently protected destination registry and managed allowlists. Set the granularity (origin, enterprise path, organization), treatment of query/fragment, first approval, revocation, changed destinations and migration of existing entries. Compare refusing redirects with validating each hop; do not assume redirects automatically forward Authorization. Preserve enterprise hosts, the intercepting proxy and OS trust without bypasses.

Define the observable refusal before any unauthorized authenticated request, and how a scheduled run recovers without a prompt. Use synthetic handlers for changed URLs, path prefixes and pagination. No real credentials or hostnames in the answer.

## Answer

**Owner decision D170, 2026-12-11.** The operator independently approves where each service credential may go. Configuration requests a destination; it cannot grant approval. Check all required approvals before collection, then check the actual destination and current approval at each send.

### Evidence from the tree

- [SecretInfo](../../../src/Telltale.Core/Secrets/SecretInfo.cs) names fixed per-user targets. [PipelineSession](../../../src/Telltale.Cli/Commands/PipelineSession.cs) reads configured credentials before opening the store. [JiraDiscovery](../../../src/Telltale.Collectors/Jira/JiraDiscovery.cs) reads its own pair outside that path. Neither lookup binds a credential to an independently approved site.
- [SettingRules](../../../src/Telltale.Core/Configuration/SettingRules.cs) checks HTTPS and user information, not approval. [GitHub settings](../../../src/Telltale.Core/Configuration/GitHubConfig.cs) can supply a default API base; [Azure DevOps settings](../../../src/Telltale.Core/Configuration/AdoConfig.cs) append the organization to the API base. Stored source checks protect continuity, not first use or a backfill.
- [HostClient](../../../src/Telltale.Collectors/Http/HostClient.cs) sets default authorization and tests a next page against the configured URI text. [AppServices](../../../src/Telltale.Cli/AppServices.cs) leaves redirects at their default. The [.NET handler evidence](../research/http-evidence.md) shows that automatic redirects clear Authorization but may replay a POST body on 307/308. A later fresh request can again carry default authorization. This is a design risk, not evidence of disclosure.

### Approval and enrollment

1. In a separate setup step the operator enters a destination verified through a trusted organizational source, not a confirmation of whatever a workspace, response or command line supplied. Protect the approval record independently of workspace files and bind network credential slots to the deployment, service and approved destination. A managed allowlist may narrow this authority; it cannot grant a missing approval. Requiring a central policy issuer is not a pilot prerequisite unless device policy demands it. Slot names alone do not control enrollment or revocation.
2. Enroll one active workspace per deployment, tied to the Windows user, laptop and verified directory identity, not merely a path or copied profile name. A copy, replacement or move is not enrolled automatically. Explicit re-enrollment retires the previous root. The scheduled job uses the same enrolled identity and root. This protects against misplaced or edited configuration, not arbitrary code running with the operator's privileges.
3. Scope Jira email and token together to the Jira site or tenant base, GitHub to its API base (including any enterprise prefix), Azure DevOps to its server base **and** organization or collection. Defaults need approval too. Board, project, repository and team selection within the approved base remains configuration, not a new grant. The hashing salt is local only and never goes on the wire.
4. A changed destination needs new approval and fresh provisioning, not automatic retargeting. Revocation disables local use; provider-side cancellation is separate. No fallback to, copying from or automatic deletion of old unbound network entries. Provision network credentials again before resuming collection. Preserve the original salt and continuity checks. No store reset, source reassignment or bypass of existing backfill rules follows from approval.

### Before and during a command

- Validate the effective workspace and every required binding **before reading network secrets, making any request or writing the store**. `discover` requires Jira alone, including first setup and `--site-url` overrides (D31 still supplies inputs, not authority). `backfill`, `sync` and `run` require Jira and every configured PR service. Offline `derive`, `report` and `query` need no network approval; workspace, salt and source rules still apply.
- Missing, unreadable, revoked or mismatched approval fails closed without a prompt, test request or automatic enrollment. Exit 1, identify the service or enrollment problem on stderr and direct the operator to correct configuration or verify and repeat setup before rerunning. Follow [What may a failed command disclose?](01-safe-diagnostics.md#answer) (D169): never print addresses, paths, tokens or remote text. A schedule may resume on the next invocation after repair.
- Match HTTPS, canonical host, effective port and exact base path by segments, not text prefix. Host case, a default port and a terminal directory slash can normalize; preserve path case and segment boundaries. Reject user information, query or fragment on a base, ambiguous escaping, traversal and separator tricks. Preserve legitimate escaped segments, enterprise subpaths and explicitly approved non-default ports. Do not infer approval for another subdomain, alias, gateway or token issuer.
- At the last application-controlled send, verify the fully resolved URI, service and still-active enrollment and approval, **including retries and every page**, before applying that service's authorization. Never switch grants or bases during a command. Allow operation-specific queries; resolve page references against the actual page. Only follow a next link for the same collection and operation, including the same resource and filters, with paging changes or a proven equivalent route. Unknown equivalence is a failed read, not end of list. Treat continuation tokens as opaque data, not destinations.
- Disable automatic redirects and cookies. Follow no redirect, even within the base. Do not retry a trust refusal or treat it as an individual item to skip. Keep explicit service authentication, the system proxy, Windows proxy credentials only for the proxy and OS certificate validation. No certificate exceptions. A legitimate redirect requires a verified canonical configuration, not an implicit hop.
- If trust changes after work starts, stop the affected read at the next send; an in-flight request cannot be recalled. Loss of workspace enrollment bars **all** further sends. Fail the command and preserve confirmed effects; independent approved work continues only where existing partial-failure rules allow. Never count a refused read as complete. Do not misdiagnose a local refusal as a proxy or credential rejection. D111 still governs genuine connection failures.

### Verification and delivery gates

Use a fake protected registry, vault with a read counter, recording HTTP handler and an independently inspected synthetic store. Check first `discover`, overrides, omitted defaults, backfill and scheduled execution. Change only the last configured host, remove approval, substitute a copied directory at the same path, change identity and offer only legacy slots. Require zero network credential reads for denied preflight, zero sends, no store creation or mutation, no discovery rewrite, safe output and exit 1. Prove positive cases use only the intended slots; exercise re-enrollment, revocation and successful recovery without changing the salt.

Check the final URI, method, body and authorization on every allowed send. Pair valid enterprise prefixes, escaped organization names and query-only pages with adjacent prefixes, changed ports or organizations, encoded separators, traversal, cross-resource links and redirects on GET and POST. Invalidate approval during a retry wait and between pages. Assert no disallowed send, no replay after redirects, correct partial status and no secret markers on either stream. Verify production handler settings separately: a stub replacing the handler cannot prove its redirect, cookie or proxy behavior.

Before rollout, verify protected binding storage, directory identity, scheduled access, proxy and OS trust under approved Windows policy with disposable fixtures. Rehearse interruption, reprovisioning downtime and legacy retirement before cutover. These are delivery gates, not claims of device approval. No live checks ran. Existing questions cover storage and renewal, workspace checks, transport parsing, collector outcomes and cutover. Reopen the redirect or equivalent-route policy only on concrete evidence that a required deployment cannot use the canonical route; do not silently relax it.
