using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>A record field of type html goes through the cleaner of the host each time it is shown.</summary>
public sealed class StoredMarkupTests
{
    private sealed class Cleaner : IStoredMarkup
    {
        public string Clean(string html) => html.Replace("<script>alert(1)</script>", "", StringComparison.Ordinal);
    }

    private static async Task<string> RenderAsync(string stored, bool cleaner)
    {
        var services = new ServiceCollection().AddPemsUi();
        if (cleaner) services.AddScoped<IStoredMarkup, Cleaner>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var options = new RecordViewOptions
        {
            Fields = [new RecordField { Key = "body", Label = "Body", Type = "html" }], Values = new Dictionary<string, string?> { ["body"] = stored }
        };
        return await scope.ServiceProvider.GetRequiredService<IPemsComponentRenderer>()
            .RenderAsync("record-view", new Dictionary<string, object?> { ["Options"] = options });
    }

    [Fact]
    public async Task Stored_markup_is_cleaned_when_it_is_shown()
    {
        var html = await RenderAsync("<p>Dear all</p><script>alert(1)</script>", cleaner: true);
        Assert.Contains("<p>Dear all</p>", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("<div class=\"table-responsive\"><table>", await RenderAsync("<table><tr><td>1</td></tr></table>", cleaner: true));
    }

    [Fact]
    public async Task Without_a_cleaner_the_markup_is_shown_as_text()
    {
        var html = await RenderAsync("<p>Dear all</p>", cleaner: false);
        Assert.DoesNotContain("<p>Dear all</p>", html);
        Assert.Contains("&lt;p&gt;Dear all", html);
    }
}
