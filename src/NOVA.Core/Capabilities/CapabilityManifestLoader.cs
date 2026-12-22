using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NOVA.Contracts.Capabilities;

namespace NOVA.Core.Capabilities;

internal sealed record CapabilityManifestLoadOutcome(
    IReadOnlyList<CapabilityRegistration> Entries,
    IReadOnlyList<CapabilityManifestIssue> Issues,
    int RejectedManifestCount);

/// <summary>
/// Loads declarative capability manifests with strict schema, size, duplicate,
/// dependency and cycle validation. A manifest file is accepted or rejected atomically;
/// raw manifest content is never echoed into diagnostics.
/// </summary>
internal static class CapabilityManifestLoader
{
    private const int MaxIssuesPerManifest = 25;
    private const int MaxTotalIssues = 200;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        MaxDepth = 16,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    public static async Task<CapabilityManifestLoadOutcome> LoadAsync(
        string manifestDirectory,
        IReadOnlyDictionary<string, CapabilityRegistration> builtIns,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builtIns);
        var issues = new List<CapabilityManifestIssue>();
        var rejectedManifestCount = 0;

        if (!Directory.Exists(manifestDirectory))
        {
            if (File.Exists(manifestDirectory))
            {
                AddIssue(
                    issues,
                    new CapabilityManifestIssue(
                        "manifest.directory_invalid",
                        CapabilityManifestIssueSeverity.Error,
                        "manifests",
                        "The capability manifest path is not a directory."));
                return new CapabilityManifestLoadOutcome([], issues, 1);
            }

            return new CapabilityManifestLoadOutcome([], issues, 0);
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(manifestDirectory, "*.json", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AddIssue(
                issues,
                new CapabilityManifestIssue(
                    "manifest.directory_unavailable",
                    CapabilityManifestIssueSeverity.Error,
                    "manifests",
                    "The capability manifest directory could not be read."));
            return new CapabilityManifestLoadOutcome([], issues, 1);
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        if (files.Length > CapabilityContract.MaxManifestFiles)
        {
            var overflow = files.Length - CapabilityContract.MaxManifestFiles;
            rejectedManifestCount += overflow;
            AddIssue(
                issues,
                new CapabilityManifestIssue(
                    "manifest.too_many_files",
                    CapabilityManifestIssueSeverity.Error,
                    "manifests",
                    $"Only the first {CapabilityContract.MaxManifestFiles} manifest files are considered."));
            files = files[..CapabilityContract.MaxManifestFiles];
        }

        var parsed = new List<ParsedManifest>();
        var seenIds = new HashSet<string>(builtIns.Keys, StringComparer.Ordinal);
        var acceptedEntryCount = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = SafeSourceName(file);
            var read = await TryReadManifestAsync(file, source, cancellationToken).ConfigureAwait(false);
            if (read.Issue is not null)
            {
                AddIssue(issues, read.Issue);
                rejectedManifestCount++;
                continue;
            }

            var fileIssues = new List<CapabilityManifestIssue>();
            var document = read.Document;
            if (document is null)
            {
                AddFileIssue(
                    fileIssues,
                    new CapabilityManifestIssue(
                        "manifest.invalid_json",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest JSON is malformed or contains unsupported fields."));
                AppendIssues(issues, fileIssues);
                rejectedManifestCount++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(document.SchemaVersion))
            {
                AddFileIssue(
                    fileIssues,
                    new CapabilityManifestIssue(
                        "manifest.missing_schema",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest schema version is required."));
            }
            else if (!string.Equals(
                document.SchemaVersion,
                CapabilityContract.CurrentManifestSchemaVersion,
                StringComparison.Ordinal))
            {
                AddFileIssue(
                    fileIssues,
                    new CapabilityManifestIssue(
                        "manifest.unsupported_schema",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest schema version is not supported."));
            }

            if (document.Capabilities is null || document.Capabilities.Count == 0)
            {
                AddFileIssue(
                    fileIssues,
                    new CapabilityManifestIssue(
                        "manifest.capabilities_missing",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest must declare at least one capability."));
            }
            else if (document.Capabilities.Count > CapabilityContract.MaxCapabilitiesPerManifest)
            {
                AddFileIssue(
                    fileIssues,
                    new CapabilityManifestIssue(
                        "manifest.too_many_capabilities",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        $"Manifest declares more than {CapabilityContract.MaxCapabilitiesPerManifest} capabilities."));
            }

            var entries = new List<CapabilityRegistration>();
            if (fileIssues.Count == 0 && document.Capabilities is not null)
            {
                var localIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var rawEntry in document.Capabilities)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (fileIssues.Count >= MaxIssuesPerManifest)
                    {
                        AddFileIssue(
                            fileIssues,
                            new CapabilityManifestIssue(
                                "manifest.too_many_errors",
                                CapabilityManifestIssueSeverity.Error,
                                source,
                                "Manifest produced too many validation errors."));
                        break;
                    }

                    if (rawEntry is null)
                    {
                        AddFileIssue(
                            fileIssues,
                            new CapabilityManifestIssue(
                                "manifest.invalid_capability",
                                CapabilityManifestIssueSeverity.Error,
                                source,
                                "Capability entry is missing."));
                        continue;
                    }

                    var enabled = rawEntry.Enabled ?? true;
                    var descriptor = MapDescriptor(rawEntry, source, fileIssues);
                    var validId = CapabilityValidator.IsValidId(descriptor.Id) ? descriptor.Id : null;

                    if (!localIds.Add(descriptor.Id))
                    {
                        AddFileIssue(
                            fileIssues,
                            new CapabilityManifestIssue(
                                "manifest.duplicate_id",
                                CapabilityManifestIssueSeverity.Error,
                                source,
                                "Capability identifier appears more than once in this manifest.",
                                validId));
                    }

                    var problems = CapabilityValidator.Validate(descriptor, enabled);
                    foreach (var problem in problems)
                    {
                        AddFileIssue(
                            fileIssues,
                            new CapabilityManifestIssue(
                                problem.Code,
                                CapabilityManifestIssueSeverity.Error,
                                source,
                                problem.Message,
                                validId));
                    }

                    if (fileIssues.Count == 0)
                    {
                        entries.Add(new CapabilityRegistration(descriptor, enabled, source));
                    }
                }
            }

            if (fileIssues.Count > 0)
            {
                AppendIssues(issues, fileIssues);
                rejectedManifestCount++;
                continue;
            }

            if (builtIns.Count + acceptedEntryCount + entries.Count > CapabilityContract.MaxTotalCapabilities)
            {
                AddIssue(
                    issues,
                    new CapabilityManifestIssue(
                        "manifest.too_many_registered_capabilities",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        $"Registering this manifest would exceed the maximum of {CapabilityContract.MaxTotalCapabilities} capabilities."));
                rejectedManifestCount++;
                continue;
            }

            var duplicateWithKnown = entries
                .Where(entry => seenIds.Contains(entry.Descriptor.Id))
                .ToArray();
            if (duplicateWithKnown.Length > 0)
            {
                foreach (var duplicate in duplicateWithKnown)
                {
                    AddIssue(
                        issues,
                        new CapabilityManifestIssue(
                            "manifest.duplicate_id",
                            CapabilityManifestIssueSeverity.Error,
                            source,
                            "Capability identifier is already registered by built-in metadata or an earlier accepted manifest.",
                            duplicate.Descriptor.Id));
                }

                rejectedManifestCount++;
                continue;
            }

            foreach (var entry in entries)
            {
                seenIds.Add(entry.Descriptor.Id);
            }

            acceptedEntryCount += entries.Count;
            parsed.Add(new ParsedManifest(source, entries));
        }

        var accepted = ValidateDependencies(parsed, builtIns, issues, ref rejectedManifestCount);
        var manifestEntries = accepted.SelectMany(manifest => manifest.Entries).ToArray();
        return new CapabilityManifestLoadOutcome(manifestEntries, issues, rejectedManifestCount);
    }

    private static List<ParsedManifest> ValidateDependencies(
        List<ParsedManifest> parsed,
        IReadOnlyDictionary<string, CapabilityRegistration> builtIns,
        List<CapabilityManifestIssue> issues,
        ref int rejectedManifestCount)
    {
        var accepted = new List<ParsedManifest>(parsed);
        while (true)
        {
            var combined = new Dictionary<string, CapabilityRegistration>(StringComparer.Ordinal);
            foreach (var builtIn in builtIns.Values)
            {
                combined[builtIn.Descriptor.Id] = builtIn;
            }

            foreach (var manifest in accepted)
            {
                foreach (var entry in manifest.Entries)
                {
                    combined[entry.Descriptor.Id] = entry;
                }
            }

            var toReject = new HashSet<ParsedManifest>();
            foreach (var manifest in accepted)
            {
                foreach (var entry in manifest.Entries)
                {
                    if (entry.Descriptor.Dependencies.Any(dependency => !combined.ContainsKey(dependency)))
                    {
                        if (toReject.Add(manifest))
                        {
                            AddIssue(
                                issues,
                                new CapabilityManifestIssue(
                                    "manifest.unknown_dependency",
                                    CapabilityManifestIssueSeverity.Error,
                                    manifest.Source,
                                    "A declared dependency is not registered.",
                                    entry.Descriptor.Id));
                        }
                    }
                }
            }

            if (toReject.Count > 0)
            {
                accepted.RemoveAll(toReject.Contains);
                rejectedManifestCount += toReject.Count;
                continue;
            }

            var cycle = FindDependencyCycle(combined);
            if (cycle is null)
            {
                return accepted;
            }

            var manifestEntry = cycle
                .Select(id => combined[id])
                .FirstOrDefault(entry => !string.Equals(
                    entry.Source,
                    BuiltInCapabilityCatalog.Source,
                    StringComparison.Ordinal));
            if (manifestEntry is null)
            {
                throw new InvalidOperationException("Built-in capability metadata contains a dependency cycle.");
            }

            var offending = accepted.First(manifest => string.Equals(
                manifest.Source,
                manifestEntry.Source,
                StringComparison.Ordinal));
            AddIssue(
                issues,
                new CapabilityManifestIssue(
                    "manifest.dependency_cycle",
                    CapabilityManifestIssueSeverity.Error,
                    offending.Source,
                    "Capability dependency cycle detected.",
                    manifestEntry.Descriptor.Id));
            accepted.Remove(offending);
            rejectedManifestCount++;
        }
    }

    private static IReadOnlyList<string>? FindDependencyCycle(
        IReadOnlyDictionary<string, CapabilityRegistration> combined)
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();

        IReadOnlyList<string>? Visit(string id)
        {
            if (state.TryGetValue(id, out var current))
            {
                if (current == 1)
                {
                    var start = stack.IndexOf(id);
                    var cycle = stack.Skip(start).Append(id).ToArray();
                    return cycle;
                }

                return null;
            }

            state[id] = 1;
            stack.Add(id);
            foreach (var dependency in combined[id].Descriptor.Dependencies)
            {
                if (!combined.ContainsKey(dependency))
                {
                    continue;
                }

                var cycle = Visit(dependency);
                if (cycle is not null)
                {
                    return cycle;
                }
            }

            stack.RemoveAt(stack.Count - 1);
            state[id] = 2;
            return null;
        }

        foreach (var id in combined.Keys)
        {
            var cycle = Visit(id);
            if (cycle is not null)
            {
                return cycle;
            }
        }

        return null;
    }

    private static CapabilityDescriptor MapDescriptor(
        CapabilityManifestEntry entry,
        string source,
        List<CapabilityManifestIssue> fileIssues)
    {
        var validId = CapabilityValidator.IsValidId(entry.Id) ? entry.Id : null;
        Version? minimumPlatformVersion = null;
        if (entry.Compatibility?.MinimumPlatformVersion is not null
            && !Version.TryParse(entry.Compatibility.MinimumPlatformVersion, out minimumPlatformVersion))
        {
            AddFileIssue(
                fileIssues,
                new CapabilityManifestIssue(
                    "capability.invalid_compatibility",
                    CapabilityManifestIssueSeverity.Error,
                    source,
                    "Capability minimum platform version is not a valid version.",
                    validId));
            minimumPlatformVersion = null;
        }

        var compatibility = entry.Compatibility is null
            ? CapabilityCompatibilityRequirement.Any
            : new CapabilityCompatibilityRequirement(
                entry.Compatibility.Platform ?? CapabilityPlatform.Any,
                minimumPlatformVersion,
                entry.Compatibility.Architecture ?? CapabilityArchitecture.Any);

        return new CapabilityDescriptor
        {
            Id = entry.Id ?? string.Empty,
            Version = entry.Version ?? string.Empty,
            DisplayName = entry.DisplayName?.Trim() ?? string.Empty,
            Description = entry.Description?.Trim() ?? string.Empty,
            Category = entry.Category?.Trim() ?? string.Empty,
            Inputs = entry.Inputs?.Select(MapInput).ToArray() ?? Array.Empty<CapabilityParameterDescriptor>(),
            Outputs = entry.Outputs?.Select(MapOutput).ToArray() ?? Array.Empty<CapabilityOutputFieldDescriptor>(),
            RequiredPermissions = entry.RequiredPermissions?.Select(item => item ?? string.Empty).ToArray()
                ?? Array.Empty<string>(),
            Risk = entry.Risk ?? (CapabilityRiskLevel)(-1),
            RequiresConfirmation = entry.RequiresConfirmation ?? false,
            IsIdempotent = entry.IsIdempotent ?? false,
            SupportsCancellation = entry.SupportsCancellation ?? true,
            TimeoutSeconds = entry.TimeoutSeconds ?? 0,
            ImplementationKind = entry.ImplementationKind ?? (CapabilityImplementationKind)(-1),
            ImplementationReference = entry.ImplementationReference ?? string.Empty,
            Dependencies = entry.Dependencies?.Select(item => item ?? string.Empty).ToArray()
                ?? Array.Empty<string>(),
            Compatibility = compatibility,
            VerificationStrategy = entry.VerificationStrategy?.Trim() ?? string.Empty
        };
    }

    private static CapabilityParameterDescriptor MapInput(CapabilityManifestParameter? parameter)
    {
        if (parameter is null)
        {
            return new CapabilityParameterDescriptor(string.Empty, (CapabilityParameterType)(-1), Required: false);
        }

        return new CapabilityParameterDescriptor(
            parameter.Name ?? string.Empty,
            parameter.Type ?? (CapabilityParameterType)(-1),
            parameter.Required ?? false,
            parameter.Description?.Trim() ?? string.Empty,
            parameter.MinimumLength,
            parameter.MaximumLength,
            parameter.Minimum,
            parameter.Maximum);
    }

    private static CapabilityOutputFieldDescriptor MapOutput(CapabilityManifestOutput? output)
    {
        if (output is null)
        {
            return new CapabilityOutputFieldDescriptor(string.Empty, (CapabilityParameterType)(-1));
        }

        return new CapabilityOutputFieldDescriptor(
            output.Name ?? string.Empty,
            output.Type ?? (CapabilityParameterType)(-1),
            output.Description?.Trim() ?? string.Empty);
    }

    private static async Task<ManifestReadResult> TryReadManifestAsync(
        string file,
        string source,
        CancellationToken cancellationToken)
    {
        try
        {
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return new ManifestReadResult(
                    null,
                    new CapabilityManifestIssue(
                        "manifest.reparse_point",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest links are not accepted."));
            }

            var length = new FileInfo(file).Length;
            if (length > CapabilityContract.MaxManifestBytes)
            {
                return new ManifestReadResult(
                    null,
                    new CapabilityManifestIssue(
                        "manifest.too_large",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest exceeds the maximum allowed size."));
            }

            string json;
            try
            {
                json = await File.ReadAllTextAsync(file, StrictUtf8, cancellationToken).ConfigureAwait(false);
            }
            catch (DecoderFallbackException)
            {
                return new ManifestReadResult(
                    null,
                    new CapabilityManifestIssue(
                        "manifest.invalid_encoding",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest must be valid UTF-8 text."));
            }

            try
            {
                var document = JsonSerializer.Deserialize<CapabilityManifestDocument>(json, SerializerOptions);
                return new ManifestReadResult(document, null);
            }
            catch (JsonException)
            {
                return new ManifestReadResult(
                    null,
                    new CapabilityManifestIssue(
                        "manifest.invalid_json",
                        CapabilityManifestIssueSeverity.Error,
                        source,
                        "Manifest JSON is malformed or contains unsupported fields."));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (
            ex is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
        {
            return new ManifestReadResult(
                null,
                new CapabilityManifestIssue(
                    "manifest.read_failed",
                    CapabilityManifestIssueSeverity.Error,
                    source,
                    "Manifest could not be read."));
        }
    }

    private sealed record ManifestReadResult(
        CapabilityManifestDocument? Document,
        CapabilityManifestIssue? Issue);

    private static string SafeSourceName(string path)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name))
        {
            return "manifest";
        }

        var cleaned = new string(name.Where(character => !char.IsControl(character)).ToArray());
        return cleaned.Length <= 100 ? cleaned : cleaned[..100];
    }

    private static void AddFileIssue(
        List<CapabilityManifestIssue> fileIssues,
        CapabilityManifestIssue issue)
    {
        if (fileIssues.Count < MaxIssuesPerManifest)
        {
            fileIssues.Add(issue);
        }
    }

    private static void AppendIssues(
        List<CapabilityManifestIssue> issues,
        List<CapabilityManifestIssue> additions)
    {
        foreach (var issue in additions)
        {
            AddIssue(issues, issue);
        }
    }

    private static void AddIssue(List<CapabilityManifestIssue> issues, CapabilityManifestIssue issue)
    {
        if (issues.Count < MaxTotalIssues)
        {
            issues.Add(issue);
        }
    }

    private sealed record ParsedManifest(string Source, IReadOnlyList<CapabilityRegistration> Entries);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed class CapabilityManifestDocument
    {
        public CapabilityManifestDocument()
        {
        }

        public string? SchemaVersion { get; set; }

        public List<CapabilityManifestEntry?>? Capabilities { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed class CapabilityManifestEntry
    {
        public CapabilityManifestEntry()
        {
        }

        public string? Id { get; set; }

        public string? Version { get; set; }

        public string? DisplayName { get; set; }

        public string? Description { get; set; }

        public string? Category { get; set; }

        public bool? Enabled { get; set; }

        public CapabilityImplementationKind? ImplementationKind { get; set; }

        public string? ImplementationReference { get; set; }

        public int? TimeoutSeconds { get; set; }

        public bool? SupportsCancellation { get; set; }

        public bool? IsIdempotent { get; set; }

        public CapabilityRiskLevel? Risk { get; set; }

        public bool? RequiresConfirmation { get; set; }

        public List<string?>? RequiredPermissions { get; set; }

        public List<string?>? Dependencies { get; set; }

        public CapabilityManifestCompatibility? Compatibility { get; set; }

        public string? VerificationStrategy { get; set; }

        public List<CapabilityManifestParameter?>? Inputs { get; set; }

        public List<CapabilityManifestOutput?>? Outputs { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed class CapabilityManifestCompatibility
    {
        public CapabilityManifestCompatibility()
        {
        }

        public CapabilityPlatform? Platform { get; set; }

        public string? MinimumPlatformVersion { get; set; }

        public CapabilityArchitecture? Architecture { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed class CapabilityManifestParameter
    {
        public CapabilityManifestParameter()
        {
        }

        public string? Name { get; set; }

        public CapabilityParameterType? Type { get; set; }

        public bool? Required { get; set; }

        public string? Description { get; set; }

        public int? MinimumLength { get; set; }

        public int? MaximumLength { get; set; }

        public int? Minimum { get; set; }

        public int? Maximum { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed class CapabilityManifestOutput
    {
        public CapabilityManifestOutput()
        {
        }

        public string? Name { get; set; }

        public CapabilityParameterType? Type { get; set; }

        public string? Description { get; set; }
    }
}
