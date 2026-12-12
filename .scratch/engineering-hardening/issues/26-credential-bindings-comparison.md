# Does CsWin32 improve the Windows credential bindings enough to replace the declarations?

Type: prototype
Blocked by: 04, 05

## Question

Use [Which supported credentials and Windows bindings preserve the required behavior?](04-authentication-options.md#answer) for the source comparison and [How should secrets be provisioned, rotated and recovered?](05-secret-lifecycle.md#answer) for the agreed lifecycle (D171).

Compare the retained interop in `src/Telltale.Cli/ICredentialVault.cs` with CsWin32 for a single operation table: read, write, explicit local deletion and release. Which declarations, lifetime handling and failure branches actually disappear, and which remain Telltale's responsibility? The owner wants this comparison before selecting bindings, not automatic adoption. Exclude the reviewed higher-level wrapper: it loses native read errors.

Start with a throwaway side-by-side call and ownership table for the owner, using the current source, published generator documentation and available generated examples. Label any example from another version or project. No install, package restore, production change or live vault access while charting. If exact generated output is not available, distinguish the planning choice from the build and Windows checks required before adoption. Do not claim parity on the strength of an example.

Compare Unicode entry points, immediate last-error capture, missing versus inaccessible versus corrupt, 2,560-byte limit, invalid UTF-16, local per-user persistence, buffer ownership, failure after allocation or during copy, clearing and exactly-once release. Include deletion failure after local revocation. Identify the same fake-vault checks for both paths. What changes for .NET 11, warnings as errors, platform guards, unsafe build settings, transitive build assets and non-Windows tests? Compare maintained declarations, not just line counts. Keep expiry, approval and rotation policy outside the bindings.

Record a technical preference and reason, evidence still needed on a standard Windows account, fallback if a gate fails and a trigger for revisiting any deferral. The final release decision belongs to the package review.
