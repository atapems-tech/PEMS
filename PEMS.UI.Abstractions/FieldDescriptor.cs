using System.Text.Json.Serialization;

namespace PEMS.UI.Abstractions;

/// <summary>The input kinds a form field can take.</summary>
public enum FieldKind
{
    Text,
    TextArea,
    Number,
    Date,
    Select,
    Checkbox,
    File,
    /// <summary>Formatted text (HTML) edited with the shared rich-text editor. The posted HTML is untrusted: the server must run it through
    /// <c>FormValueSanitizer</c> / <c>IRichTextSanitizerService</c> before it is stored or shown.</summary>
    RichText,
    /// <summary>Secret text: never rendered back into the page, the browser is told not to autofill an old password.</summary>
    Password,
    /// <summary>Decimal amount typed with the decimal keypad; the value is data, formatting for display is the locale's job.</summary>
    Money,
    Time,
    /// <summary>One choice out of <see cref="FieldDescriptor.Options"/>, shown as a radio group.</summary>
    Radio,
    /// <summary>A boolean shown as a switch (a checkbox with the switch role).</summary>
    Switch,
    /// <summary>Free tags typed as one comma separated text; works without script and posts one value.</summary>
    Tags,
    /// <summary>A grid of checkboxes: <see cref="FieldDescriptor.Options"/> are the rows and <see cref="FieldDescriptor.Columns"/> the columns; it posts one
    /// list of "row|column" values.</summary>
    CheckboxMatrix,
    DateTime,
    /// <summary>Several choices out of <see cref="FieldDescriptor.Options"/> (or <see cref="FieldDescriptor.OptionsFrom"/>), shown as a group of checkboxes; it
    /// posts the chosen values, kept as one comma separated text.</summary>
    MultiSelect
}

/// <summary>One choice of a <see cref="FieldKind.Select"/> field. <see cref="Value"/> is data and is never translated.</summary>
public sealed record FieldOption
{
    public required string Value { get; init; }
    public required TranslatableText Label { get; init; }
}

/// <summary>Describes one form field as data. Code-defined pages and the metadata engine build the same type, so there is one rendering path.</summary>
public sealed record FieldDescriptor
{
    public required string Name { get; init; }
    public required TranslatableText Label { get; init; }
    public FieldKind Kind { get; init; } = FieldKind.Text;
    public bool Required { get; init; }
    public bool ReadOnly { get; init; }
    /// <summary>Not read any more (nothing is locked in a definition): only a form that a customer changed before 2026-12-26 may still hold it.</summary>
    public string? Owner { get; init; }
    public TranslatableText? HelpText { get; init; }
    public int? MaxLength { get; init; }
    public IReadOnlyList<FieldOption>? Options { get; init; }
    public IReadOnlyList<FieldOption>? Columns { get; init; }
    public TranslatableText? Placeholder { get; init; }

