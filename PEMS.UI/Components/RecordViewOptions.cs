using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// The read-only display of one record (the body of a details page). A definition names the fields; the values arrive with the options (the
// page host reads the record through the
// permission-checked data source of the page, so nothing here reads data). Reuses the label/value look of info-grid.

/// <summary>One field of a record: the key of the row property, its label and how its value is shown.</summary>
public sealed record RecordField
{
    /// <summary>The property of the row (camel case, as the grid endpoints write it).</summary>
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    /// <summary>text (default), number, date, datetime, bool (shows the yes/no texts), badge (the value as a badge) or file (the
    /// words "Download the file" in place of its storage key; <see cref="HrefTemplate"/> leads to it).</summary>
    [KnownWords("text number date datetime bool badge file html image")]
    public string Type { get; init; } = "text";
    /// <summary>The text shown for a value the row holds (<c>Open</c> to its title), as the labels of a grid column; another value shows as it is.</summary>
    public IReadOnlyDictionary<string, TranslatableText>? Labels { get; init; }
    /// <summary>The label and value take the full width of the grid (long texts).</summary>
    public bool Wide { get; init; }
    /// <summary>Shown in a monospace, left-to-right face (codes, numbers).</summary>
    public bool Mono { get; init; }
    /// <summary>A text with merge fields, <c>Dear {{name}}, your order {{code}} is ready</c>: each {{key}} is replaced by that property of the record
    /// (as text, never markup); the field's own key is ignored.</summary>
    public string? Template { get; init; }
    /// <summary>Optional link template (e.g. <c>/p/equipment-passport?id={{parentEquipmentId}}</c>); when its merged value is non-empty, renders the
    /// field value as a link.</summary>
    public string? HrefTemplate { get; init; }
    /// <summary>When true and <see cref="HrefTemplate"/> is set, opens the link inside the shared modal dialog instead of full-page navigation.</summary>
    public bool Modal { get; init; }
    /// <summary>The heading of the group this field belongs to; consecutive fields with the same Section are drawn together under that
    /// heading. Null on every field keeps the plain list.</summary>
    public TranslatableText? Section { get; init; }
    /// <summary>A Bootstrap icon class shown before the heading of <see cref="Section"/> (the first field of the group sets it).</summary>
    public string? SectionIcon { get; init; }
    /// <summary>R2 of the Typed Baseline (the baseline "No preview yet"): the text shown when this field has no value; null uses <see
    /// cref="RecordViewTexts.Empty"/>.</summary>
    public TranslatableText? EmptyText { get; init; }
    /// <summary>A link shown after <see cref="EmptyText"/> while the field has no value (the baseline "Upload a file"): a path of this site, {{key}}
    /// merged from the record.</summary>
    public string? EmptyHref { get; init; }
    /// <summary>The text of <see cref="EmptyHref"/>.</summary>
    public TranslatableText? EmptyLabel { get; init; }
}

public sealed record RecordHeroBadge
{
    public required string Key { get; init; }
    public string? Icon { get; init; }
    public TranslatableText? Prefix { get; init; }
    /// <summary>success, warning, danger, info, or neutral (default).</summary>
    public string Tone { get; init; } = "neutral";
    /// <summary>The tone by value (<c>Approved</c> to success, <c>Rejected</c> to danger); a value without an entry uses <see
    /// cref="Tone"/>.</summary>
    public IReadOnlyDictionary<string, string>? Tones { get; init; }
    /// <summary>For a badge that shows a translated text: the record property whose value picks the tone; empty = the value shown (as the
    /// toneField of a grid column).</summary>
    public string? ToneField { get; init; }
    /// <summary>The text shown for the value, as the labels of a field.</summary>
    public IReadOnlyDictionary<string, TranslatableText>? Labels { get; init; }
}

