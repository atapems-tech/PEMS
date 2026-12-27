using PEMS.UI.Rendering;
using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;

namespace PEMS.UI.TagHelpers;

/// <summary>For the control facade: the bound attributes put back when the built-in helper did not run.</summary>
internal static class ControlTagHelper
{
    public static void Restore(TagHelperOutput output, params (string Name, string? Value)[] bound)
    {
        foreach (var (name, value) in bound)
            if (value is not null) output.Attributes.Add(new TagHelperAttribute(name, value));
    }
}

/// <summary>
/// MVC facade for the bare input classes: <c>&lt;pems-input name="qty" type="number" size="sm" css="w-auto" /&gt;</c> becomes an <c>input</c> with
/// <c>form-control form-control-sm w-auto</c> (<c>kind="check"</c>: <c>form-check-input</c>). It keeps every other attribute the page wrote.
/// With <c>asp-for</c> it derives from the built-in input helper, so model binding, ids, values and validation attributes are the same as before;
/// the registered <c>input</c> component writes the element.
/// </summary>
[HtmlTargetElement("pems-input")]
[PemsFacade(UiKeys.Input)]
public sealed class PemsInputTagHelper(IHtmlGenerator generator, IPemsComponentRenderer renderer) : InputTagHelper(generator)
{
    /// <summary>text (default) or check.</summary>
    [HtmlAttributeName("kind")] public string Kind { get; set; } = "text";
    /// <summary>The shared size setting: sm, md (default) or lg.</summary>
    [HtmlAttributeName("size")] public string? Size { get; set; }
    [HtmlAttributeName("css")] public string? Css { get; set; }
    /// <summary>The state attributes a page decides with a condition (<c>checked="@x"</c>): written as the attribute when true, left out when false (a
    /// plain bool attribute value would print checked="False").</summary>
    [HtmlAttributeName("checked")] public bool Checked { get; set; }
    [HtmlAttributeName("disabled")] public bool Disabled { get; set; }
    [HtmlAttributeName("readonly")] public bool ReadOnly { get; set; }
    [HtmlAttributeName("required")] public bool Required { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        if (For is not null) base.Process(context, output);
        else ControlTagHelper.Restore(output, ("name", Name), ("type", InputTypeName), ("value", Value), ("form", FormName));
        if (Checked) output.Attributes.SetAttribute("checked", "checked");
        if (Disabled) output.Attributes.SetAttribute("disabled", "disabled");
        if (ReadOnly) output.Attributes.SetAttribute("readonly", "readonly");
        if (Required) output.Attributes.SetAttribute("required", "required");
        var (css, attrs) = ListRender.Page(output);
        await ListRender.Replace<PemsInput>(renderer, output, new InputOptions { Kind = Kind, Size = ComponentSize.Parse(Size),
            Css = ListRender.Fold(Css, css), Attributes = attrs });
    }
}