    /// <summary>The field is shown (and its value is used) only while this condition is true; no condition = always.</summary>
    public string? Visible { get; init; }
    /// <summary>The field is required while this condition is true (in addition to <see cref="Required"/>).</summary>
    public string? RequiredWhen { get; init; }
    /// <summary>The field is read only while this condition is true (in addition to <see cref="ReadOnly"/>); a read-only value posted by the browser is
    /// ignored.</summary>
    public string? ReadOnlyWhen { get; init; }
    public int? MinLength { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    /// <summary>A regular expression the whole value must match (checked with a time limit).</summary>
    public string? Pattern { get; init; }
    /// <summary>Extra rules: each expression must be true, else the message is the error of the field.</summary>
    public IReadOnlyList<FieldRule>? Rules { get; init; }
    /// <summary>Replaces the built-in message of a check (required, maxLength,...), in both languages.</summary>
    public FieldMessages? Messages { get; init; }
    /// <summary>The key of a data-source definition that gives the options of a Select or Radio field (resolved for the request by the pipeline).</summary>
    public string? OptionsFrom { get; init; }
    /// <summary>The same source of options written in the field itself: the payload of a data source (<c>kind</c> static or provider, <c>parameters</c>), read
    /// with the rights of the user as <see cref="OptionsFrom"/> is.</summary>
    public System.Text.Json.Nodes.JsonObject? OptionsSource { get; init; }

    /// <summary>A Select or MultiSelect whose choices come from <see cref="OptionsFrom"/> (or <see cref="OptionsSource"/>) a page at a time while the user
    /// types or scrolls, so a list of any length is not sent with the form.</summary>
    public bool Searched { get; init; }
    /// <summary>The address that answers a <see cref="Searched"/> field; the host sets it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? SearchUrl { get; init; }

    /// <summary>A Select whose choices are searched on the server while the user types (the shared paged search select): the type of the global search that
    /// answers it (<c>Equipment</c>, <c>Employee</c>,...; /SearchApi?type=...).</summary>
    public string? SearchSource { get; init; }

    /// <summary>The value a new form starts with when nothing else fills the field (a link value or a loaded record wins): the text of the value
    /// (<c>Normal</c>, <c>true</c> for a checkbox, <c>5</c>).</summary>
    [JsonConverter(typeof(ValueAsText))]
    public string? Default { get; init; }
    /// <summary>The step of a number field (<c>0.5</c>, <c>0.01</c>, <c>any</c>); without it the browser accepts whole numbers only.</summary>
    public string? Step { get; init; }
    /// <summary>The field is posted but not shown (a record id or a part code the form is opened for, filled from the link or the loaded record); the user sees
    /// no label and no input.</summary>
    public bool Hidden { get; init; }
    /// <summary>A Select whose choices follow another field: the name of that field.</summary>
    public string? DependsOn { get; init; }
    /// <summary>The key of a grid data source whose rows (<c>value</c>, <c>label</c>) are the choices for the value of the field named in
    /// <see cref="DependsOn"/>; the value is passed as <c>f.{DependsArg}</c>.</summary>
    public string? DependsSource { get; init; }
    /// <summary>The argument name of the data source that takes the value of the other field.</summary>
    public string? DependsArg { get; init; }
    /// <summary>A richText field only: the address of the action that stores a picture chosen in the editor (<c>POST /a/{key}</c>, the file in <c>file</c>,
    /// answered as JSON with the address of the picture in <c>result</c>).</summary>
    public string? UploadUrl { get; init; }
    /// <summary>A <see cref="FieldKind.MultiSelect"/> whose order counts (an approval chain): shown as the searchable list instead of checkboxes; the chosen
    /// values are posted in the order they were chosen.</summary>
    public bool Ordered { get; init; }
    /// <summary>A Select shown as the searchable dropdown whatever its number of choices.</summary>
    public bool Searchable { get; init; }
    /// <summary>A <see cref="FieldKind.CheckboxMatrix"/> with a toggle at the start of each row that ticks or clears the whole row.</summary>
    public bool RowToggles { get; init; }
    /// <summary>A <see cref="FieldKind.CheckboxMatrix"/> with a toggle in each column header that ticks or clears the column for the rows shown.</summary>
    public bool ColumnToggles { get; init; }
    /// <summary>A <see cref="FieldKind.CheckboxMatrix"/> with a text box above it that shows only the rows whose label contains the text.</summary>
    public bool RowFilter { get; init; }
    /// <summary>Choosing a value opens the form again with the value in its address (<c>?{name}={value}</c>), so the form's load and the pre-fill read it (a
    /// template fills the letter).</summary>
    public bool Reload { get; init; }
    /// <summary>A File field that takes several files (the action reads them as a list).</summary>
    public bool Multiple { get; init; }
    /// <summary>A File field offers only these extensions in the file dialog (<c>.pdf,.xlsx</c>); the upload profile of the action still decides what is
    /// accepted.</summary>
    public string? Accept { get; init; }
    public IReadOnlyDictionary<string, string>? OptionsArgs { get; init; }
    /// <summary>Columns this field takes in the form grid (1 to the form's <c>columns</c>).</summary>
    public int? Span { get; init; }
    /// <summary>The on-screen keyboard hint: numeric, decimal, tel, email, url or text; money fields get one by themselves.</summary>
    public string? InputMode { get; init; }
    /// <summary>A <see cref="FieldKind.TextArea"/> whose lines are rows of columns (<c>description | part | qty | unit</c>) is edited as a table of rows with
    /// Add and Remove (pems-item-rows.js). Null keeps the textarea.</summary>
    public FieldItemRows? ItemRows { get; init; }
    /// <summary>A text field that, once the user stops typing, asks a data source for its text and fills other fields with the one item found, or shows the
    /// items found as candidates to pick when there are several. Null: no suggestion.</summary>
    public FieldSuggest? Suggest { get; init; }
    /// <summary>A read-only result under the field, read from a data source with the field's value and other values of the form, refreshed when they change. It
    /// never writes a value. Null: no check.</summary>
    public FieldCheck? Check { get; init; }
    /// <summary>The browser's autofill hint (<c>username</c>, <c>current-password</c>, <c>new-password</c>, <c>one-time-code</c>, <c>email</c>, <c>off</c>);
    /// null keeps the default (a password field: <c>new-password</c>).</summary>
    public string? AutoComplete { get; init; }
    /// <summary>The field takes the focus when the page opens (one per page).</summary>
    public bool AutoFocus { get; init; }
    /// <summary>The writing direction of the value (<c>ltr</c> for codes, tokens and e-mail addresses on a Persian page); null follows the page.</summary>
    public string? Dir { get; init; }
    /// <summary>False turns the browser spelling check off (codes, tokens); null keeps the browser default.</summary>
    public bool? SpellCheck { get; init; }
    /// <summary>The visible lines of a text area.</summary>
    public int? Rows { get; init; }
    /// <summary>A Bootstrap icon shown inside the input at its end (<c>bi-person</c>, <c>bi-lock</c>); null shows none and the output is unchanged.</summary>
    public string? Icon { get; init; }
    /// <summary>A password field gets a show/hide button inside the input (pems-form.js switches the input type).</summary>
    public bool Reveal { get; init; }
    /// <summary>The label is read by screen readers only (a compact form that shows the placeholder instead).</summary>
    public bool LabelHidden { get; init; }
    /// <summary>The value is typed anew each time (a one-time code, a token): it is never written back into the page, as a <see cref="FieldKind.Password"/>
    /// value never is.</summary>
    public bool Secret { get; init; }
    /// <summary>The numbering scheme (<c>PurchaseOrder</c>) that gives the value on save: while the scheme is active the field shows the next number, is not
    /// required, and is read only unless the scheme lets a number be typed.</summary>
    public string? NumberedBy { get; init; }
    /// <summary>What of <paramref name="value"/> may go back into the page: never a password, never a value the definition calls secret.</summary>
    public string? Written(string? value) => Kind == FieldKind.Password || Secret ? null : value;
    /// <summary>The choices in a <paramref name="value"/> of the field: several with commas between them, or the one.</summary>
    public string[] ChosenOf(string? value) => Kind is FieldKind.MultiSelect or FieldKind.CheckboxMatrix
        ? (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray()
        : string.IsNullOrEmpty(value) ? [] : [value];
    /// <summary>A local link at the end of the line of a check box ("Remember me... Forgot password?").</summary>
    public FieldLink? Link { get; init; }
    /// <summary>A <see cref="FieldKind.Select"/> field that picks one node of a large tree (functional location, organization unit, PBS) one level at a time
    /// from <see cref="FieldTree.Source"/> (pems-tree-select.js). Null keeps the select and the output is unchanged.</summary>
    public FieldTree? Tree { get; init; }
    /// <summary>A <see cref="FieldKind.File"/> field gets drag and drop, the list of the chosen files and the size and type check before the post
    /// (pems-upload.js); <see cref="Multiple"/> and <see cref="Accept"/> apply as before. Null keeps the plain file input and the output is
    /// unchanged.</summary>
    public FieldUpload? Upload { get; init; }
    /// <summary>The name of the field the slug is made from (the English name). Null: no slug and the output is unchanged.</summary>
    public string? SlugFrom { get; init; }
    /// <summary>The slug is checked on the server while the name is typed (debounced); a taken slug is replaced by the free one the server suggests, with a
    /// note. Null: no check.</summary>
    public FieldSlugCheck? SlugCheck { get; init; }
    /// <summary>The item is published, so the slug is fixed: it no longer follows the name and is not checked, and a fa+en hint under the field says
    /// so.</summary>
    public bool SlugFrozen { get; init; }
    /// <summary>The slug is frozen while this condition (an expression over values, user and request, like <see cref="ReadOnlyWhen"/>) is true, in addition to
    /// <see cref="SlugFrozen"/>.</summary>
    public string? SlugFrozenWhen { get; init; }
}

/// <summary>The uniqueness check of a slug field.</summary>
public sealed record FieldSlugCheck
{
    public required string Url { get; init; }
    public IReadOnlyDictionary<string, string>? Scope { get; init; }
    public TranslatableText? Taken { get; init; }
}

/// <summary>The tree of a tree-picker field. The button shows the label of the chosen value from the field's options when it has them, else the value; the
/// placeholder of the field shows when nothing is chosen.</summary>
public sealed record FieldTree
{
    public required string Source { get; init; }
    public TranslatableText? Search { get; init; }
    public TranslatableText? Loading { get; init; }
    public TranslatableText? NoResults { get; init; }
    public TranslatableText? More { get; init; }
    public TranslatableText? Clear { get; init; }
}

/// <summary>The uploader of a File field.</summary>
public sealed record FieldUpload
{
    public int? MaxMb { get; init; }
    public TranslatableText? Drop { get; init; }
    public TranslatableText? Choose { get; init; }
    public TranslatableText? TooBig { get; init; }
    public TranslatableText? WrongType { get; init; }
    public TranslatableText? Remove { get; init; }
}

/// <summary><see cref="Source"/> is a data source of this host (<c>/d/{key}</c> with its query; <c>{value}</c> is the typed text, <c>{name}</c> another field
/// of the form). One item fills the fields named in <see cref="Fill"/> (field name to a value of the item).</summary>
public sealed record FieldSuggest
{
    public required string Source { get; init; }
    public required IReadOnlyDictionary<string, string> Fill { get; init; }
    public string? LabelField { get; init; }
    public TranslatableText? Ambiguous { get; init; }
    /// <summary>On a text area, only its first line is the typed text (<c>{value}</c>) and only a change of that line asks again. False: the whole value, on a
    /// text field.</summary>
    public bool FirstLine { get; init; }
}

/// <summary><see cref="Source"/> as in <see cref="FieldSuggest"/>.</summary>
public sealed record FieldCheck
{
    public required string Source { get; init; }
    public IReadOnlyList<string>? Columns { get; init; }
    public string? ToneField { get; init; }
    public IReadOnlyDictionary<string, string>? Tones { get; init; }
    public TranslatableText? Found { get; init; }
    public TranslatableText? Empty { get; init; }
}

/// <summary>The columns and texts of an item-rows field (<see cref="FieldDescriptor.ItemRows"/>). Null texts use the library's (Add item, Remove, "{0} (not
/// catalogued)").</summary>
public sealed record FieldItemRows
{
    public required IReadOnlyList<FieldItemColumn> Columns { get; init; }
    /// <summary>The order of the rows counts: each has buttons that move it up and down.</summary>
    public bool Movable { get; init; }
    public TranslatableText? Add { get; init; }
    public TranslatableText? Remove { get; init; }
    /// <summary>Shown under a lookup value that is not one of the source's items (the baseline "Use {0} (not catalogued)"); <c>{0}</c> is the value.</summary>
    public TranslatableText? NotCatalogued { get; init; }
}

/// <summary>One column of an item-rows field.</summary>
public sealed record FieldItemColumn
{
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    public string Kind { get; init; } = "text";
    public string? Source { get; init; }
    public string? ValueField { get; init; }
    public string? LabelField { get; init; }
    public IReadOnlyDictionary<string, string>? Fill { get; init; }
    public IReadOnlyList<FieldOption>? Options { get; init; }
}

/// <summary>A rule of a field or of the whole form: <see cref="Expression"/> must be true, otherwise <see cref="Message"/> is shown (on <see cref="Field"/> of
/// a form rule, else on the form).</summary>
public sealed record FieldRule
{
    public required string Expression { get; init; }
    public required TranslatableText Message { get; init; }
    /// <summary>Form rules only: the field that shows the message.</summary>
    public string? Field { get; init; }
}

/// <summary>A link beside a field: its text and a path of this site.</summary>
public sealed record FieldLink
{
    public required TranslatableText Label { get; init; }
    public required string Href { get; init; }
}

/// <summary>Messages a field overrides; a missing one keeps the engine's built-in text.</summary>
public sealed record FieldMessages
{
    public TranslatableText? Required { get; init; }
    public TranslatableText? MaxLength { get; init; }
    public TranslatableText? MinLength { get; init; }
    public TranslatableText? Pattern { get; init; }
    public TranslatableText? Min { get; init; }
    public TranslatableText? Max { get; init; }
    public TranslatableText? Invalid { get; init; }
    public TranslatableText? NotAllowed { get; init; }
}
