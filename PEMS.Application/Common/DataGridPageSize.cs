namespace PEMS.Application.Common;

/// <summary>این یک نقطه‌ی مرکزی و قابل استفاده‌ی مجدد است تا هر Controller/Repository که PageSize را از QueryString می‌خواند، همان قانون یکسان را اعمال کند -
/// نه یک Clamp پراکنده و ناهم‌شکل در هر فایل.</summary>
public static class DataGridPageSize
{
    public static readonly int[] Allowed = { 20, 50, 100 };

    public const int Default = 50;

    public static int Normalize(int? requested) =>
        requested.HasValue && Array.IndexOf(Allowed, requested.Value) >= 0
            ? requested.Value
            : Default;
}
