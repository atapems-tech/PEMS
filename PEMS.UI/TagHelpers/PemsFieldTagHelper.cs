using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>
/// MVC facade for <see cref="PemsField"/>. Takes label, required flag and kind from the model metadata, the value from the model and
/// the first error from ModelState, so existing views migrate with a one-line change and keep model binding and validation.
/// </summary>
[HtmlTargetElement("pems-field", Attributes = "asp-for", TagStructure = TagStructure.WithoutEndTag)]
[PemsFacade(UiKeys.Field)]
public sealed class PemsFieldTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("asp-for")] public ModelExpression For { get; set; } = default!;
    [HtmlAttributeName("kind")] public FieldKind? Kind { get; set; }
    [HtmlAttributeName("help")] public string? Help { get; set; }
    /// <summary>SCRUM-1218: the label the view writes (already localised); null uses the model's display name.</summary>
    [HtmlAttributeName("label")] public string? Label { get; set; }
    [HtmlAttributeName("placeholder")] public string? Placeholder { get; set; }
    [HtmlAttributeName("autocomplete")] public string? AutoComplete { get; set; }
    [HtmlAttributeName("autofocus")] public bool AutoFocus { get; set; }
    [HtmlAttributeName("dir")] public string? Dir { get; set; }
    [HtmlAttributeName("spellcheck")] public bool? SpellCheck { get; set; }
    [HtmlAttributeName("rows")] public int? Rows { get; set; }
    /// <summary>SCRUM-1218: true makes the field required although the model does not say so (a value the action checks itself).</summary>
    [HtmlAttributeName("required")] public bool? Required { get; set; }
    /// <summary>SCRUM-1218: the choices of a select (the view builds them from its model; the labels are already localised).</summary>
    [HtmlAttributeName("options")] public IReadOnlyList<FieldOption>? Options { get; set; }
    /// <summary>SCRUM-1013: a Bootstrap icon inside the input (bi-person).</summary>
    [HtmlAttributeName("icon")] public string? Icon { get; set; }
    /// <summary>SCRUM-1013: a password field gets a show/hide button.</summary>
    [HtmlAttributeName("reveal")] public bool Reveal { get; set; }
    /// <summary>SCRUM-1013: the label is read by screen readers only (the placeholder shows what to type).</summary>
    [HtmlAttributeName("label-hidden")] public bool LabelHidden { get; set; }
    /// <summary>SCRUM-1013: the value goes back with the form as a hidden input (a return address); nothing is shown.</summary>
    [HtmlAttributeName("hidden")] public bool Hidden { get; set; }
    /// <summary>SCRUM-1251: a slug field made from the named field (the English name): read-only, it follows that field while the item is a draft.</summary>
    [HtmlAttributeName("slug-from")] public string? SlugFrom { get; set; }
    /// <summary>SCRUM-1251: the local address that says whether the slug is free among its siblings (<see cref="FieldSlugCheck"/>).</summary>
    [HtmlAttributeName("slug-check")] public string? SlugCheck { get; set; }
    /// <summary>SCRUM-1251: the fields sent with the check, comma separated <c>argument=field</c> (or <c>name</c> when both are the same): the module, model or parent the slug is unique within.</summary>
    [HtmlAttributeName("slug-scope")] public string? SlugScope { get; set; }
    /// <summary>SCRUM-1251: the item is published, so the slug is fixed.</summary>
    [HtmlAttributeName("slug-frozen")] public bool SlugFrozen { get; set; }

    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = default!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var meta = For.Metadata;
        var name = ViewContext.ViewData.TemplateInfo.GetFullHtmlFieldName(For.Name);
        var kind = Kind ?? InferKind(meta.ModelType, meta.DataTypeName);
        var rules = meta.ValidatorMetadata;
        var length = rules.OfType<StringLengthAttribute>().FirstOrDefault();
        var range = rules.OfType<RangeAttribute>().FirstOrDefault();
        var descriptor = new FieldDescriptor
        {
            Name = name,
            Label = TranslatableText.Literal(Text(Label) ?? meta.DisplayName ?? meta.PropertyName ?? For.Name),
            Kind = kind,
            Required = Required ?? meta.IsRequired,
            ReadOnly = meta.IsReadOnly,
            HelpText = TranslatableText.Literal(Help),
            // SCRUM-1218: the model's validation attributes become the same descriptor rules a form definition writes
            MaxLength = length?.MaximumLength ?? rules.OfType<MaxLengthAttribute>().FirstOrDefault()?.Length,
            MinLength = length is { MinimumLength: > 0 } ? length.MinimumLength : rules.OfType<MinLengthAttribute>().FirstOrDefault()?.Length,
            Pattern = rules.OfType<RegularExpressionAttribute>().FirstOrDefault()?.Pattern,
            Min = Number(range?.Minimum),
            Max = Number(range?.Maximum),
            InputMode = meta.DataTypeName == "EmailAddress" || rules.OfType<EmailAddressAttribute>().Any() ? "email" : null,
            Placeholder = string.IsNullOrEmpty(Placeholder) ? null : TranslatableText.Literal(Text(Placeholder)),
            AutoComplete = AutoComplete,
            AutoFocus = AutoFocus,
            Dir = Dir,
            SpellCheck = SpellCheck,
            Rows = Rows,
            Options = Options,
            Icon = Icon,
            Reveal = Reveal,
            LabelHidden = LabelHidden,
            Hidden = Hidden,
            SlugFrom = string.IsNullOrWhiteSpace(SlugFrom) ? null : SlugFrom,
            SlugCheck = string.IsNullOrWhiteSpace(SlugCheck) ? null : new FieldSlugCheck
            {
                Url = SlugCheck,
                Scope = string.IsNullOrWhiteSpace(SlugScope) ? null : SlugScopeOf(SlugScope)
            },
            SlugFrozen = SlugFrozen
        };

        TranslatableText? error = null;
        string? attempted = null;
        if (ViewContext.ModelState.TryGetValue(name, out var entry))
        {
            // MVC has already localised the message (data annotations / validation attributes), so it enters as a language-neutral text.
            if (entry.Errors.Count > 0) error = TranslatableText.Literal(entry.Errors[0].ErrorMessage);
            attempted = entry.AttemptedValue;                       // what the user typed, like the built-in input tag helper
        }

        var html = await renderer.RenderAsync<PemsField>(new Dictionary<string, object?>
        {
            [nameof(PemsField.Descriptor)] = descriptor,
            [nameof(PemsField.Value)] = attempted ?? FormatValue(For.Model, kind),
            [nameof(PemsField.Error)] = error
        });

        output.TagName = null;
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Content.SetHtmlContent(html);
    }

    /// <summary>SCRUM-1251: <c>module=moduleSlug, model</c> as argument name to field name (a name alone is both).</summary>
    private static Dictionary<string, string> SlugScopeOf(string text)
    {
        var scope = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var at = part.IndexOf('=');
            var argument = at < 0 ? part : part[..at].Trim();
            var field = at < 0 ? part : part[(at + 1)..].Trim();
            if (argument.Length > 0 && field.Length > 0) scope[argument] = field;
        }
        return scope;
    }

    /// <summary>A range bound as a decimal; a bound a decimal cannot hold (double.MaxValue, a date) is no bound for the field.</summary>
    private static decimal? Number(object? bound)
    {
        try { return bound is null ? null : Convert.ToDecimal(bound, System.Globalization.CultureInfo.InvariantCulture); }
        catch (Exception e) when (e is OverflowException or FormatException or InvalidCastException) { return null; }
    }

    /// <summary>A text the view wrote with <c>@Localizer[...]</c> reaches a string attribute HTML-encoded; the component encodes it once itself.</summary>
    private static string? Text(string? value) => string.IsNullOrEmpty(value) ? null : System.Net.WebUtility.HtmlDecode(value);

    /// <summary>Values go through the invariant formats HTML inputs require (a date input only accepts yyyy-MM-dd).</summary>
    private static string? FormatValue(object? model, FieldKind kind) => model switch
    {
        null => null,
        DateTime d when kind == FieldKind.DateTime => d.ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => model.ToString()
    };

    private static FieldKind InferKind(Type type, string? dataType)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (dataType == "Password") return FieldKind.Password;
        if (dataType == "Currency") return FieldKind.Money;
        if (dataType == "Time" || t == typeof(TimeOnly)) return FieldKind.Time;
        if (t == typeof(bool)) return FieldKind.Checkbox;
        if (t == typeof(DateTime) || t == typeof(DateOnly)) return FieldKind.Date;
        if (t == typeof(int) || t == typeof(long) || t == typeof(decimal) || t == typeof(double)) return FieldKind.Number;
        if (dataType == "MultilineText") return FieldKind.TextArea;
        return FieldKind.Text;
    }
}
