using CIE.Contracts;
using CIE.Core.Engine;
using CIE.Core.Samples;

var engine = DemoDomain.Create();
var session = engine.CreateSession();

Console.WriteLine("CIE sample host. Type a sentence (or 'quit'):");
while (true)
{
    Console.Write("> ");
    var line = Console.ReadLine();
    if (line is null || line.Trim().Equals("quit", StringComparison.OrdinalIgnoreCase))
        break;

    var result = engine.Interpret(line, session);
    Console.WriteLine($"  outcome: {result.Outcome}");
    Console.WriteLine($"  intent:  {result.IntentId ?? "-"}  score: {result.Score:0.000}");

    if (result.Plan is not null)
    {
        Console.WriteLine($"  plan:    {result.Plan}");
        foreach (var step in result.Plan.Steps)
            Console.WriteLine($"    - {step.Action} {string.Join(", ", step.Parameters.Select(kv => $"{kv.Key}={kv.Value}"))}");
    }

    if (result.Turn?.Prompt is not null)
        Console.WriteLine($"  ask:     {result.Turn.Prompt}");

    Console.WriteLine();
}
