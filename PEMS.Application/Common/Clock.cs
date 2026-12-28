global using Clock = PEMS.Application.Common.Clock;

namespace PEMS.Application.Common;

/// <summary>
/// The one clock of the engines. Dates of the customer's own tables are kept in local time, the stamps of the tables the engines make in UTC (guideline 14); a
/// value is compared with the clock of its column. A test sets the time with <see cref="At"/> for the work it starts, so tests that run beside it keep their
/// own.
/// </summary>
public static class Clock
{
    private static readonly AsyncLocal<TimeProvider?> Given = new();

    private static TimeProvider Source => Given.Value ?? TimeProvider.System;

    public static DateTime Now => DateTime.SpecifyKind(Source.GetLocalNow().DateTime, DateTimeKind.Local);
    public static DateTime Today => Now.Date;
    public static DateTime UtcNow => Source.GetUtcNow().UtcDateTime;

    /// <summary>The time <paramref name="source"/> tells, until the answer is disposed.</summary>
    public static IDisposable At(TimeProvider source)
    {
        var before = Given.Value;
        Given.Value = source;
        return new Restore(() => Given.Value = before);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
