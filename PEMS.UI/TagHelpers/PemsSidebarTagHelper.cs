using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.TagHelpers;

/// <summary>MVC facade for <see cref="PemsSidebar"/>: <c>&lt;pems-sidebar items="@nodes" /&gt;</c> in the layout writes the product sidebar from the nodes
/// the host built (B12, SCRUM-1142).</summary>
[HtmlTargetElement("pems-sidebar", TagStructure = TagStructure.WithoutEndTag)]
[PemsFacade(UiKeys.Sidebar)]
public sealed class PemsSidebarTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("items")] public IReadOnlyList<SidebarNodeOptions> Items { get; set; } = [];
    [HtmlAttributeName("id")] public string Id { get; set; } = "pemsSidebar";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        BlockTagHelper.Replace(output, await renderer.RenderAsync<PemsSidebar>(new Dictionary<string, object?>
        {
            [nameof(PemsSidebar.Options)] = new SidebarOptions { Id = Id, Items = Items }
        }));
    }
}
