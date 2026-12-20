namespace CIE.Contracts;

/// <summary>
/// A slot declaration. <see cref="Prompt"/> is what the dialogue manager asks
/// when the slot is missing; <see cref="Validator"/> is an optional extra rule.
/// </summary>
public sealed record SlotDefinition(
    string Name,
    SlotType Type,
    bool Required = true,
    string? Prompt = null,
    Func<string, bool>? Validator = null,
    IReadOnlyList<string>? AllowedValues = null)
{
    public static SlotDefinition Required_(string name, SlotType type, string? prompt = null) =>
        new(name, type, true, prompt);

    public static SlotDefinition Optional(string name, SlotType type) =>
        new(name, type, false);

    public override string ToString() => $"{Name}:{Type}{(Required ? "!" : "?")}";
}

public enum PatternPartKind
{
    Word,
    Alternative,
    Optional,
    Slot,
    Entity,
    AnyWord,
    Repeat
}

public sealed record PatternPart(
    PatternPartKind Kind,
    IReadOnlyList<string> Alternatives,
    string? SlotName = null,
    SlotType SlotType = SlotType.Text,
    double Weight = 1.0,
    int MinRepeats = 0,
    int MaxRepeats = 3)
{
    public static PatternPart Word(string word, double weight = 1.0) =>
        new(PatternPartKind.Word, new[] { word }, Weight: weight);

    public static PatternPart Alternative(IEnumerable<string> alternatives, double weight = 1.0) =>
        new(PatternPartKind.Alternative, alternatives.ToList(), Weight: weight);

    public static PatternPart Optional(params string[] words) =>
        new(PatternPartKind.Optional, words, Weight: 0.0);

    public static PatternPart Slot(string name, SlotType type = SlotType.Text, double weight = 1.0) =>
        new(PatternPartKind.Slot, Array.Empty<string>(), name, type, weight);

    public static PatternPart Entity(string entityType, string? slotName = null, double weight = 1.0) =>
        new(PatternPartKind.Entity, new[] { entityType }, slotName, SlotType.Custom, weight);

    public static PatternPart AnyWord(double weight = 0.1) =>
        new(PatternPartKind.AnyWord, Array.Empty<string>(), Weight: weight);

    public override string ToString() => Kind switch
    {
        PatternPartKind.Word => Alternatives[0],
        PatternPartKind.Alternative => "(" + string.Join("|", Alternatives) + ")",
        PatternPartKind.Optional => "[" + string.Join(" ", Alternatives) + "]",
        PatternPartKind.Slot => "{" + SlotName + "}",
        PatternPartKind.Entity => "<" + Alternatives[0] + ">",
        PatternPartKind.AnyWord => "*",
        _ => Kind.ToString()
    };
}

/// <summary>
/// A recognition pattern. <see cref="Negated"/> patterns describe what must NOT
/// match; <see cref="Guard"/> is an optional whole-input predicate.
/// </summary>
public sealed record IntentPattern(
    string Id,
    IReadOnlyList<PatternPart> Parts,
    double Weight = 1.0,
    bool Negated = false,
    Func<string, bool>? Guard = null,
    bool AllowFillerBetweenParts = true)
{
    public override string ToString() => string.Join(" ", Parts.Select(p => p.ToString()));
}

public sealed class IntentDefinition
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public string Domain { get; init; } = "General";

    public double Priority { get; init; } = 1.0;

    public bool Enabled { get; init; } = true;

    public int Version { get; init; } = 1;

    public IReadOnlyList<IntentPattern> Patterns { get; init; } = Array.Empty<IntentPattern>();

    public IReadOnlyList<string> Examples { get; init; } = Array.Empty<string>();

    public IReadOnlyList<SlotDefinition> Slots { get; init; } = Array.Empty<SlotDefinition>();

    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();

    /// <summary>Intents that must not win when this one matches (exclusion conditions).</summary>
    public IReadOnlyList<string> Excludes { get; init; } = Array.Empty<string>();

    public IReadOnlyList<PlanStepDefinition> Steps { get; init; } = Array.Empty<PlanStepDefinition>();

    public IReadOnlyDictionary<string, string> Metadata { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<SlotDefinition> RequiredSlots => Slots.Where(s => s.Required);

    public SlotDefinition? Slot(string name) =>
        Slots.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    public override string ToString() => Id;
}

/// <summary>Declarative step: an action name plus the slots it consumes.</summary>
public sealed record PlanStepDefinition(
    string Action,
    IReadOnlyList<string> Inputs,
    IReadOnlyList<string>? DependsOn = null,
    string? Permission = null,
    string? Precondition = null,
    string? ExpectedOutcome = null,
    string? Risk = null)
{
    public static PlanStepDefinition For(string action, params string[] inputs) =>
        new(action, inputs);
}

