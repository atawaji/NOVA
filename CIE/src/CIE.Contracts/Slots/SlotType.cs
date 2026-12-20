namespace CIE.Contracts;

/// <summary>
/// Typed slot contract: prevents arbitrary text where a value is expected.
/// Lives in Contracts because both <see cref="SlotValue"/> (results) and the
/// intent/entity layers need it, and Contracts is the root of the graph.
/// </summary>
public enum SlotType
{
    Text,
    Number,
    Decimal,
    Boolean,
    Date,
    Time,
    Duration,
    FilePath,
    Application,
    Email,
    Url,
    Custom
}
