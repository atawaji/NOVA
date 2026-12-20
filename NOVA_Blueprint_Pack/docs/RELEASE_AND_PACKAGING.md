# Release, Packaging and Updates

Evaluate MSIX as the primary Windows distribution format, including Windows App SDK dependencies, PowerShell runtime requirements, module asset deployment, app identity and update channels. A portable/developer build may exist for internal testing.

Release pipeline: restore pinned dependencies; build Release; run unit/integration/security tests; run PowerShell static analysis and Pester; verify script/module hashes; package; sign; install in clean test VM; smoke test; produce release notes and rollback plan.

Do not promise Windows 10 support until the exact OS edition/build and dependency matrix has been validated. Publish a support matrix and minimum PowerShell version. Updates must preserve user data and support recovery after interrupted installation.
