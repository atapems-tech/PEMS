using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>Inputs of <see cref="PemsCard"/>: the Bootstrap card box; the page keeps the card body markup.</summary>
public sealed record CardOptions
{
    /// <summary>Extra classes the page needs on the card (shadow-sm, border-0, h-100, spacing helpers).</summary>
    public string? Css { get; init; }
}

/// <summary>Inputs of <see cref="PemsKpiTile"/>: one number (a dash when empty) with its label, an optional icon square, sub line, link and hint.</summary>
public sealed record KpiTileOptions
{
    public required PEMS.UI.Abstractions.TranslatableText Label { get; init; }
    /// <summary>Bootstrap icon class, e.g. bi-tools; null shows no icon square.</summary>
    public string? Icon { get; init; }
    /// <summary>The icon square colour class, already resolved (bg-icon-green).</summary>
    public string IconClass { get; init; } = "bg-icon-blue";
    public string? Sub { get; init; }
    public string? Href { get; init; }
    public string? Hint { get; init; }
    /// <summary>The number as text (a stored page sets it from a data source row, SCRUM-601).</summary>
    public string? Value { get; init; }
    public bool Compact { get; init; }
    /// <summary>danger, success or warning colours the value.</summary>
    public string? Tone { get; init; }
    /// <summary>Typed Baseline look variant (e.g. minimal).</summary>
    public string? Variant { get; init; }
    public string? Css { get; init; }
    public IReadOnlyDictionary<string, object>? Attributes { get; init; }
    /// <summary>How <see cref="Value"/> is shown: empty as given; <c>percent</c> adds a percent sign (the baseline reliability KPIs).</summary>
    public string? Format { get; init; }
    /// <summary>The text when there is no value (N/A); empty shows a dash, as before.</summary>
    public PEMS.UI.Abstractions.TranslatableText? EmptyText { get; init; }
    /// <summary>R2 of the Typed Baseline (the baseline "vendors at risk" chip): the tile opens a list of these rows instead of following <see cref="Href"/>;
    /// a page fills it from a data source with the <c>navItems</c> binding. Null or empty keeps the plain tile.</summary>
    public IReadOnlyList<KpiTileItem>? Items { get; init; }
}

/// <summary>A row of the list a KPI tile opens: its text, a path of this site and an optional count.</summary>
public sealed record KpiTileItem
{
    public required PEMS.UI.Abstractions.TranslatableText Label { get; init; }
    public string? Href { get; init; }
    public int? Count { get; init; }
    public string? Key { get; init; }
}

/// <summary>The page scripts whose markup <see cref="PemsScriptTemplates"/> serves as inert templates (SCRUM-508 item 6).</summary>
public enum ScriptTemplateSet
{
    OrgChart,
    ContextDrawer,
    Layout,
    Shell,
    /// <summary>SCRUM-1022: rendered by a field with a suggestion or a check (pems-field-watch.js).</summary>
    FieldWatch,
    /// <summary>SCRUM-1022: rendered by a text area with item rows (pems-item-rows.js).</summary>
    ItemRows,
    /// <summary>SCRUM-1022: rendered by a form with side panels (pems-form-panels.js).</summary>
    FormPanels,
    /// <summary>SCRUM-1251: rendered by a draft slug field with a uniqueness check (pems-slug.js).</summary>
    Slug,
}

/// <summary>Inputs of <see cref="PemsScriptTemplates"/>: which script's templates to render into the page.</summary>
public sealed record ScriptTemplatesOptions
{
    public ScriptTemplateSet Set { get; init; }
}
