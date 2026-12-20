using CIE.Contracts;
using CIE.Entities.Extraction;
using CIE.Entities.Validation;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using Xunit;

namespace CIE.Entities.Tests;

public class EntityTests
{
    private static readonly TextNormalizer Normalizer = new();
    private static readonly Tokenizer Tokenizer = new();
    private static readonly EntityExtractor Extractor = new();

    private static IReadOnlyList<EntityMatch> Extract(string input)
    {
        var normalized = Normalizer.Normalize(input);
        return Extractor.Extract(normalized, Tokenizer.Tokenize(normalized));
    }

    [Fact]
    public void Numbers_are_extracted_and_typed()
    {
        var entities = Extract("set volume to 50");
        var number = entities.Single(e => e.Type == BuiltInEntities.Number);

        Assert.Equal("50", number.Value);
        Assert.Equal(50, number.Resolved);
        Assert.True(number.IsValid);
    }

    [Fact]
    public void Percentages_win_over_bare_numbers()
    {
        var entities = Extract("raise it by 50%");
        Assert.Contains(entities, e => e.Type == BuiltInEntities.Percentage);
        Assert.DoesNotContain(entities, e => e.Type == BuiltInEntities.Number);
    }

    [Fact]
    public void Emails_and_urls_are_typed()
    {
        var entities = Extract("send to bob@example.com and see https://example.com/x");

        Assert.Contains(entities, e => e.Type == BuiltInEntities.Email && e.Value == "bob@example.com");
        Assert.Contains(entities, e => e.Type == BuiltInEntities.Url);
    }

    [Fact]
    public void Dates_and_times_are_normalized()
    {
        var entities = Extract("book it on 2024-05-01 at 14:30");

        Assert.Contains(entities, e => e.Type == BuiltInEntities.Date && e.Value == "2024-05-01");
        Assert.Contains(entities, e => e.Type == BuiltInEntities.Time);
    }

    [Fact]
    public void Durations_are_converted_to_timespans()
    {
        var entities = Extract("wait 5 minutes");
        var duration = entities.Single(e => e.Type == BuiltInEntities.Duration);

        Assert.Equal(TimeSpan.FromMinutes(5), duration.Resolved);
    }

    [Fact]
    public void Offsets_point_into_the_original_input()
    {
        var input = "Open Notepad";
        var entities = Extract(input);
        var file = entities.FirstOrDefault(e => e.Type == BuiltInEntities.FileName);

        // No filename here, but every offset must still be inside the input.
        Assert.All(entities, e =>
        {
            Assert.InRange(e.Start, 0, input.Length);
            Assert.InRange(e.End, e.Start, input.Length);
        });

        Assert.Null(file);
    }

    [Fact]
    public void Overlapping_entities_are_resolved_by_priority()
    {
        var entities = Extract("3.5 percent of 100");
        var decimals = entities.Where(e => e.Type == BuiltInEntities.Decimal).ToList();

        // Overlap resolution must never return two entities covering the same span.
        for (var i = 0; i < entities.Count; i++)
        for (var j = i + 1; j < entities.Count; j++)
            Assert.False(entities[i].Start < entities[j].End && entities[j].Start < entities[i].End);

        Assert.True(decimals.Count <= 1);
    }

    [Fact]
    public void Invalid_values_are_marked_not_accepted()
    {
        var custom = EntityTypeDefinition.Create("even", @"\b\d+\b",
            raw => int.TryParse(raw, out var n) && n % 2 == 0
                ? EntityValidation.Valid(raw, n)
                : EntityValidation.Invalid("not even"));

        var extractor = new EntityExtractor(new[] { custom });
        var normalized = Normalizer.Normalize("7");
        var entities = extractor.Extract(normalized, Tokenizer.Tokenize(normalized));

        Assert.False(entities.Single().IsValid);
        Assert.Equal("not even", entities.Single().ValidationError);
    }
}

public class SlotValidatorTests
{
    private static readonly SlotValidator Validator = new();

    [Fact]
    public void Number_slot_rejects_text()
    {
        var slot = new SlotDefinition("level", SlotType.Number);
        var result = Validator.Validate(slot, "loud");

        Assert.False(result.IsValid);
        Assert.Contains("number", result.Error);
    }

    [Fact]
    public void Number_slot_accepts_and_normalizes_digits()
    {
        var result = Validator.Validate(new SlotDefinition("level", SlotType.Number), "050");
        Assert.True(result.IsValid);
        Assert.Equal("50", result.Normalized);
    }

    [Fact]
    public void Email_slot_rejects_non_email()
    {
        var result = Validator.Validate(new SlotDefinition("recipient", SlotType.Email), "bob");
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Placeholder_is_not_a_value()
    {
        var result = Validator.Validate(new SlotDefinition("application", SlotType.Application), "application");
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Allowed_values_are_enforced()
    {
        var slot = new SlotDefinition("mode", SlotType.Text, AllowedValues: new[] { "safe", "fast" });

        Assert.True(Validator.Validate(slot, "safe").IsValid);
        Assert.False(Validator.Validate(slot, "reckless").IsValid);
    }

    [Fact]
    public void Boolean_slot_accepts_yes_and_no()
    {
        Assert.Equal("true", Validator.Validate(new SlotDefinition("confirm", SlotType.Boolean), "yes").Normalized);
        Assert.Equal("false", Validator.Validate(new SlotDefinition("confirm", SlotType.Boolean), "no").Normalized);
        Assert.False(Validator.Validate(new SlotDefinition("confirm", SlotType.Boolean), "maybe").IsValid);
    }
}
