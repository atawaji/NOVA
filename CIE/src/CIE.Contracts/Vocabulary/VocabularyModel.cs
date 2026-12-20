namespace CIE.Contracts;

/// <summary>Vocabulary namespaces so a host can load only what a domain needs.</summary>
public enum VocabularyDomain
{
    General,
    Computer,
    Files,
    Applications,
    System,
    Automation,
    Communication,
    UserDefined
}

public enum SynonymDirection
{
    /// <summary>Canonical -> alternatives only.</summary>
    OneWay,

    /// <summary>All members are interchangeable.</summary>
    Bidirectional
}

public sealed record SynonymMapping(
    string Canonical,
    IReadOnlyList<string> Alternatives,
    SynonymDirection Direction,
    VocabularyDomain Domain,
    bool Enabled = true,
    string? Source = null)
{
    public IEnumerable<string> AllMembers
    {
        get
        {
            yield return Canonical;
            foreach (var a in Alternatives) yield return a;
        }
    }
}

public sealed record VocabularyConflict(string Canonical, string Alternative, VocabularyDomain Existing, VocabularyDomain Incoming);

public sealed record VocabularyLoadReport(
    int GroupsAdded,
    int GroupsSkipped,
    IReadOnlyList<VocabularyConflict> Conflicts,
    IReadOnlyList<string> Warnings)
{
    public static VocabularyLoadReport Empty { get; } =
        new(0, 0, Array.Empty<VocabularyConflict>(), Array.Empty<string>());
}

public sealed class VocabularyOptions
{
    /// <summary>When false, a word may belong to only one canonical group.</summary>
    public bool AllowMultiGroupMembership { get; init; } = true;

    /// <summary>Reject a mapping whose alternative is already canonical elsewhere.</summary>
    public bool DetectConflicts { get; init; } = true;

    public bool CaseSensitive { get; init; }

    public static VocabularyOptions Default { get; } = new();
}
