# Plugin and Extension System

Plugins are a later-phase feature. Initial extension model should prefer declarative capability manifests and reviewed PowerShell modules over arbitrary in-process assemblies.

A manifest declares ID, publisher, version, API compatibility, capabilities, schemas, permissions, risk, dependencies, supported OS, hashes/signature and update source. Installing a plugin does not grant permissions automatically. Each capability is separately enabled and reviewed.

Untrusted plugins must not run in the main process with ambient privileges. Evaluate a restricted worker process/container boundary appropriate to Windows. Define uninstall cleanup, data ownership, update rollback and compatibility policy before release. No plugin may silently add startup persistence, network listeners or privileged tasks.
