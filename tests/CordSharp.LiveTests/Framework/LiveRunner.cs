using System.Diagnostics;
using System.Reflection;

namespace CordSharp.LiveTests.Framework;

public enum Outcome
{
    Passed,
    Failed,
    Skipped
}

public sealed record LiveTestCase(string Suite, string Name, LiveTestAttribute Info, Type Type, MethodInfo Method)
{
    public string Id => $"{Suite}.{Name}";
}

public sealed record LiveTestResult(LiveTestCase Test, Outcome Outcome, string Message, TimeSpan Duration,
    List<string> Logs);

public static class LiveRunner
{
    /// <summary>All tests in this assembly, in run order</summary>
    public static List<LiveTestCase> Discover()
    {
        return typeof(LiveRunner).Assembly.GetTypes()
            .Select(t => (type: t, suite: t.GetCustomAttribute<LiveSuiteAttribute>()))
            .Where(x => x.suite != null)
            .OrderBy(x => x.suite.Order)
            .SelectMany(x => x.type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(m => (method: m, info: m.GetCustomAttribute<LiveTestAttribute>()))
                .Where(m => m.info != null)
                .OrderBy(m => m.method.MetadataToken)
                .Select(m => new LiveTestCase(x.suite.Name, m.method.Name, m.info, x.type, m.method)))
            .ToList();
    }

    public static async Task<List<LiveTestResult>> RunAsync(LiveContext ctx, IEnumerable<LiveTestCase> tests,
        CancellationToken ct)
    {
        List<LiveTestResult> results = new();
        Dictionary<Type, object> suites = new();
        string currentSuite = null;

        foreach (LiveTestCase test in tests)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            if (test.Suite != currentSuite)
            {
                currentSuite = test.Suite;
                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine($"== {currentSuite}");
                Console.ResetColor();
            }

            if (!suites.TryGetValue(test.Type, out object instance))
            {
                instance = Activator.CreateInstance(test.Type);
                suites[test.Type] = instance;
            }

            Console.Write($"  {test.Name,-42} ");
            if (test.Info.Interactive)
            {
                Console.WriteLine();
            }

            TimeSpan limit = test.Info.Interactive
                ? ctx.InteractiveTimeout + TimeSpan.FromSeconds(30)
                : TimeSpan.FromSeconds(Math.Max(120, ctx.Config.TimeoutSeconds * 4));

            ctx.Logger.BeginCapture();
            ctx.Vectors?.Begin(test.Id);
            Stopwatch sw = Stopwatch.StartNew();
            Outcome outcome;
            string message = null;
            try
            {
                Task run = (Task)test.Method.Invoke(instance, new object[] { ctx });
                Task finished = await Task.WhenAny(run, Task.Delay(limit, ct));
                if (finished != run)
                {
                    throw new LiveTestFailure(ct.IsCancellationRequested
                        ? "cancelled"
                        : $"test did not finish within {limit.TotalSeconds:0}s");
                }

                await run;
                outcome = Outcome.Passed;
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException { InnerException: not null } ? e.InnerException : e;
                (outcome, message) = inner switch
                {
                    LiveTestSkipped s => (Outcome.Skipped, s.Message),
                    LiveTestFailure f => (Outcome.Failed, f.Message),
                    _ => (Outcome.Failed, $"{inner.GetType().Name}: {inner.Message}\n{inner.StackTrace}")
                };
            }

            sw.Stop();
            ctx.Vectors?.End(outcome, message);
            List<string> logs = ctx.Logger.EndCapture();
            results.Add(new LiveTestResult(test, outcome, message, sw.Elapsed, logs));
            Print(test, outcome, message, sw.Elapsed);
        }

        return results;
    }

    private static void Print(LiveTestCase test, Outcome outcome, string message, TimeSpan elapsed)
    {
        if (test.Info.Interactive)
        {
            Console.Write($"  {"",-42} ");
        }

        Console.ForegroundColor = outcome switch
        {
            Outcome.Passed => ConsoleColor.Green,
            Outcome.Failed => ConsoleColor.Red,
            _ => ConsoleColor.Yellow
        };
        Console.Write(outcome switch { Outcome.Passed => "PASS", Outcome.Failed => "FAIL", _ => "SKIP" });
        Console.ResetColor();
        Console.WriteLine($"  {elapsed.TotalSeconds,5:0.0}s");
        if (message != null)
        {
            foreach (string line in message.Split('\n'))
            {
                Console.WriteLine($"      {line}");
            }
        }
    }

    public static void PrintSummary(List<LiveTestResult> results)
    {
        int passed = results.Count(r => r.Outcome == Outcome.Passed);
        int failed = results.Count(r => r.Outcome == Outcome.Failed);
        int skipped = results.Count(r => r.Outcome == Outcome.Skipped);

        Console.WriteLine();
        Console.WriteLine(new string('-', 60));
        if (failed > 0)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("Failed:");
            Console.ResetColor();
            foreach (LiveTestResult r in results.Where(r => r.Outcome == Outcome.Failed))
            {
                Console.WriteLine($"  {r.Test.Id}: {r.Message?.Split('\n')[0]}");
                foreach (string log in r.Logs.Take(5))
                {
                    Console.WriteLine($"      {log}");
                }
            }

            Console.WriteLine();
        }

        Console.WriteLine($"{passed} passed, {failed} failed, {skipped} skipped " +
                          $"({results.Sum(r => r.Duration.TotalSeconds):0}s)");
    }
}
