using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-942, SCRUM-943: the kpi tile shows a stored value in its format (percent) and a text of its own when there is no value (N/A); without them it is unchanged.</summary>
public sealed class KpiTileFormatTests : IAsyncLifetime
{
    private ServiceProvider _provider = default!;
    private IPemsComponentRenderer _renderer = default!;

    public Task InitializeAsync()
    {
        _provider = new ServiceCollection().AddPemsUi().BuildServiceProvider();
        _renderer = _provider.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    private async Task<string> Value(KpiTileOptions options, string culture = "en")
    {
        var html = System.Net.WebUtility.HtmlDecode(await _renderer.RenderAsync("kpi-tile", new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo(culture)));
        var start = html.IndexOf("class=\"kpi-value", StringComparison.Ordinal);
        start = html.IndexOf('>', start) + 1;
        return html[start..html.IndexOf('<', start)];
    }

    private static KpiTileOptions Tile(string? value) => new() { Label = TranslatableText.Of(("en", "Availability"), ("fa", "دسترس‌پذیری")), Value = value };

    [Fact]
    public async Task Without_a_format_or_empty_text_the_tile_is_unchanged()
    {
        Assert.Equal("92.5", await Value(Tile("92.5")));
        Assert.Equal("-", await Value(Tile(null)));
    }

    [Fact]
    public async Task Percent_adds_the_sign_once_and_the_empty_text_replaces_the_dash_in_each_language()
    {
        Assert.Equal("92.5%", await Value(Tile("92.5") with { Format = "percent" }));
        Assert.Equal("92.5%", await Value(Tile("92.5%") with { Format = "percent" }));
        var na = Tile("") with { Format = "percent", EmptyText = TranslatableText.Of(("en", "N/A"), ("fa", "ناموجود")) };
        Assert.Equal("N/A", await Value(na));
        Assert.Equal("ناموجود", await Value(na, "fa"));
    }
    [Fact]
    public async Task A_tile_with_rows_opens_their_list_and_keeps_its_value_and_label()
    {
        // R2 of the Typed Baseline (F-b): the VDR "vendors at risk" chip opened the list of those vendors
        var options = new KpiTileOptions
        {
            Label = TranslatableText.Of(("en", "At risk")), Value = "2", Href = "/p/ignored",
            Items = [new KpiTileItem { Label = TranslatableText.Of(("en", "Acme")), Href = "/p/vendor?id=1", Count = 3 }, new KpiTileItem { Label = TranslatableText.Of(("en", "Beta")), Href = "http://x.example" }]
        };
        var html = System.Net.WebUtility.HtmlDecode(await _renderer.RenderAsync("kpi-tile", new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo("en")));
        Assert.Contains("<details class=\"kpi-card kpi-link text-decoration-none kpi-popover\"", html);
        Assert.Contains("<a href=\"/p/vendor?id=1\">Acme</a>", html);
        Assert.Contains(">3</span>", html);
        Assert.Contains("<span>Beta</span>", html);                       // an address no page may link to is text
        Assert.DoesNotContain("/p/ignored", html);                         // the tile opens its list instead
        Assert.Equal("2", await Value(options));
        Assert.DoesNotContain("<details", System.Net.WebUtility.HtmlDecode(await _renderer.RenderAsync("kpi-tile", new Dictionary<string, object?> { ["Options"] = options with { Items = [] } }, new CultureInfo("en"))));
    }
}
