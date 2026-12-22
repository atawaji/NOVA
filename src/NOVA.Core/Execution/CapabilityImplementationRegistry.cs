using NOVA.Contracts.Execution;

namespace NOVA.Core.Execution;

/// <summary>
/// In-memory registry of capability implementation bindings. Production bindings for
/// real Windows and PowerShell-backed capabilities belong to F08/F09; the default
/// registry is empty, so validated plans cannot bind an implementation until then.
/// </summary>
public sealed class CapabilityImplementationRegistry : ICapabilityImplementationLookup
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Id, string Version), ICapabilityImplementation> _implementations = [];

    /// <summary>Number of registered implementation bindings.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _implementations.Count;
            }
        }
    }

    /// <summary>Registers one implementation for its declared capability identifier and version.</summary>
    /// <param name="implementation">Implementation binding.</param>
    /// <exception cref="ArgumentNullException"><paramref name="implementation"/> is null.</exception>
    /// <exception cref="ArgumentException">The identifier or version is missing.</exception>
    /// <exception cref="InvalidOperationException">The same capability and version is already registered.</exception>
    public void Register(ICapabilityImplementation implementation)
    {
        ArgumentNullException.ThrowIfNull(implementation);
        if (string.IsNullOrWhiteSpace(implementation.CapabilityId)
            || string.IsNullOrWhiteSpace(implementation.CapabilityVersion))
        {
            throw new ArgumentException(
                "Capability implementations must declare a non-empty identifier and version.",
                nameof(implementation));
        }

        var key = (implementation.CapabilityId, implementation.CapabilityVersion);
        lock (_gate)
        {
            if (!_implementations.TryAdd(key, implementation))
            {
                throw new InvalidOperationException(
                    $"A capability implementation is already registered for '{key.CapabilityId}' version '{key.CapabilityVersion}'.");
            }
        }
    }

    /// <inheritdoc />
    public ICapabilityImplementation? Find(string capabilityId, string capabilityVersion)
    {
        if (string.IsNullOrWhiteSpace(capabilityId) || string.IsNullOrWhiteSpace(capabilityVersion))
        {
            return null;
        }

        lock (_gate)
        {
            return _implementations.TryGetValue((capabilityId, capabilityVersion), out var implementation)
                ? implementation
                : null;
        }
    }
}
