using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>What a field gives the parts it is made of: the date and time box, the tree picker and the uploader.</summary>
public partial class PemsField
{
    private DateOptions DateTimeOptions
    {
        get
        {
            var state = FieldState.From(Descriptor, Error is { IsEmpty: false });
            var jalali = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("fa", StringComparison.OrdinalIgnoreCase);
            var iso = DateTimeText.Iso(Value);
            var attributes = new Dictionary<string, object>
            {
                ["class"] = state.InputCss,
                ["id"] = state.Id,
                ["aria-describedby"] = state.DescribedBy
            };
            if (state.Invalid) attributes["aria-invalid"] = "true";
            if (Descriptor.Required) attributes["required"] = "required";
            if (Descriptor.ReadOnly) attributes["readonly"] = "readonly";

            if (!jalali)
            {
                attributes["type"] = "datetime-local";
                attributes["name"] = Descriptor.Name;
                if (iso.Length > 0) attributes["value"] = iso;
                return new DateOptions { Attributes = attributes };
            }

            var hiddenId = state.Id + "-iso";
            attributes["type"] = "text";
            attributes["dir"] = "ltr";
            attributes["autocomplete"] = "off";
            attributes["placeholder"] = "1403/01/01 08:00";
            attributes["data-jdp"] = "";
            attributes["data-pems-date-time"] = "";
            attributes["data-pems-date-target"] = "#" + hiddenId;
            var jalaliValue = DateTimeText.Jalali(iso);
            if (jalaliValue.Length > 0) attributes["value"] = jalaliValue;

            return new DateOptions
            {
                Attributes = attributes,
                Hidden = new DateHidden { Id = hiddenId, Name = Descriptor.Name, Value = iso }
            };
        }
    }

    /// <summary>SCRUM-1222: the tree picker of a select field; the button shows the label of the chosen value (from the options when it has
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
            NoResultsText = Locale.Text(tree.NoResults ?? TreeNoResults), MoreText = Locale.Text(tree.More ?? TreeMore),
            ClearText = Locale.Text(tree.Clear ?? TreeClear),
            Disabled = Descriptor.ReadOnly, Required = Descriptor.Required, LabelledBy = state.Id + "-label", DescribedBy = state.DescribedBy
        };
    }
    private static readonly TranslatableText TreeChoose = TranslatableText.Of(("en", "Select"), ("fa", "انتخاب کنید"));
    private static readonly TranslatableText TreeSearch = TranslatableText.Of(("en", "Search"), ("fa", "جستجو"));
    private static readonly TranslatableText TreeLoading = TranslatableText.Of(("en", "Loading…"), ("fa", "در حال بارگذاری…"));
    private static readonly TranslatableText TreeNoResults = TranslatableText.Of(("en", "Nothing found."), ("fa", "موردی یافت نشد."));
    private static readonly TranslatableText TreeMore = TranslatableText.Of(("en", "More"), ("fa", "بیشتر"));
    private static readonly TranslatableText TreeClear = TranslatableText.Of(("en", "Clear"), ("fa", "پاک کردن"));

    /// <summary>SCRUM-1222: the uploader of a file field; the limit is the field's, else the host's upload setting; a text left out is the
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
