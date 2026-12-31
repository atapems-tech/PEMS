using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// Batch 5: the filters of a report or search page are a definition. The bar is a GET form: the values come back as the query of the
// page (/p/report?projectId=3), the page puts them into the urls of its grids (/d/key?f.projectId={{params.projectId}}) and the read operation takes them
// as arguments. Nothing here reads data; a select gets its choices from the definition or from the page host (bindings.filterOptions).

/// <summary>One choice of a select filter.</summary>
public sealed record PageFilterOption
{
    public required string Value { get; init; }
    public required TranslatableText Label { get; init; }
}

/// <summary>One filter: <c>select</c> (the choices, or text of a data source), <c>text</c> or <c>date</c>. <see cref="Value"/> is the value now on the page
/// (usually {{params.name}}).</summary>
public sealed record PageFilterField
{
    public required string Name { get; init; }
    public required TranslatableText Label { get; init; }
    /// <summary>The value type: select, text or date.</summary>
    [KnownWords("select text date")]
    public string Kind { get; init; } = "select";
    /// <summary>A value kept in the query when the filters are applied (the id of the record of a details page), not shown; the same flag as
    /// <c>FieldDescriptor.Hidden</c>.</summary>
    public bool Hidden { get; init; }
    public string? Value { get; init; }
    public IReadOnlyList<PageFilterOption> Options { get; init; } = [];
    /// <summary>The address (a path of this site) that searches the choices as the user types; <see cref="Options"/> then holds only the one
    /// now on the page. The page host gives it (<c>"searched": true</c> of <c>bindings.filterOptions</c>).</summary>
    public string? SearchUrl { get; init; }
    /// <summary>The empty choice of this select (the baseline "All projects"); null uses the bar's <see cref="PageFiltersOptions.All"/>.</summary>
    public TranslatableText? AllText { get; init; }

    /// <summary>The filter narrows the page now: it is shown and has a value, for a select one of its choices.</summary>
    internal bool InUse => !Hidden && !string.IsNullOrWhiteSpace(Value) && (Kind != "select" || Options.Any(o => o.Value == Value));
}

/// <summary>Inputs of <see cref="PemsPageFilters"/>. <see cref="ResetUrl"/> is the page without a query.</summary>
public sealed record PageFiltersOptions : FrameOptions
{
    public string? Id { get; init; }
    public string? Css { get; init; }
    public IReadOnlyList<PageFilterField> Fields { get; init; } = [];
    public string? ResetUrl { get; init; }
    public TranslatableText Submit { get; init; } = DefaultTexts.Text("ui.pageFilters.submit");
    public TranslatableText All { get; init; } = DefaultTexts.Text("ui.pageFilters.all");

    /// <summary>The bar stands in the frame of a list, which opens it with its own tool: the form only, without the button of the bar.</summary>
    internal bool Docked { get; init; }
}
