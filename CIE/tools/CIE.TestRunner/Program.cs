using System.Reflection;
using Xunit;

// `dotnet test` cannot run in every environment (vstest fails to find a test host
// on musl/ARM64). This runner loads each test assembly and invokes its facts and
// theories directly, so the suite stays runnable anywhere the SDK builds.
//
// Usage: cie-testrunner <test-assembly.dll> [more.dll ...]
// Exit code 0 = all passed, 1 = at least one failure.
var totalPassed = 0;
var totalFailed = 0;
var totalSkipped = 0;
var failures = new List<string>();

if (args.Length == 0)
{
    Console.Error.WriteLine("usage: cie-testrunner <test-assembly.dll> [more.dll ...]");
    return 2;
}

foreach (var path in args)
{
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"missing assembly: {path}");
        return 2;
    }

    var assembly = Assembly.LoadFrom(path);
    var passed = 0;
    var failed = 0;
    var skipped = 0;

    foreach (var type in assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract))
    {
        var ctor = type.GetConstructor(Type.EmptyTypes);
        if (ctor is null) continue;

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.GetCustomAttribute<FactAttribute>() is null &&
                method.GetCustomAttribute<TheoryAttribute>() is null)
                continue;

            if (method.GetCustomAttribute<FactAttribute>()?.Skip is not null ||
                method.GetCustomAttribute<TheoryAttribute>()?.Skip is not null)
            {
                skipped++;
                continue;
            }

            var cases = new List<object?[]>();
            var isTheory = method.GetCustomAttribute<TheoryAttribute>() is not null;

            if (isTheory)
            {
                foreach (var data in method.GetCustomAttributes<InlineDataAttribute>())
                    cases.Add(data.GetData(method).First());

                // A theory with no InlineData has no cases to run.
                if (cases.Count == 0) skipped++;
            }
            else
            {
                cases.Add(Array.Empty<object?>());
            }

            foreach (var caseArgs in cases)
            {
                try
                {
                    var instance = ctor.Invoke(null);
                    method.Invoke(instance, caseArgs);
                    passed++;
                }
                catch (TargetInvocationException ex)
                {
                    failed++;
                    var inner = ex.InnerException ?? ex;
                    failures.Add($"{type.Name}.{method.Name}: {inner.GetType().Name}: {inner.Message}");
                }
                catch (Exception ex)
                {
                    failed++;
                    failures.Add($"{type.Name}.{method.Name}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }

    Console.WriteLine($"{Path.GetFileName(path),-34} passed={passed,3} failed={failed,3} skipped={skipped,3}");
    totalPassed += passed;
    totalFailed += failed;
    totalSkipped += skipped;
}

Console.WriteLine($"TOTAL passed={totalPassed} failed={totalFailed} skipped={totalSkipped}");
foreach (var failure in failures.Take(20))
    Console.WriteLine("  FAIL " + failure);

return totalFailed == 0 ? 0 : 1;
