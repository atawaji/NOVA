using System.Runtime.InteropServices;

namespace NOVA.Spike.CapabilityBoundary;

public interface ICapabilityHandler
{
    CapabilityDescriptor Descriptor { get; }

    Task<IReadOnlyDictionary<string, object?>> ExecuteAsync(
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken);
}

public sealed record RegistryLookup(bool Found, bool Enabled, ICapabilityHandler? Handler);

public sealed class CapabilityRegistry
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public void Register(ICapabilityHandler handler, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var descriptor = handler.Descriptor;
        if (string.IsNullOrWhiteSpace(descriptor.Id) || string.IsNullOrWhiteSpace(descriptor.Version))
        {
            throw new ArgumentException("Capability id and version are required.", nameof(handler));
        }
        lock (_gate)
        {
            if (!_entries.TryAdd(descriptor.Id, new Entry(handler, enabled)))
            {
                throw new InvalidOperationException($"Capability '{descriptor.Id}' is already registered.");
            }
        }
    }

    public void Disable(string capabilityId)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(capabilityId, out var entry))
            {
                throw new KeyNotFoundException($"Capability '{capabilityId}' is not registered.");
            }
            _entries[capabilityId] = entry with { Enabled = false };
        }
    }

    public RegistryLookup Lookup(string capabilityId)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(capabilityId, out var entry))
            {
                return new RegistryLookup(false, false, null);
            }
            return new RegistryLookup(true, entry.Enabled, entry.Handler);
        }
    }

    public IReadOnlyList<CapabilityDescriptor> Descriptors
    {
        get
        {
            lock (_gate)
            {
                return _entries.Values.Select(e => e.Handler.Descriptor).ToArray();
            }
        }
    }

    private sealed record Entry(ICapabilityHandler Handler, bool Enabled);
}

public sealed class OsInfoCapability : ICapabilityHandler
{
    public CapabilityDescriptor Descriptor { get; } = new(
        "system.info.read",
        "1.0.0",
        RiskLevel.ReadOnly,
        new[] { "system.info.read" },
        RequiresConfirmation: false,
        IsIdempotent: true,
        new[]
        {
            new CapabilityParameter("includeArchitecture", CapabilityParameterType.Boolean, Required: false),
        });

    public Task<IReadOnlyDictionary<string, object?>> ExecuteAsync(
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["osVersion"] = Environment.OSVersion.Version.ToString(),
            ["capability"] = "read-only",
        };
        if (parameters.TryGetValue("includeArchitecture", out var include) && include is true)
        {
            data["architecture"] = RuntimeInformation.ProcessArchitecture.ToString();
        }
        return Task.FromResult<IReadOnlyDictionary<string, object?>>(data);
    }
}

public sealed class MockNoteStore
{
    private readonly List<string> _notes = new();
    private readonly object _gate = new();

    public IReadOnlyList<string> Notes
    {
        get
        {
            lock (_gate)
            {
                return _notes.ToArray();
            }
        }
    }

    public void Add(string note)
    {
        lock (_gate)
        {
            _notes.Add(note);
        }
    }
}

public sealed class MockNoteCapability : ICapabilityHandler
{
    private readonly MockNoteStore _store;
    private readonly TimeSpan _writeDelay;

    public MockNoteCapability(MockNoteStore store, TimeSpan? writeDelay = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _writeDelay = writeDelay ?? TimeSpan.Zero;
    }

    public CapabilityDescriptor Descriptor { get; } = new(
        "mock.note.write",
        "1.0.0",
        RiskLevel.Mutating,
        new[] { "mock.notes.write" },
        RequiresConfirmation: true,
        IsIdempotent: false,
        new[]
        {
            new CapabilityParameter("text", CapabilityParameterType.String, Required: true, MinLength: 1, MaxLength: 100),
        });

    public async Task<IReadOnlyDictionary<string, object?>> ExecuteAsync(
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = (string)(parameters["text"] ?? throw new InvalidOperationException("text is required."));
        if (_writeDelay > TimeSpan.Zero)
        {
            await Task.Delay(_writeDelay, cancellationToken).ConfigureAwait(false);
        }
        _store.Add(text);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["mockReceipt"] = Guid.NewGuid().ToString("N"),
            ["length"] = text.Length,
            ["storedIn"] = "in-memory-mock-only",
        };
    }
}
