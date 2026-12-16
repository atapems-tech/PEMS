using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-845: an ordered multiSelect (an approval chain) is the searchable list, with the chosen options first in the order of the value.</summary>
public sealed class OrderedMultiSelectRenderTests
{
    private static async Task<string> RenderAsync(FieldDescriptor d, string? value)
    {
        var provider = new ServiceCollection().AddPemsUi().BuildServiceProvider();
        var renderer = provider.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
        return await renderer.RenderAsync("field", new Dictionary<string, object?> { ["Descriptor"] = d, ["Value"] = value, ["Error"] = null }, new CultureInfo("en"));
    }

    private static FieldDescriptor Chain(bool ordered) => new()
    {
        Name = "approvers",
        Label = TranslatableText.Of(("en", "Approval chain"), ("fa", "زنجیره‌ی تایید")),
        Kind = FieldKind.MultiSelect,
        Ordered = ordered,
        Options =
        [
            new FieldOption { Value = "1", Label = TranslatableText.Literal("A") },
            new FieldOption { Value = "2", Label = TranslatableText.Literal("B") },
            new FieldOption { Value = "3", Label = TranslatableText.Literal("C") }
        ]
    };

    [Fact]
    public async Task An_ordered_choice_is_a_searchable_list_with_the_chosen_values_first_in_their_order()
    {
        var html = await RenderAsync(Chain(ordered: true), "3,1");
        Assert.Contains("<select id=\"f-approvers\" name=\"approvers\"", html);
        Assert.Contains("multiple", html);
        Assert.Contains("data-pems-select", html);
        Assert.DoesNotContain("type=\"checkbox\"", html);
        var c = html.IndexOf("value=\"3\"", StringComparison.Ordinal);
        var a = html.IndexOf("value=\"1\"", StringComparison.Ordinal);
        var b = html.IndexOf("value=\"2\"", StringComparison.Ordinal);
        Assert.True(c < a && a < b, html);
    }

    [Fact]
    public async Task Without_ordered_the_choice_stays_a_group_of_checkboxes()
    {
        var html = await RenderAsync(Chain(ordered: false), "3,1");
        Assert.Contains("type=\"checkbox\"", html);
        Assert.DoesNotContain("<select", html);
    }
}
