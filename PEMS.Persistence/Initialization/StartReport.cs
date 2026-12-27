using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace PEMS.Persistence.Initialization;

/// <summary>One step of a start: its name, how long it took, what it said it applied (null: nothing to say) and whether it failed.</summary>
public sealed record StartStep(string Name, TimeSpan Took, string? Applied, bool Failed);

/// <summary>
/// SCRUM-1359: the report of a start. Every step of the start runs through <see cref="RunAsync(string, Func{Task})"/>, so the log says, in the order of the
/// start, what ran, how long it took and what it applied, and ends with one line (<see cref="Summary"/>). A step that throws is named with the steps done
/// before it and what a restart does (every step is idempotent, so the next start runs all of them again and goes on where this one stopped), and the
/// exception goes on: the start still stops, as before.
/// SCRUM-1397: the parts of the install are told the same way, under their own <paramref name="name"/>.
/// </summary>
public sealed class StartReport(ILogger logger, Func<TimeSpan>? clock = null, string name = "Start")
{
    private readonly List<StartStep> _steps = [];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Func<TimeSpan>? _clock = clock;
    private readonly string _name = name;

    private TimeSpan Now => _clock?.Invoke() ?? _watch.Elapsed;

    /// <summary>The steps run so far, in order.</summary>
    public IReadOnlyList<StartStep> Steps => _steps;

    public Task RunAsync(string name, Func<Task> step) => RunAsync(name, async () => { await step(); return null; });

    /// <summary>Runs one step; what it returns is what it applied, in a few words (null or empty: nothing to say).</summary>
    public async Task RunAsync(string name, Func<Task<string?>> step)
    {
        var from = Now;
        try
        {
            var applied = await step();
            var done = new StartStep(name, Now - from, string.IsNullOrWhiteSpace(applied) ? null : applied.Trim(), false);
            _steps.Add(done);
            logger.LogInformation("{Report} step {Step}: {Seconds} s{Applied}", _name, name, Seconds(done.Took),
                done.Applied is null ? "" : "; " + done.Applied);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _steps.Add(new StartStep(name, Now - from, null, true));
            logger.LogError("{Stopped}", Stopped(ex.GetBaseException().Message));
            throw;
        }
    }

    /// <summary>The last line of a start that went through: the total time, and each step with its time and what it applied.</summary>
    public string Summary()
        => $"{_name} finished in {Seconds(Total)} s ({_steps.Count} steps): " + string.Join("; ", _steps.Select(Line));

    /// <summary>What the log says when a step stopped the start: the step, the reason, the steps done before it, and what to do.</summary>
    public string Stopped(string reason)
    {
        var failed = _steps.LastOrDefault(s => s.Failed);
        var before = _steps.Where(s => !s.Failed).Select(s => s.Name).ToList();
        return $"{_name} stopped in step '{failed?.Name ?? "?"}' after {Seconds(Total)} s: {reason} " +
               $"Steps done before it: {(before.Count == 0 ? "none" : string.Join(", ", before))}. " +
               "Fix the cause and start again: every step is safe to run again, so the next start repeats them and goes on from here. "
                   + "No manual database step is needed.";
    }

    private TimeSpan Total => _steps.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Took);

    private static string Line(StartStep s) => $"{s.Name} {Seconds(s.Took)} s" + (s.Applied is null ? "" : $" ({s.Applied})");

    private static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
