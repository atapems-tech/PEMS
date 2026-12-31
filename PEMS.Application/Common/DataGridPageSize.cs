namespace PEMS.Application.Common;

/// <summary>The one rule for a page size read from a query string.</summary>
public static class DataGridPageSize
{
    public static readonly int[] Allowed = { 20, 50, 100 };

    public const int Default = 50;

    public static int Normalize(int? requested) =>
        requested.HasValue && Array.IndexOf(Allowed, requested.Value) >= 0
            ? requested.Value
            : Default;
}
