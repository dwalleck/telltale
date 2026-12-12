# Which supported credentials and Windows bindings preserve the required behavior?

Type: research
Status: resolved
Blocked by: None

## Question

What is the least access each current collector can use, and which Windows credential adapters preserve Telltale's failure and cleanup semantics? Cite vendor documentation and versioned source; no sign-ins or live host calls.

Map actual Jira reads including bulk POST and internal development links, GitHub repository and optional team reads, and Azure DevOps threads, votes and commits to documented permissions. Compare restricted expiring credentials with GitHub App installation tokens and supported Entra alternatives. Separate cloud from enterprise/server limitations, scheduled renewal, proxy compatibility and undocumented endpoints; do not infer tenant policy from vendor support.

Compare retained interop with [CsWin32](https://www.nuget.org/packages/Microsoft.Windows.CsWin32) generated declarations and [the higher-level wrapper](https://www.nuget.org/packages/Meziantou.Framework.Win32.CredentialManager). The reviewed [wrapper source](https://github.com/meziantou/Meziantou.Framework/blob/e2954da7cfdf87176d53ed16341f0a54dd7a5ed8/src/Meziantou.Framework.Win32.CredentialManager/CredentialManager.cs#L52-L70) returned null on failed reads. Verify missing vs policy refusal vs other failures, local-machine persistence under the user, malformed UTF-16, byte limits, cleanup and .NET 11 build requirements. State separately what needs a Windows check; a generator does not settle key custody.

## Answer

[Collector permissions and Windows credential bindings](../research/authentication-options.md) maps the code to vendor scopes, renewal options, deployment limits and versioned interop sources. This resolves the documentation question, not tenant approval.

- Jira board discovery needs different OAuth scopes from sprint reads. The two read POSTs do not justify writes. No supported minimum was found for internal development links; prior successful reads do not establish gateway or scoped-token support.
- GitHub Cloud documents Pull requests: read for the repository calls including reopen events. Optional team membership adds organization Members: read. Azure DevOps documents Code: read for PR lists and commits, but the thread table does not establish whether that alone suffices. Do not infer a write grant.
- Retained interop and CsWin32 can keep native errors distinct. The reviewed wrapper returns null for all native read failures. Error 1312 alone does not prove policy refusal. No replacement is approved.

[Secret provisioning, rotation and recovery](05-secret-lifecycle.md) must settle access when a read-only grant is unconfirmed, renewal custody and credential compatibility. Before delivery, confirm deployment policy, exercise expiry and refusal with stubs and compare actual Windows error, byte and cleanup behavior using disposable entries. No connected checks ran.
