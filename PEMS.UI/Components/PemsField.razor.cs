using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>What a field gives the parts it is made of: the date and time box, the tree picker and the uploader.</summary>
public partial class PemsField
{
    private bool IsJalaliDate => Descriptor.Kind is FieldKind.Date or FieldKind.DateTime && DateOptions.IsJalali;

    private DateOptions JalaliOptions(FieldState state, string? placeholder, string? watch)
    {
        var attributes = new Dictionary<string, object>
        {
            ["autofocus"] = Descriptor.AutoFocus, ["required"] = Descriptor.Required, ["readonly"] = Descriptor.ReadOnly
        };
        if (placeholder is not null) attributes["placeholder"] = placeholder;
        if (state.DescribedBy is { } described) attributes["aria-describedby"] = described;
        if (state.Invalid) attributes["aria-invalid"] = "true";
        return DateOptions.Jalali(state.Id, Descriptor.Name, Value, state.InputCss, Descriptor.Kind == FieldKind.DateTime, watch, attributes);
    }

    /// <summary>The tree picker of a select field; the button shows the label of the chosen value (from the options when it has
    /// them) or the placeholder.</summary>
    private TreeSelectOptions TreeOptions(FieldState state, string? placeholderAttr)
    {
        var tree = Descriptor.Tree!;
        var chosen = string.IsNullOrEmpty(Value) ? null : (Descriptor.Options ?? []).FirstOrDefault(x => x.Value == Value) is { } option
            ? Locale.Stored(option.Label) : Value;
        return new TreeSelectOptions
        {
            Name = Descriptor.Name, Id = state.Id, Value = Value, SelectedText = chosen, Url = tree.Source,
            Placeholder = placeholderAttr ?? Locale.Text(TreeChoose), SearchLabel = Locale.Text(tree.Search ?? TreeSearch),
            LoadingText = Locale.Text(tree.Loading ?? TreeLoading),
            NoResultsText = Locale.Text(tree.NoResults ?? TreeNoResults), ErrorText = Locale.Text(DefaultTexts.Text("select.error")),
            MoreText = Locale.Text(tree.More ?? TreeMore),
            ClearText = Locale.Text(tree.Clear ?? TreeClear),
            Disabled = Descriptor.ReadOnly, Required = Descriptor.Required,
            RequiredText = Locale.Text(DefaultTexts.Text("validation.required")), LabelledBy = state.Id + "-label", DescribedBy = state.DescribedBy
        };
    }
    private static TranslatableText TreeChoose => DefaultTexts.Text("ui.field.treeChoose");
    private static TranslatableText TreeSearch => DefaultTexts.Text("ui.field.treeSearch");
    private static TranslatableText TreeLoading => DefaultTexts.Text("ui.field.treeLoading");
    private static TranslatableText TreeNoResults => DefaultTexts.Text("ui.field.treeNoResults");
    private static TranslatableText TreeMore => DefaultTexts.Text("ui.field.treeMore");
    private static TranslatableText TreeClear => DefaultTexts.Text("ui.field.treeClear");

    /// <summary>The uploader of a file field; the limit is the field's, else the host's upload setting; a text left out is the
    /// built-in one.</summary>
    private UploaderOptions UploadOptions(FieldState state)
    {
        var up = Descriptor.Upload!;
        var d = UploaderTexts.Default;
        var attributes = new Dictionary<string, object>();
        if (!string.IsNullOrEmpty(state.DescribedBy)) attributes["aria-describedby"] = state.DescribedBy;
        if (state.Invalid) attributes["aria-invalid"] = "true";
        return new UploaderOptions
        {
            Name = Descriptor.Name, Id = state.Id, Accept = Descriptor.Accept, Multiple = Descriptor.Multiple, Required = Descriptor.Required,
            MaxMb = up.MaxMb ?? (Services.GetService(typeof(IUploadLimits)) as IUploadLimits)?.MaxFileSizeMb,
            Texts = new UploaderTexts { Drop = up.Drop ?? d.Drop, Choose = up.Choose ?? d.Choose, TooBig = up.TooBig ?? d.TooBig,
            WrongType = up.WrongType ?? d.WrongType, Remove = up.Remove ?? d.Remove },
            Attributes = attributes
        };
    }
}
