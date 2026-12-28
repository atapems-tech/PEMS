namespace PEMS.Domain.Common;

/// <summary>The one clock of the program: records keep the local time, except where a column says UTC. A test sets the time with <see cref="At"/> for the
/// work it starts, so tests that run beside it keep their own.</summary>
public static class Clock
{
    private static readonly AsyncLocal<TimeProvider?> Given = new();

    private static TimeProvider Source => Given.Value ?? TimeProvider.System;

    public static DateTime Now => DateTime.SpecifyKind(Source.GetLocalNow().DateTime, DateTimeKind.Local);
    public static DateTime Today => Now.Date;
    public static DateTime UtcNow => Source.GetUtcNow().UtcDateTime;

    /// <summary>The local time of a stored UTC time.</summary>
    public static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

    /// <summary>The UTC time of a local time; one that already says it is UTC stays.</summary>
    public static DateTime Utc(DateTime local)
        => local.Kind == DateTimeKind.Utc ? local : DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

    /// <summary>The local time of a UTC column, as the database reads it.</summary>
    public static string LocalSql(string column) => $"CAST({column} AT TIME ZONE 'UTC' AT TIME ZONE '{Zone.Replace("'", "''")}' AS datetime2)";

    // the database knows a zone by its Windows name
    private static string Zone => TimeZoneInfo.TryConvertIanaIdToWindowsId(TimeZoneInfo.Local.Id, out var known) ? known : TimeZoneInfo.Local.Id;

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
