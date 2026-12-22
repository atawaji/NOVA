using System.Globalization;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Capabilities;
using NOVA.Core.Activity;

namespace NOVA.Core.Capabilities;

/// <summary>
/// Thread-safe capability registry. Built-in metadata is validated at construction;
/// declarative manifests are loaded atomically and only registered, enabled,
/// compatible capabilities with available dependencies can be resolved. The registry
/// never executes a capability or writes files.
/// </summary>
public sealed class CapabilityRegistry : ICapabilityRegistry
{
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly IActivityService? _activity;
    private readonly TimeProvider _timeProvider;
    private readonly IReadOnlyList<CapabilityRegistration> _builtIns;
    private volatile RegistryState _state;

    /// <summary>Creates a capability registry.</summary>
    /// <param name="manifestDirectory">Directory scanned for declarative manifest files.</param>
    /// <param name="activity">Optional activity service for privacy-minimized registry events.</param>
    /// <param name="environment">Optional environment override for compatibility checks.</param>
    /// <param name="timeProvider">Optional clock for deterministic testing.</param>
    /// <param name="builtIns">
    /// Optional built-in registrations; when omitted the default catalog is used.
    /// </param>
    public CapabilityRegistry(
        string manifestDirectory,
        IActivityService? activity = null,
        CapabilityRuntimeEnvironment? environment = null,
        TimeProvider? timeProvider = null,
        IEnumerable<CapabilityRegistration>? builtIns = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestDirectory);

        ManifestDirectory = Path.GetFullPath(manifestDirectory);
        _activity = activity;
        _timeProvider = timeProvider ?? TimeProvider.System;
        Environment = environment ?? CapabilityRuntimeEnvironment.Current;

        var registrations = (builtIns ?? BuiltInCapabilityCatalog.Create()).ToArray();
        ValidateBuiltIns(registrations);
        _builtIns = registrations;

