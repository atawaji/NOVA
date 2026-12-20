# C# Engineering Standard

C# is the primary host and control-plane language. Use nullable reference types, async APIs for I/O, cancellation tokens, dependency injection at composition roots, immutable request/result DTOs where practical, explicit error types, and clear project boundaries.

Do not embed large PowerShell scripts in C# strings. Store scripts as versioned module assets and invoke named functions through the host abstraction. Do not let view models call Windows APIs or script hosts directly; route through application services and capability execution.

All public interfaces require XML documentation or linked contract docs. Avoid service-locator patterns outside composition. Do not block UI threads. All long-running operations expose progress and cancellation. Avoid logging secrets or full user content. Use architecture tests to prevent layer violations.