public sealed record RecordHeroAction
{
    public required TranslatableText Label { get; init; }
    public required string Href { get; init; }
    public string? Icon { get; init; }
    public bool Primary { get; init; }
    public bool Modal { get; init; }
    /// <summary>A record property that must be true for the action to show (the record says whether the user may do it); empty shows it
    /// always.</summary>
    public string? When { get; init; }
    /// <summary>The permission the page of the link asks (Module.Action): the page engine leaves the action out for a user without it.
    /// The server decides again when the page opens.</summary>
    public string? Permission { get; init; }
}

/// <summary>A message of the hero taken from a record property (a frozen note, the next step): shown only while the property has a value,
/// with an optional prefix, an icon and actions.</summary>
public sealed record RecordNotice
{
    /// <summary>The record property whose value is the text of the notice; with <see cref="Text"/> it may be empty.</summary>
    public string? Key { get; init; }
    /// <summary>R4 of the Typed Baseline (the baseline "Email is off" note): a fixed text of the notice instead of the value of <see cref="Key"/>.</summary>
    public TranslatableText? Text { get; init; }
    /// <summary>A record property that must be true for the notice to show (as an action's When); empty: the notice shows while it has a text.</summary>
    public string? When { get; init; }
    /// <summary>success, warning, danger, info (default) or neutral.</summary>
    public string Tone { get; init; } = "info";
    public string? Icon { get; init; }
    public TranslatableText? Prefix { get; init; }
    public IReadOnlyList<RecordHeroAction>? Actions { get; init; }
}

public sealed record RecordHeroChip
{
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    public string? Icon { get; init; }
    public string? Tab { get; init; }
}

public sealed record RecordHeroOptions
{
    public required string TitleKey { get; init; }
    public string? SubtitleKey { get; init; }
    public string? MetaTemplate { get; init; }
    public IReadOnlyList<RecordHeroBadge>? Badges { get; init; }
    public IReadOnlyList<RecordHeroAction>? Actions { get; init; }
    public IReadOnlyList<RecordHeroChip>? Chips { get; init; }
    public IReadOnlyList<RecordNotice>? Notices { get; init; }
    /// <summary>When true, renders a minimal 1-line collapsible header bar that expands to show full metadata.</summary>
    public bool Collapsible { get; init; }
}

/// <summary>The texts of the record view: the yes and no of a bool, the text of an empty value and of a record that is not found.</summary>
public sealed record RecordViewTexts
{
    public TranslatableText Yes { get; init; } = DefaultTexts.Text("ui.recordView.yes");
    public TranslatableText No { get; init; } = DefaultTexts.Text("ui.recordView.no");
    public TranslatableText Empty { get; init; } = TranslatableText.Of(("en", "-"), ("fa", "-"));
    public TranslatableText NotFound { get; init; } = DefaultTexts.Text("ui.recordView.notFound");
}

/// <summary>Inputs of <see cref="PemsRecordView"/>. <see cref="Values"/> is the row (property to value as text; the page host fills it from the data
/// source of the page); null means the record was not found.</summary>
public sealed record RecordViewOptions : FrameOptions
{
    public required IReadOnlyList<RecordField> Fields { get; init; }
    /// <summary>The row, by property (camel case): dates as ISO text, bool as true or false. Null: not found.</summary>
    public IReadOnlyDictionary<string, string?>? Values { get; init; }
    public RecordViewTexts Texts { get; init; } = new();
    /// <summary>The id of the element (the page host sets it from the instance id).</summary>
    public string? Id { get; init; }
    public string? Css { get; init; }
    /// <summary>Optional workspace hero header above the fields.</summary>
    public RecordHeroOptions? Hero { get; init; }
    /// <summary>R4 of the Typed Baseline: notices above the fields of a record view without a hero (a hero has its own <see
    /// cref="RecordHeroOptions.Notices"/>).</summary>
    public IReadOnlyList<RecordNotice>? Notices { get; init; }
    /// <summary>Optional standalone KPI / tab-jump chips rendered below the fields (or standalone when Fields is empty).</summary>
    public IReadOnlyList<RecordHeroChip>? Chips { get; init; }
}
