using System.Collections.Concurrent;
using CIE.Contracts;
using CIE.Core.Configuration;
using CIE.Core.Samples;
using NOVA.Contracts.Language;

namespace NOVA.Language;

/// <summary>
/// Adapts the vendored Custom Intent Engine to NOVA's <see cref="ILanguageService"/>
/// contract. The engine is deterministic and returns declarative results only; this
/// adapter never executes OS actions, and the <see cref="InterpretationEnvelope"/> it
/// produces carries no execution authority.
/// </summary>
/// <remarks>
/// One instance owns one engine and the sessions created from it. Sessions are
/// isolated conversations; a session created by this instance is rejected by any
/// other instance. The adapter holds no dialogue state itself.
/// </remarks>
public sealed class CieLanguageService : ILanguageService
{
    private readonly IIntentEngine _engine;
    private readonly ConcurrentDictionary<string, CieLanguageSession> _sessions =
        new(StringComparer.Ordinal);

    /// <summary>Creates a language service over the given engine instance.</summary>
    /// <param name="engine">Configured intent engine. The service does not dispose or reconfigure it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="engine"/> is null.</exception>
    public CieLanguageService(IIntentEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
    }

    /// <summary>
    /// Creates a language service over the built-in deterministic demo domain.
    /// Callers can still load additional declarative intents through
    /// <see cref="LoadIntentConfiguration"/>.
    /// </summary>
    /// <returns>A language service using the vendored demo configuration.</returns>
    public static CieLanguageService CreateDefault() => new(DemoDomain.Create());

    /// <inheritdoc />
    public ILanguageSession CreateSession()
    {
        var id = Guid.NewGuid().ToString("N");
        var inner = _engine.CreateSession(id);
        var session = new CieLanguageSession(this, id, inner);
        _sessions[id] = session;
        return session;
    }

    /// <inheritdoc />
    public InterpretationEnvelope Interpret(ILanguageSession session, string input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var owned = RequireOwned(session);

        // Cancellation is checked by the engine before it reasons about the input,
        // so an OperationCanceledException means no interpretation was produced.
        var result = _engine.Interpret(input, owned.Inner, cancellationToken);
        return InterpretationMapper.ToEnvelope(result, owned.Id, Guid.NewGuid().ToString("N"), _engine);
    }

    /// <inheritdoc />
    public IntentConfigurationResult LoadIntentConfiguration(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return MapConfiguration(_engine.LoadConfiguration(json));
    }

    /// <inheritdoc />
    public IntentConfigurationResult LoadIntentConfigurationFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return MapConfiguration(_engine.LoadConfigurationFile(filePath));
    }

    /// <inheritdoc />
    public void CloseSession(ILanguageSession session)
    {
        var owned = RequireOwned(session);
        _sessions.TryRemove(owned.Id, out _);
    }

    private CieLanguageSession RequireOwned(ILanguageSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session is CieLanguageSession candidate
            && ReferenceEquals(candidate.Owner, this)
            && _sessions.TryGetValue(candidate.Id, out var current)
            && ReferenceEquals(current, candidate))
        {
            return candidate;
        }

        throw new ForeignLanguageSessionException(
            session.Id ?? string.Empty,
            "The session is not owned by this language service or has been closed.");
    }

    private static IntentConfigurationResult MapConfiguration(ConfigurationLoadResult result)
    {
        var issues = result.Diagnostics
            .Select(d => new IntentConfigurationIssue(
                string.Equals(d.Severity, "error", StringComparison.OrdinalIgnoreCase)
                    ? ConfigurationIssueSeverity.Error
                    : ConfigurationIssueSeverity.Warning,
                d.Location,
                d.Message))
            .ToArray();

        return new IntentConfigurationResult(result.Success, issues);
    }
}
