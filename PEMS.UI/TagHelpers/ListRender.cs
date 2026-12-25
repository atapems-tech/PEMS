using PEMS.UI.Rendering;
using PEMS.UI.Components;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace PEMS.UI.TagHelpers;

/// <summary>What the tag helpers share: render the component for a tag and replace the tag with it.</summary>
internal static class ListRender
{
    public static async Task Replace<TComponent>(IPemsComponentRenderer renderer, TagHelperOutput output, object options, string? inner = null) where TComponent : Microsoft.AspNetCore.Components.IComponent
    {
        var parameters = new Dictionary<string, object?> { ["Options"] = options };
        if (inner is not null) parameters["ChildContent"] = BlockTagHelper.Markup(inner);
        BlockTagHelper.Replace(output, await renderer.RenderAsync<TComponent>(parameters));
    }

    /// <summary>The class and the other attributes the page wrote on the tag, kept on the component's element.</summary>
    public static (string? Css, IReadOnlyDictionary<string, object>? Attributes) Page(TagHelperOutput output)
        => (BlockTagHelper.PageClass(output), BlockTagHelper.PageAttributes(output, "class"));

    /// <summary>SCRUM-1217: the shared css setting of a facade: its <c>css</c> attribute, then the <c>class</c> the page wrote (each trimmed); null when both are empty.</summary>
    public static string? Fold(string? css, string? pageClass)
    {
        var all = string.Join(" ", new[] { css, pageClass }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
        return all.Length == 0 ? null : all;
    }

    public static async Task<string> Inner(TagHelperOutput output) => (await output.GetChildContentAsync()).GetContent();

    /// <summary>
    /// The inner markup of a tag a built-in ASP.NET Core helper has already processed: what it put before the content, the content (its own, or the page's
    /// when it set none) and what it put after. The pieces are taken out of the output so the component can write them inside its element.
    /// </summary>
    public static async Task<string> InnerAfterFramework(TagHelperOutput output)
    {
        using var writer = new StringWriter();
        output.PreContent.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        if (output.Content.IsModified) output.Content.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        else (await output.GetChildContentAsync()).WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        output.PostContent.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        output.PreContent.Clear();
        output.PostContent.Clear();
        return writer.ToString();
    }
}