        var snapshot = new CapabilityRegistrySnapshot(
            CapabilityContract.RegistrySchemaVersion,
            ManifestDirectory,
            _timeProvider.GetUtcNow(),
            _builtIns.OrderBy(entry => entry.Descriptor.Id, StringComparer.Ordinal).ToArray(),
            Array.Empty<CapabilityManifestIssue>());
        _state = new RegistryState(snapshot);
    }

    /// <inheritdoc />
    public string ManifestDirectory { get; }

    /// <inheritdoc />
    public CapabilityRuntimeEnvironment Environment { get; }

    /// <inheritdoc />
    public CapabilityResolutionResult Resolve(string capabilityId, string? version = null)
    {
        var state = _state;
        if (string.IsNullOrWhiteSpace(capabilityId)
            || !state.ById.TryGetValue(capabilityId, out var entry))
        {
            return new CapabilityResolutionResult(
                CapabilityResolutionStatus.NotFound,
                capabilityId ?? string.Empty,
                version,
                null,
                "capability_not_found",
                "The capability is not registered.");
        }

        return ResolveEntry(entry, version, state, new HashSet<string>(StringComparer.Ordinal));
    }

    /// <inheritdoc />
    public CapabilityRegistrySnapshot GetSnapshot() => _state.Snapshot;

    /// <inheritdoc />
    public async Task<CapabilityRegistryLoadResult> LoadManifestsAsync(
        CancellationToken cancellationToken = default)
    {
        await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var builtInDictionary = _builtIns.ToDictionary(
                entry => entry.Descriptor.Id,
                StringComparer.Ordinal);
            var outcome = await CapabilityManifestLoader
                .LoadAsync(ManifestDirectory, builtInDictionary, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            var entries = _builtIns
                .Concat(outcome.Entries)
                .OrderBy(entry => entry.Descriptor.Id, StringComparer.Ordinal)
                .ToArray();
            var issues = outcome.Issues.ToArray();
            var success = !issues.Any(issue => issue.Severity == CapabilityManifestIssueSeverity.Error);
            var disabledCount = entries.Count(entry => !entry.IsEnabled);
            var message = success
                ? $"Loaded {entries.Length} capabilities ({_builtIns.Count} built-in, {outcome.Entries.Count} from manifests)."
                : $"Loaded {entries.Length} capabilities; {outcome.RejectedManifestCount} manifest(s) were rejected due to validation errors.";

            var snapshot = new CapabilityRegistrySnapshot(
                CapabilityContract.RegistrySchemaVersion,
                ManifestDirectory,
                _timeProvider.GetUtcNow(),
                entries,
                issues);
            _state = new RegistryState(snapshot);

            var result = new CapabilityRegistryLoadResult(
                success,
                _builtIns.Count,
                outcome.Entries.Count,
                entries.Length,
                disabledCount,
                outcome.RejectedManifestCount,
                issues,
                message);

            await RecordActivitySafeAsync(result).ConfigureAwait(false);
            return result;
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private CapabilityResolutionResult ResolveEntry(
        CapabilityRegistration entry,
        string? requestedVersion,
        RegistryState state,
        HashSet<string> visiting)
    {
        var descriptor = entry.Descriptor;
        if (requestedVersion is not null
            && !string.Equals(requestedVersion, descriptor.Version, StringComparison.Ordinal))
        {
            return ResolutionFailure(
                CapabilityResolutionStatus.VersionMismatch,
                descriptor.Id,
                requestedVersion,
                "capability_version_mismatch",
                "The requested capability version is not registered.");
        }

        if (!entry.IsEnabled)
        {
            return ResolutionFailure(
                CapabilityResolutionStatus.Disabled,
                descriptor.Id,
                requestedVersion,
                "capability_disabled",
                "The capability is disabled and cannot be resolved.");
        }

        if (!IsCompatible(descriptor.Compatibility, out var compatibilityReason))
        {
            return ResolutionFailure(
                CapabilityResolutionStatus.Incompatible,
                descriptor.Id,
                requestedVersion,
                compatibilityReason,
                "The capability is not compatible with this device.");
        }

        if (!visiting.Add(descriptor.Id))
        {
            return ResolutionFailure(
                CapabilityResolutionStatus.Incompatible,
                descriptor.Id,
                requestedVersion,
                "capability_dependency_cycle",
                "The capability dependency chain is cyclic.");
        }

        try
        {
            foreach (var dependencyId in descriptor.Dependencies)
            {
                if (!state.ById.TryGetValue(dependencyId, out var dependency)
                    || !ResolveEntry(dependency, null, state, visiting).IsResolved)
                {
                    return ResolutionFailure(
                        CapabilityResolutionStatus.Incompatible,
                        descriptor.Id,
                        requestedVersion,
                        "capability_dependency_unavailable",
                        "A required dependency is not available.");
                }
            }
        }
        finally
        {
            visiting.Remove(descriptor.Id);
        }

        return new CapabilityResolutionResult(
            CapabilityResolutionStatus.Resolved,
            descriptor.Id,
            requestedVersion,
            descriptor,
            "capability_resolved",
            "Capability metadata resolved.");
    }

    private bool IsCompatible(CapabilityCompatibilityRequirement requirement, out string reasonCode)
    {
        if (requirement.Platform != CapabilityPlatform.Any
            && (Environment.Platform == CapabilityPlatform.Unknown
                || requirement.Platform != Environment.Platform))
        {
            reasonCode = "capability_incompatible_platform";
            return false;
        }

        if (requirement.MinimumPlatformVersion is not null
            && CompareVersions(Environment.PlatformVersion, requirement.MinimumPlatformVersion) < 0)
        {
            reasonCode = "capability_incompatible_version";
            return false;
        }

        if (requirement.Architecture != CapabilityArchitecture.Any
            && (Environment.Architecture == CapabilityArchitecture.Unknown
                || requirement.Architecture != Environment.Architecture))
        {
            reasonCode = "capability_incompatible_architecture";
            return false;
        }

        reasonCode = string.Empty;
        return true;
    }

    private static int CompareVersions(Version actual, Version minimum)
    {
        var comparison = actual.Major.CompareTo(minimum.Major);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = actual.Minor.CompareTo(minimum.Minor);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = Math.Max(actual.Build, 0).CompareTo(Math.Max(minimum.Build, 0));
        if (comparison != 0)
        {
            return comparison;
        }

        return Math.Max(actual.Revision, 0).CompareTo(Math.Max(minimum.Revision, 0));
    }

    private static CapabilityResolutionResult ResolutionFailure(
        CapabilityResolutionStatus status,
        string capabilityId,
        string? requestedVersion,
        string reasonCode,
        string message) =>
        new(status, capabilityId, requestedVersion, null, reasonCode, message);

    private static void ValidateBuiltIns(IReadOnlyList<CapabilityRegistration> registrations)
    {
        if (registrations.Count > CapabilityContract.MaxTotalCapabilities)
        {
            throw new ArgumentException(
                $"At most {CapabilityContract.MaxTotalCapabilities} built-in capabilities are allowed.",
                nameof(registrations));
        }

        var byId = new Dictionary<string, CapabilityRegistration>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            if (registration is null || registration.Descriptor is null)
            {
                throw new ArgumentException("Built-in capability registrations must not be null.", nameof(registrations));
            }

            if (string.IsNullOrWhiteSpace(registration.Source))
            {
                throw new ArgumentException("Built-in capability source is required.", nameof(registrations));
            }

            var descriptor = registration.Descriptor;
            if (!byId.TryAdd(descriptor.Id, registration))
            {
                throw new ArgumentException(
                    $"Built-in capability '{descriptor.Id}' is registered more than once.",
                    nameof(registrations));
            }

            var problems = CapabilityValidator.Validate(descriptor, registration.IsEnabled);
            if (problems.Count > 0)
            {
                throw new ArgumentException(
                    $"Built-in capability '{descriptor.Id}' is invalid: {problems[0].Message}",
                    nameof(registrations));
            }
        }

        foreach (var registration in registrations)
        {
            foreach (var dependency in registration.Descriptor.Dependencies)
            {
                if (!byId.ContainsKey(dependency))
                {
                    throw new ArgumentException(
                        $"Built-in capability '{registration.Descriptor.Id}' depends on unregistered capability '{dependency}'.",
                        nameof(registrations));
                }
            }
        }

        // Detect cycles among built-ins.
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();
        foreach (var id in byId.Keys)
        {
            VisitBuiltIn(id, byId, state, stack);
        }

        static void VisitBuiltIn(
            string id,
            IReadOnlyDictionary<string, CapabilityRegistration> map,
            Dictionary<string, int> visitState,
            List<string> visitStack)
        {
            if (visitState.TryGetValue(id, out var current))
            {
                if (current == 1)
                {
                    throw new ArgumentException("Built-in capability metadata contains a dependency cycle.");
                }

                return;
            }

            visitState[id] = 1;
            visitStack.Add(id);
            foreach (var dependency in map[id].Descriptor.Dependencies)
            {
                VisitBuiltIn(dependency, map, visitState, visitStack);
            }

            visitStack.RemoveAt(visitStack.Count - 1);
            visitState[id] = 2;
        }
    }

    private async Task RecordActivitySafeAsync(CapabilityRegistryLoadResult result)
    {
        if (_activity is null)
        {
            return;
        }

        try
        {
            var errorIssues = result.Issues
                .Where(issue => issue.Severity == CapabilityManifestIssueSeverity.Error)
                .ToArray();
            var rejectedSources = errorIssues
                .Select(issue => issue.Source)
                .Where(source => !string.Equals(source, "manifests", StringComparison.Ordinal)
                    && !string.Equals(source, BuiltInCapabilityCatalog.Source, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            await _activity.RecordAsync(new ActivityEventDraft(
                "capabilities",
                "capabilities.registry.loaded",
                result.Success ? ActivityStatus.Succeeded : ActivityStatus.Denied,
                result.Success ? ActivitySeverity.Information : ActivitySeverity.Warning,
                Actor: "system",
                TargetSummary: "capability registry",
                Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["builtInCount"] = result.BuiltInCount.ToString(CultureInfo.InvariantCulture),
                    ["manifestCapabilityCount"] = result.ManifestCapabilityCount.ToString(CultureInfo.InvariantCulture),
                    ["registeredCount"] = result.RegisteredCount.ToString(CultureInfo.InvariantCulture),
                    ["disabledCount"] = result.DisabledCount.ToString(CultureInfo.InvariantCulture),
                    ["rejectedManifestCount"] = result.RejectedManifestCount.ToString(CultureInfo.InvariantCulture),
                    ["issueCount"] = result.Issues.Count.ToString(CultureInfo.InvariantCulture)
                })).ConfigureAwait(false);

            foreach (var source in rejectedSources)
            {
                var sourceIssues = errorIssues
                    .Where(issue => string.Equals(issue.Source, source, StringComparison.Ordinal))
                    .ToArray();
                await _activity.RecordAsync(new ActivityEventDraft(
                    "capabilities",
                    "capabilities.manifest.rejected",
                    ActivityStatus.Denied,
                    ActivitySeverity.Warning,
                    Actor: "system",
                    TargetSummary: source,
                    Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["issueCode"] = sourceIssues[0].Code,
                        ["issueCount"] = sourceIssues.Length.ToString(CultureInfo.InvariantCulture)
                    })).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Activity recording must never break capability loading or resolution.
        }
    }

    private sealed class RegistryState
    {
        public RegistryState(CapabilityRegistrySnapshot snapshot)
        {
            Snapshot = snapshot;
            ById = snapshot.Entries.ToDictionary(
                entry => entry.Descriptor.Id,
                StringComparer.Ordinal);
        }

        public CapabilityRegistrySnapshot Snapshot { get; }

        public IReadOnlyDictionary<string, CapabilityRegistration> ById { get; }
    }
}
