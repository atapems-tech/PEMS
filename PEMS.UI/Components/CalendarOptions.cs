using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>Generic schedule calendar grid (Maintenance Calendar, Production Schedule, Permit Validity).</summary>
public sealed record CalendarOptions
{
    public string? Id { get; init; }
    public TranslatableText? Title { get; init; }
    public string Variant { get; init; } = "default";
    public string Size { get; init; } = "md";
    public int Year { get; init; } = DateTime.UtcNow.Year;
    public int Month { get; init; } = DateTime.UtcNow.Month;
    public string? PrevHref { get; init; }
    public string? NextHref { get; init; }
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];
    public string? Css { get; init; }
    public IReadOnlyDictionary<string, object>? Attributes { get; init; }
}

public sealed record CalendarEvent
{
    public string Date { get; init; } = "";
    public TranslatableText Title { get; init; } = "";
    public string? Href { get; init; }
    public string Tone { get; init; } = "primary";
    public bool Modal { get; init; }
}
