# What protection can encrypted SQLite provide on the supported deployment?

Type: research
Status: resolved
Blocked by: None

## Question

What does each option protect against: a lost locked device, a copied file, an exposed backup, another local user or a process already running as the authorized account? Do not conflate disk encryption, ACLs, database encryption and SQLite secure deletion.

Compare current `Microsoft.Data.Sqlite`, `Microsoft.Data.Sqlite.Core` with an appropriate SQLCipher provider (the review suggested `SQLitePCLRaw.bundle_e_sqlcipher`), and a supported vendor distribution. Check primary SQLite, Microsoft, SQLCipher and package sources for current support, licensing, maintenance, native packaging on managed Windows and .NET 11, and development-platform support. A connection-string password alone is not proof of encryption.

Check compatibility with SQLitePCL authorizer, STRICT, JSON and window functions, temporary tables, journal files, read-only connections, `secure_delete`, VACUUM, atomic migrations, backups, wrong/missing keys and provider verification. Identify what documentation cannot establish, especially plaintext remnants, restore on a replacement device and runtime cost. Return a cited matrix and candidate synthetic validation cases, not a provider selection or installation.

## Answer

[SQLite encryption on a managed laptop](../research/encryption-options.md) compares threats, distribution and licensing, file coverage, store contracts and synthetic recovery cases. Verified database encryption adds a barrier for a copied database or encrypted backup without its key. Disk encryption, ACLs and deletion address different risks. None reliably isolates an authorized process that can obtain the key.

The store requests no encryption. The suggested free SQLCipher bundle is unmaintained. Vendor SQLCipher and SourceGear SEE use different formats and activation paths; neither a password nor a successful open proves protection. SQLCipher journal page coverage does not cover arbitrary transient files, including possible TEMP spills. No vendor or risk acceptance is selected.

[The laptop protection decision](10-at-rest-protection.md) must reconcile this with policy, support terms and recovery custody. Before relying on a provider, verify the published binary, keyed and read-only paths, authorizer, SQL features, spill behavior and cost. [Cutover](11-cutover.md) needs interruption and replacement-device restore evidence with separate database key and hashing salt. A backfill is not proven equivalent.
