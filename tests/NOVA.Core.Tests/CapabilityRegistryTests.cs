using System.Text;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Capabilities;
using NOVA.Core.Activity;
using NOVA.Core.Capabilities;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class CapabilityRegistryTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "NOVA.Core.Tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _manifestDirectory;

    public CapabilityRegistryTests()
    {
        _manifestDirectory = Path.Combine(_directory, "capabilities");
        Directory.CreateDirectory(_manifestDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void BuiltInCapabilitiesResolveOnValidatedWindowsX64Environment()
    {
        var environment = new CapabilityRuntimeEnvironment(
            CapabilityPlatform.Windows,
            new Version(10, 0, 26300),
            CapabilityArchitecture.X64);
        var registry = new CapabilityRegistry(_manifestDirectory, environment: environment);

        var result = registry.Resolve("system.info.read", "1.0.0");

        Assert.Equal(CapabilityResolutionStatus.Resolved, result.Status);
        Assert.True(result.IsResolved);
        Assert.Equal("capability_resolved", result.ReasonCode);
        Assert.NotNull(result.Descriptor);
        Assert.Equal(CapabilityRiskLevel.ReadOnly, result.Descriptor.Risk);
        Assert.Equal(8, registry.GetSnapshot().Entries.Count);
    }

    [Fact]
    public void UnknownCapabilityIsNotFoundAndUnknownVersionIsVersionMismatch()
    {
        var environment = new CapabilityRuntimeEnvironment(
            CapabilityPlatform.Windows,
            new Version(10, 0, 26300),
            CapabilityArchitecture.X64);
        var registry = new CapabilityRegistry(_manifestDirectory, environment: environment);

        var missing = registry.Resolve("missing.capability");
        var wrongVersion = registry.Resolve("system.info.read", "2.0.0");

        Assert.Equal(CapabilityResolutionStatus.NotFound, missing.Status);
        Assert.False(missing.IsResolved);
        Assert.Null(missing.Descriptor);
        Assert.Equal("capability_not_found", missing.ReasonCode);

        Assert.Equal(CapabilityResolutionStatus.VersionMismatch, wrongVersion.Status);
        Assert.False(wrongVersion.IsResolved);
        Assert.Null(wrongVersion.Descriptor);
        Assert.Equal("capability_version_mismatch", wrongVersion.ReasonCode);
    }

    [Fact]
    public void CompatibilityChecksPlatformVersionAndArchitecture()
    {
        var windows = new CapabilityRuntimeEnvironment(
            CapabilityPlatform.Windows,
            new Version(10, 0, 26300),
            CapabilityArchitecture.X64);

        var linux = new CapabilityRegistry(
            _manifestDirectory,
            environment: windows with { Platform = CapabilityPlatform.Linux });
        var oldWindows = new CapabilityRegistry(
            _manifestDirectory,
            environment: windows with { PlatformVersion = new Version(10, 0, 100) });
        var x86 = new CapabilityRegistry(
            _manifestDirectory,
            environment: windows with { Architecture = CapabilityArchitecture.X86 });
        var compatible = new CapabilityRegistry(_manifestDirectory, environment: windows);

        Assert.Equal(CapabilityResolutionStatus.Incompatible, linux.Resolve("system.info.read").Status);
        Assert.Equal(
            "capability_incompatible_platform",
            linux.Resolve("system.info.read").ReasonCode);
        Assert.Equal(CapabilityResolutionStatus.Incompatible, oldWindows.Resolve("system.info.read").Status);
        Assert.Equal(
            "capability_incompatible_version",
            oldWindows.Resolve("system.info.read").ReasonCode);
        Assert.Equal(CapabilityResolutionStatus.Incompatible, x86.Resolve("system.info.read").Status);
        Assert.Equal(
            "capability_incompatible_architecture",
            x86.Resolve("system.info.read").ReasonCode);
        Assert.Equal(CapabilityResolutionStatus.Resolved, compatible.Resolve("system.info.read").Status);
    }

    [Fact]
    public async Task DeclarativeManifestLoadsAndResolvesWithDependencies()
    {
        WriteManifest("dependencies.json", Manifest(
            ReadOnlyCapability("demo.base", "demo.adapters.base"),
            ReadOnlyCapability("demo.feature", "demo.adapters.feature", dependencies: ["demo.base"])));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.True(load.Success);
        Assert.Equal(8, load.BuiltInCount);
        Assert.Equal(2, load.ManifestCapabilityCount);
        Assert.Equal(10, load.RegisteredCount);
        Assert.Equal(0, load.RejectedManifestCount);
        Assert.Empty(load.Issues);

        var resolved = registry.Resolve("demo.feature", "1.0.0");
        Assert.True(resolved.IsResolved);
        Assert.Equal("demo.adapters.feature", resolved.Descriptor!.ImplementationReference);
        Assert.Equal(["demo.base"], resolved.Descriptor.Dependencies);

        var snapshot = registry.GetSnapshot();
        Assert.Contains(snapshot.Entries, entry => entry.Descriptor.Id == "demo.feature"
            && entry.Source == "dependencies.json");
    }

    [Fact]
    public async Task DisabledCapabilityCannotBeResolved()
    {
        WriteManifest("disabled.json", ValidManifestDocument(ReadOnlyCapability(
            "demo.disabled",
            "demo.adapters.disabled",
            enabled: false)));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();
        var result = registry.Resolve("demo.disabled");

        Assert.True(load.Success);
        Assert.Equal(1, load.DisabledCount);
        Assert.Equal(CapabilityResolutionStatus.Disabled, result.Status);
        Assert.False(result.IsResolved);
        Assert.Null(result.Descriptor);
        Assert.Equal("capability_disabled", result.ReasonCode);
    }

    [Fact]
    public async Task DependencyThatIsDisabledOrIncompatibleMakesCapabilityIncompatible()
    {
        var disabledBase = ReadOnlyCapability(
            "demo.disabled.base",
            "demo.adapters.disabled.base",
            enabled: false);
        var dependent = ReadOnlyCapability(
            "demo.dependent",
            "demo.adapters.dependent",
            dependencies: ["demo.disabled.base"]);
        WriteManifest("chain.json", Manifest(disabledBase, dependent));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());
        await registry.LoadManifestsAsync();

        var result = registry.Resolve("demo.dependent");

        Assert.Equal(CapabilityResolutionStatus.Incompatible, result.Status);
        Assert.Equal("capability_dependency_unavailable", result.ReasonCode);

        var linuxBase = ReadOnlyCapability(
            "demo.windows.base",
            "demo.adapters.windows.base",
            platform: "Windows");
        var linuxDependent = ReadOnlyCapability(
            "demo.any.feature",
            "demo.adapters.any.feature",
            dependencies: ["demo.windows.base"]);
        WriteManifest("platform-chain.json", Manifest(linuxBase, linuxDependent));
        var linuxRegistry = new CapabilityRegistry(
            _manifestDirectory,
            environment: WindowsX64() with { Platform = CapabilityPlatform.Linux });
        await linuxRegistry.LoadManifestsAsync();

        var linuxResult = linuxRegistry.Resolve("demo.any.feature");

        Assert.Equal(CapabilityResolutionStatus.Incompatible, linuxResult.Status);
        Assert.Equal("capability_dependency_unavailable", linuxResult.ReasonCode);
    }

    [Fact]
    public async Task ManifestWithUnknownDependencyIsRejectedWhileValidManifestStillLoads()
    {
        WriteManifest("unknown-dependency.json", ValidManifestDocument(ReadOnlyCapability(
            "demo.broken",
            "demo.adapters.broken",
            dependencies: ["demo.missing"])));
        WriteManifest("valid.json", ValidManifestDocument(ReadOnlyCapability(
            "demo.valid",
            "demo.adapters.valid")));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.False(load.Success);
        Assert.Equal(1, load.RejectedManifestCount);
        Assert.Equal(1, load.ManifestCapabilityCount);
        Assert.Equal(CapabilityResolutionStatus.NotFound, registry.Resolve("demo.broken").Status);
        Assert.True(registry.Resolve("demo.valid").IsResolved);
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.unknown_dependency"
            && issue.Source == "unknown-dependency.json");
    }

    [Fact]
    public async Task ManifestWithDependencyCycleIsRejected()
    {
        var first = ReadOnlyCapability("demo.a", "demo.adapters.a", dependencies: ["demo.b"]);
        var second = ReadOnlyCapability("demo.b", "demo.adapters.b", dependencies: ["demo.a"]);
        WriteManifest("cycle.json", Manifest(first, second));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.False(load.Success);
        Assert.Equal(1, load.RejectedManifestCount);
        Assert.Equal(0, load.ManifestCapabilityCount);
        Assert.Equal(CapabilityResolutionStatus.NotFound, registry.Resolve("demo.a").Status);
        Assert.Contains(load.Issues, issue => issue.Code == "manifest.dependency_cycle");
    }

    [Fact]
    public async Task DuplicateIdsAreRejectedAcrossBuiltInsManifestsAndWithinManifest()
    {
        WriteManifest(
            "a-first.json",
            Manifest(
                ReadOnlyCapability("demo.duplicate", "demo.adapters.one"),
                ReadOnlyCapability("demo.duplicate", "demo.adapters.two")));
        WriteManifest(
            "b-second.json",
            ValidManifestDocument(ReadOnlyCapability("demo.duplicate", "demo.adapters.three")));
        WriteManifest(
            "c-builtin.json",
            ValidManifestDocument(ReadOnlyCapability("system.info.read", "demo.adapters.copy")));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.False(load.Success);
        Assert.Equal(2, load.RejectedManifestCount);
        Assert.Equal(1, load.ManifestCapabilityCount);
        Assert.Equal(9, load.RegisteredCount);
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.duplicate_id" && issue.Source == "a-first.json");
        Assert.DoesNotContain(load.Issues, issue => issue.Source == "b-second.json");
        Assert.Equal("demo.adapters.three", registry.Resolve("demo.duplicate").Descriptor!.ImplementationReference);
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.duplicate_id" && issue.Source == "c-builtin.json");
        Assert.Equal("windows.system.info", registry.Resolve("system.info.read").Descriptor!.ImplementationReference);
    }

    [Fact]
    public async Task MalformedSchemaEnumAndUnknownFieldsAreRejected()
    {
        WriteManifest("malformed.json", "{ not valid json");
        WriteManifest(
            "unknown-field.json",
            """
            {
              "schemaVersion": "1",
              "capabilities": [
                {
                  "id": "demo.unknown",
                  "version": "1.0.0",
                  "displayName": "Unknown",
                  "description": "Has an unknown field.",
                  "category": "Demo",
                  "requiredPermissions": ["demo.unknown"],
                  "implementationReference": "demo.adapters.unknown",
                  "risk": "ReadOnly",
                  "timeoutSeconds": 5,
                  "verificationStrategy": "Verified.",
                  "command": "evil.exe"
                }
              ]
            }
            """);
        WriteManifest(
            "bad-enum.json",
            """
            {
              "schemaVersion": "1",
              "capabilities": [
                {
                  "id": "demo.bad-enum",
                  "version": "1.0.0",
                  "displayName": "Bad enum",
                  "description": "Uses an unsupported risk.",
                  "category": "Demo",
                  "requiredPermissions": ["demo.bad-enum"],
                  "implementationReference": "demo.adapters.enum",
                  "risk": 7,
                  "timeoutSeconds": 5,
                  "verificationStrategy": "Verified."
                }
              ]
            }
            """);
        WriteManifest(
            "wrong-schema.json",
            """
            {
              "schemaVersion": "2",
              "capabilities": []
            }
            """);
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.False(load.Success);
        Assert.Equal(4, load.RejectedManifestCount);
        Assert.Equal(0, load.ManifestCapabilityCount);
        Assert.Equal(8, load.RegisteredCount);
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.invalid_json" && issue.Source == "malformed.json");
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.invalid_json" && issue.Source == "unknown-field.json");
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.invalid_json" && issue.Source == "bad-enum.json");
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.unsupported_schema" && issue.Source == "wrong-schema.json");
    }

    [Fact]
    public async Task MaliciousManifestValuesAreRejectedWithoutEchoingContent()
    {
        const string secret = "SUPER_SECRET_MARKER_TOKEN_12345";
        WriteManifest(
            "traversal-id.json",
            ValidManifestDocument(ReadOnlyCapability(
                "../" + secret,
                "demo.adapters.safe")));
        WriteManifest(
            "traversal-reference.json",
            ValidManifestDocument(ReadOnlyCapability(
                "demo.traversal",
                "..\\..\\" + secret)));
        WriteManifest(
            "unconfirmed-risk.json",
            """
            {
              "schemaVersion": "1",
              "capabilities": [
                {
                  "id": "demo.side-effect",
                  "version": "1.0.0",
                  "displayName": "Side effect",
                  "description": "Side effect without confirmation.",
                  "category": "Demo",
                  "implementationKind": "PowerShell",
                  "implementationReference": "demo.adapters.side-effect",
                  "timeoutSeconds": 5,
                  "risk": "HighImpact",
                  "requiresConfirmation": false,
                  "requiredPermissions": ["demo.side-effect"],
                  "verificationStrategy": "Verified."
                }
              ]
            }
            """);
        WriteManifest(
            "restricted-enabled.json",
            """
            {
              "schemaVersion": "1",
              "capabilities": [
                {
                  "id": "demo.restricted",
                  "version": "1.0.0",
                  "displayName": "Restricted",
                  "description": "Restricted capabilities must be disabled.",
                  "category": "Demo",
                  "implementationKind": "CSharp",
                  "implementationReference": "demo.adapters.restricted",
                  "timeoutSeconds": 5,
                  "risk": "Restricted",
                  "requiresConfirmation": true,
                  "requiredPermissions": ["demo.restricted"],
                  "verificationStrategy": "Verified."
                }
              ]
            }
            """);
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();
        var serializedIssues = string.Join(
            "\n",
            load.Issues.Select(issue => $"{issue.Code}|{issue.Message}|{issue.Source}|{issue.CapabilityId}"));

        Assert.False(load.Success);
        Assert.Equal(4, load.RejectedManifestCount);
        Assert.Equal(0, load.ManifestCapabilityCount);
        Assert.Contains(load.Issues, issue => issue.Code == "capability.invalid_id");
        Assert.Contains(load.Issues, issue => issue.Code == "capability.invalid_implementation_reference");
        Assert.Contains(load.Issues, issue => issue.Code == "capability.confirmation_required");
        Assert.Contains(load.Issues, issue => issue.Code == "capability.restricted_must_be_disabled");
        Assert.DoesNotContain(secret, serializedIssues, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, load.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OversizedInvalidUtf8AndNonJsonFilesAreRejectedSafely()
    {
        var oversized = new string(' ', CapabilityContract.MaxManifestBytes + 100);
        File.WriteAllText(Path.Combine(_manifestDirectory, "oversized.json"), oversized);
        File.WriteAllBytes(
            Path.Combine(_manifestDirectory, "invalid-utf8.json"),
            [0x7B, 0x22, 0xFF, 0xFE, 0x22, 0x7D]);
        File.WriteAllText(Path.Combine(_manifestDirectory, "ignored.txt"), "not a manifest");
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.False(load.Success);
        Assert.Equal(2, load.RejectedManifestCount);
        Assert.Equal(0, load.ManifestCapabilityCount);
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.too_large" && issue.Source == "oversized.json");
        Assert.Contains(load.Issues, issue =>
            issue.Code == "manifest.invalid_encoding" && issue.Source == "invalid-utf8.json");
        Assert.DoesNotContain(load.Issues, issue => issue.Source == "ignored.txt");
    }

    [Fact]
    public async Task MalformedCapabilityFieldsAreRejected()
    {
        WriteManifest(
            "bad-fields.json",
            """
            {
              "schemaVersion": "1",
              "capabilities": [
                {
                  "id": "demo.bad-fields",
                  "version": "1",
                  "displayName": "",
                  "description": "Bad version and missing fields.",
                  "category": "Demo",
                  "implementationKind": "CSharp",
                  "implementationReference": "demo.adapters.bad",
                  "timeoutSeconds": 0,
                  "risk": "ReadOnly",
                  "requiredPermissions": ["Not A Permission"],
                  "verificationStrategy": "",
                  "inputs": [
                    { "name": "count", "type": "Integer", "required": true, "minimum": 10, "maximum": 1 }
                  ]
                }
              ]
            }
            """);
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.False(load.Success);
        Assert.Equal(1, load.RejectedManifestCount);
        Assert.Contains(load.Issues, issue => issue.Code == "capability.invalid_version");
        Assert.Contains(load.Issues, issue => issue.Code == "capability.missing_field");
        Assert.Contains(load.Issues, issue => issue.Code == "capability.invalid_timeout");
        Assert.Contains(load.Issues, issue => issue.Code == "capability.invalid_permissions");
        Assert.Contains(load.Issues, issue => issue.Code == "capability.invalid_input");
    }

    [Fact]
    public async Task ReloadAtomicallyReflectsManifestDirectoryChanges()
    {
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());
        WriteManifest(
            "demo.json",
            ValidManifestDocument(ReadOnlyCapability("demo.reload", "demo.adapters.reload")));

        var initial = await registry.LoadManifestsAsync();
        Assert.True(initial.Success);
        Assert.True(registry.Resolve("demo.reload").IsResolved);

        File.Delete(Path.Combine(_manifestDirectory, "demo.json"));
        var afterDelete = await registry.LoadManifestsAsync();

        Assert.True(afterDelete.Success);
        Assert.Equal(0, afterDelete.ManifestCapabilityCount);
        Assert.Equal(CapabilityResolutionStatus.NotFound, registry.Resolve("demo.reload").Status);

        WriteManifest(
            "replacement.json",
            ValidManifestDocument(ReadOnlyCapability("demo.replacement", "demo.adapters.replacement")));
        var afterAdd = await registry.LoadManifestsAsync();

        Assert.True(afterAdd.Success);
        Assert.True(registry.Resolve("demo.replacement").IsResolved);
        Assert.Equal(1, registry.GetSnapshot().Entries.Count(entry =>
            entry.Source == "replacement.json"));
    }

    [Fact]
    public async Task MissingManifestDirectoryIsTreatedAsEmptyAndNonDirectoryPathFails()
    {
        var missingRegistry = new CapabilityRegistry(
            Path.Combine(_directory, "not-created"),
            environment: WindowsX64());
        var missingLoad = await missingRegistry.LoadManifestsAsync();

        Assert.True(missingLoad.Success);
        Assert.Equal(8, missingLoad.RegisteredCount);
        Assert.Equal(0, missingLoad.RejectedManifestCount);

        var filePath = Path.Combine(_directory, "not-a-directory.txt");
        File.WriteAllText(filePath, "x");
        var invalidRegistry = new CapabilityRegistry(filePath, environment: WindowsX64());
        var invalidLoad = await invalidRegistry.LoadManifestsAsync();

        Assert.False(invalidLoad.Success);
        Assert.Equal(1, invalidLoad.RejectedManifestCount);
        Assert.Contains(invalidLoad.Issues, issue => issue.Code == "manifest.directory_invalid");
    }

    [Fact]
    public async Task ActivityRecordsPrivacyMinimizedLoadEventsAndRejectedManifests()
    {
        const string secret = "SECRET_MARKER_INVALID_JSON_999";
        WriteManifest("bad.json", "{ " + secret);
        WriteManifest(
            "good.json",
            ValidManifestDocument(ReadOnlyCapability("demo.audited", "demo.adapters.audited")));
        var activity = new RecordingActivityService();
        var registry = new CapabilityRegistry(_manifestDirectory, activity, WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.False(load.Success);
        Assert.Equal(2, activity.Drafts.Count);
        Assert.Contains(activity.Drafts, draft =>
            draft.Category == "capabilities"
            && draft.Action == "capabilities.registry.loaded"
            && draft.Metadata!.ContainsKey("rejectedManifestCount"));
        var rejected = Assert.Single(activity.Drafts, draft =>
            draft.Action == "capabilities.manifest.rejected");
        Assert.Equal("bad.json", rejected.TargetSummary);
        Assert.Equal("manifest.invalid_json", rejected.Metadata!["issueCode"]);

        var concatenated = string.Join(
            "\n",
            activity.Drafts.Select(draft =>
                $"{draft.TargetSummary}|{string.Join(";", (draft.Metadata ?? new Dictionary<string, string>()).Values)}"));
        Assert.DoesNotContain(secret, concatenated, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, load.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActivityFailureDoesNotBreakManifestLoading()
    {
        WriteManifest(
            "good.json",
            ValidManifestDocument(ReadOnlyCapability("demo.safe", "demo.adapters.safe")));
        var registry = new CapabilityRegistry(
            _manifestDirectory,
            new ThrowingActivityService(),
            WindowsX64());

        var load = await registry.LoadManifestsAsync();

        Assert.True(load.Success);
        Assert.True(registry.Resolve("demo.safe").IsResolved);
    }

    [Fact]
    public async Task ConcurrentResolutionAndReloadsRemainConsistent()
    {
        WriteManifest(
            "good.json",
            ValidManifestDocument(ReadOnlyCapability("demo.concurrent", "demo.adapters.concurrent")));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());
        await registry.LoadManifestsAsync();

        var reloads = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(async () =>
            {
                for (var i = 0; i < 5; i++)
                {
                    var load = await registry.LoadManifestsAsync();
                    Assert.True(load.Success);
                }
            }));
        var resolutions = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() =>
            {
                for (var i = 0; i < 100; i++)
                {
                    var resolved = registry.Resolve("demo.concurrent");
                    Assert.True(resolved.IsResolved);
                    var snapshot = registry.GetSnapshot();
                    Assert.NotNull(snapshot);
                }
            }));

        await Task.WhenAll(reloads.Concat(resolutions));

        Assert.True(registry.Resolve("system.info.read").IsResolved);
        Assert.True(registry.Resolve("demo.concurrent").IsResolved);
    }

    [Fact]
    public async Task CancelledLoadDoesNotReplaceSnapshot()
    {
        WriteManifest(
            "good.json",
            ValidManifestDocument(ReadOnlyCapability("demo.cancel", "demo.adapters.cancel")));
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());
        var loaded = await registry.LoadManifestsAsync();
        Assert.True(loaded.Success);

        File.Delete(Path.Combine(_manifestDirectory, "good.json"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => registry.LoadManifestsAsync(cancellation.Token));
        Assert.True(registry.Resolve("demo.cancel").IsResolved);
    }

    [Fact]
    public void BuiltInCatalogMetadataIsInternallyConsistent()
    {
        var registry = new CapabilityRegistry(_manifestDirectory, environment: WindowsX64());

        foreach (var entry in registry.GetSnapshot().Entries)
        {
            var descriptor = entry.Descriptor;
            var resolution = registry.Resolve(descriptor.Id, descriptor.Version);
            Assert.True(resolution.IsResolved, $"{descriptor.Id} should resolve: {resolution.ReasonCode}");
            Assert.NotEmpty(descriptor.RequiredPermissions);
            if (descriptor.Risk == CapabilityRiskLevel.ReadOnly)
            {
                Assert.False(descriptor.RequiresConfirmation);
            }
            else
            {
                Assert.True(descriptor.RequiresConfirmation);
            }

            Assert.InRange(descriptor.TimeoutSeconds, 1, CapabilityContract.MaxTimeoutSeconds);
        }
    }

    private static CapabilityRuntimeEnvironment WindowsX64() => new(
        CapabilityPlatform.Windows,
        new Version(10, 0, 26300),
        CapabilityArchitecture.X64);

    private void WriteManifest(string fileName, string json) =>
        File.WriteAllText(Path.Combine(_manifestDirectory, fileName), json, new UTF8Encoding(false));

    private static string Manifest(params object[] capabilities) =>
        ValidManifestDocument(capabilities);

    private static string ValidManifestDocument(params object[] capabilities)
    {
        var entries = string.Join(",\n", capabilities.Select(capability => capability is string text
            ? text
            : System.Text.Json.JsonSerializer.Serialize(capability)));
        return $$"""
        {
          "schemaVersion": "1",
          "capabilities": [
        {{entries}}
          ]
        }
        """;
    }

    private static object ReadOnlyCapability(
        string id,
        string implementationReference,
        bool enabled = true,
        string[]? dependencies = null,
        string platform = "Any") => new Dictionary<string, object?>
        {
            ["id"] = id,
            ["version"] = "1.0.0",
            ["displayName"] = "Demo capability",
            ["description"] = "Declarative demo metadata.",
            ["category"] = "Demo",
            ["enabled"] = enabled,
            ["implementationKind"] = "CSharp",
            ["implementationReference"] = implementationReference,
            ["timeoutSeconds"] = 5,
            ["supportsCancellation"] = true,
            ["isIdempotent"] = true,
            ["risk"] = "ReadOnly",
            ["requiresConfirmation"] = false,
            ["requiredPermissions"] = new[] { "demo.read" },
            ["dependencies"] = dependencies ?? [],
            ["compatibility"] = new Dictionary<string, object?>
            {
                ["platform"] = platform,
                ["architecture"] = "Any"
            },
            ["verificationStrategy"] = "The demo result is present.",
            ["inputs"] = Array.Empty<object>(),
            ["outputs"] = Array.Empty<object>()
        };

    private sealed class RecordingActivityService : IActivityService
    {
        public List<ActivityEventDraft> Drafts { get; } = [];

        public string LogFilePath => "memory";

        public Task<ActivityRecordResult> RecordAsync(
            ActivityEventDraft draft,
            CancellationToken cancellationToken = default)
        {
            Drafts.Add(draft);
            return Task.FromResult(new ActivityRecordResult(true, null, null));
        }

        public Task<ActivityPage> QueryAsync(
            ActivityQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ActivityPage([], 0, 0, false));

        public Task<DiagnosticExportPreview> GetExportPreviewAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticExportPreview(0, null, null, [], "redacted"));

        public Task<DiagnosticExportResult> ExportAsync(
            string destinationPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticExportResult(false, null, 0, "not supported"));
    }

    private sealed class ThrowingActivityService : IActivityService
    {
        public string LogFilePath => "memory";

        public Task<ActivityRecordResult> RecordAsync(
            ActivityEventDraft draft,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");

        public Task<ActivityPage> QueryAsync(
            ActivityQuery query,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");

        public Task<DiagnosticExportPreview> GetExportPreviewAsync(
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");

        public Task<DiagnosticExportResult> ExportAsync(
            string destinationPath,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");
    }
}