/// <summary>Fluent builder used by code-based intent registration.</summary>
public sealed class IntentBuilder
{
    private readonly List<IntentPattern> _patterns = new();
    private readonly List<string> _examples = new();
    private readonly List<SlotDefinition> _slots = new();
    private readonly List<string> _keywords = new();
    private readonly List<string> _excludes = new();
    private readonly List<PlanStepDefinition> _steps = new();
    private readonly Dictionary<string, string> _metadata = new(StringComparer.OrdinalIgnoreCase);

    public IntentBuilder(string id, string name)
    {
        Id = id;
        Name = name;
    }

    public string Id { get; }

    public string Name { get; }

    public string? Description { get; private set; }

    public string Domain { get; private set; } = "General";

    public double Priority { get; private set; } = 1.0;

    public bool Enabled { get; private set; } = true;

    public IntentBuilder Describe(string description)
    {
        Description = description;
        return this;
    }

    public IntentBuilder InDomain(string domain)
    {
        Domain = domain;
        return this;
    }

    public IntentBuilder WithPriority(double priority)
    {
        Priority = priority;
        return this;
    }

    public IntentBuilder Disable()
    {
        Enabled = false;
        return this;
    }

    public IntentBuilder WithPattern(PatternBuilder builder) => WithPattern(builder.Build($"{Id}_p{_patterns.Count}"));

    public IntentBuilder WithPattern(IntentPattern pattern)
    {
        _patterns.Add(pattern);
        return this;
    }

    public IntentBuilder WithExample(string example)
    {
        if (!string.IsNullOrWhiteSpace(example)) _examples.Add(example.Trim());
        return this;
    }

    public IntentBuilder WithExamples(params string[] examples)
    {
        foreach (var e in examples) WithExample(e);
        return this;
    }

    public IntentBuilder WithKeyword(params string[] keywords)
    {
        _keywords.AddRange(keywords.Where(k => !string.IsNullOrWhiteSpace(k)));
        return this;
    }

    public IntentBuilder WithSlot(SlotDefinition slot)
    {
        if (_slots.All(s => !string.Equals(s.Name, slot.Name, StringComparison.OrdinalIgnoreCase)))
            _slots.Add(slot);
        return this;
    }

    public IntentBuilder Requires(string name, SlotType type = SlotType.Text, string? prompt = null)
    {
        WithSlot(new SlotDefinition(name, type, true, prompt));
        return this;
    }

    public IntentBuilder OptionalSlot(string name, SlotType type = SlotType.Text)
    {
        WithSlot(new SlotDefinition(name, type, false));
        return this;
    }

    public IntentBuilder Excludes(params string[] intentIds)
    {
        _excludes.AddRange(intentIds);
        return this;
    }

    public IntentBuilder WithStep(string action, params string[] inputs)
    {
        _steps.Add(PlanStepDefinition.For(action, inputs));
        return this;
    }

    public IntentBuilder WithStep(PlanStepDefinition step)
    {
        _steps.Add(step);
        return this;
    }

    public IntentBuilder WithMetadata(string key, string value)
    {
        _metadata[key] = value;
        return this;
    }

    public IntentDefinition Build() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description,
        Domain = Domain,
        Priority = Priority,
        Enabled = Enabled,
        Patterns = _patterns.ToList(),
        Examples = _examples.ToList(),
        Slots = _slots.ToList(),
        Keywords = _keywords.ToList(),
        Excludes = _excludes.ToList(),
        Steps = _steps.ToList(),
        Metadata = new Dictionary<string, string>(_metadata, StringComparer.OrdinalIgnoreCase)
    };
}

/// <summary>Fluent pattern construction; keeps intent definitions readable.</summary>
public sealed class PatternBuilder
{
    private readonly List<PatternPart> _parts = new();

    public static PatternBuilder Create() => new();

    public PatternBuilder Word(string word, double weight = 1.0)
    {
        _parts.Add(PatternPart.Word(word, weight));
        return this;
    }

    public PatternBuilder Words(params string[] words)
    {
        foreach (var w in words) Word(w);
        return this;
    }

    public PatternBuilder Alternative(params string[] alternatives)
    {
        _parts.Add(PatternPart.Alternative(alternatives));
        return this;
    }

    public PatternBuilder Optional(params string[] words)
    {
        _parts.Add(PatternPart.Optional(words));
        return this;
    }

    public PatternBuilder Slot(string name, SlotType type = SlotType.Text, double weight = 1.0)
    {
        _parts.Add(PatternPart.Slot(name, type, weight));
        return this;
    }

    public PatternBuilder Entity(string entityType, string? slotName = null, double weight = 1.0)
    {
        _parts.Add(PatternPart.Entity(entityType, slotName, weight));
        return this;
    }

    public PatternBuilder AnyWord(double weight = 0.1)
    {
        _parts.Add(PatternPart.AnyWord(weight));
        return this;
    }

    public IntentPattern Build(string id = "pattern", double weight = 1.0) =>
        new(id, _parts.ToList(), weight);
}
