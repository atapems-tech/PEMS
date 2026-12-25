using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.UI.Components;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1269: drafts are shown as they will look, derived by the engines of run time from the drafts over the published definitions, with sample rows and without reading a table.</summary>
public sealed class DraftPreviewTests : IDisposable
{
    private const string Model = """
        { "model": { "module": "preview-shop", "slug": "order", "titleField": "code" }, "fields": [
          { "slug": "code", "type": "text", "title": { "en": "Order code", "fa": "کد سفارش" } },
          { "slug": "due", "type": "date", "title": { "en": "Due day", "fa": "روز سررسید" } } ] }
        """;

    private const string Flow = """
        { "flow": { "slug": "order", "model": "order" },
          "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "check", "title": { "en": "Checked", "fa": "بررسی‌شده" } },
                        { "slug": "done", "title": { "en": "Done", "fa": "تمام" }, "final": true }, { "slug": "lost", "title": { "en": "Lost", "fa": "گم" } } ],
          "transitions": [ { "slug": "send", "title": { "en": "Send", "fa": "ارسال" }, "from": ["draft"], "to": "check" },
                           { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": ["draft", "check"], "to": "done" }, { "slug": "note", "from": ["check"], "to": "check" } ] }
        """;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en"), Persian = CultureInfo.GetCultureInfo("fa");
    private readonly FileDefinitionStore _files;
    private readonly IPemsComponentRenderer _renderer;
    private readonly ComponentManifestCatalog _catalog;

    public DraftPreviewTests()
    {
        var ui = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        (_renderer, _catalog) = (ui.GetRequiredService<IPemsComponentRenderer>(), ui.GetRequiredService<ComponentManifestCatalog>());
        var kinds = ShippedKinds.Build(ui.GetRequiredService<IPemsComponentRegistry>(), _catalog);
        _files = new FileDefinitionStore(kinds, new DefinitionLimits(), new DefinitionFileOptions { Folder = Path.Combine(AppContext.BaseDirectory, "definitions-system"), Watch = false }, FilesOwnership.For(kinds));
    }

    public void Dispose() => _files.Dispose();

    private DraftPreview Preview(params (string Kind, string Payload)[] drafts)
        => new(_files, new DraftedDefinitions(drafts.Select(d => new DraftedRow(d.Kind, "preview-shop.order", "core", 1, null, null, d.Payload))), _renderer, _catalog, ["record"], ["record-options"]);

    private static async Task<string> HtmlAsync(DraftPreview preview, string kind, string key, CultureInfo culture)
    {
        var screen = (await preview.ScreensAsync()).Single(s => (s.Kind, s.Key) == (kind, key));
        var page = await preview.RenderAsync(screen, new PipelineRequest(kind, key, "core", culture.Name, []), culture);
        Assert.Empty(page.Problems);
        return System.Net.WebUtility.HtmlDecode(page.Html);
    }

    [Fact]
    public async Task A_model_that_is_not_published_shows_its_list_its_details_and_its_form()
        => Assert.Equal(["page:preview-shop.order", "page:preview-shop.order._detail", "form:preview-shop.order"], (await Preview(("model", Model)).ScreensAsync()).Select(s => s.Reference));

    [Theory]
    [InlineData("en", "Order code", "Sample 1")]
    [InlineData("fa", "کد سفارش", "نمونه")]
    public async Task The_list_is_a_table_of_its_columns_with_sample_rows(string culture, string header, string cell)
    {
        var html = await HtmlAsync(Preview(("model", Model)), "page", "preview-shop.order", CultureInfo.GetCultureInfo(culture));
        Assert.Contains(header, html);
        Assert.Contains(cell, html);
        Assert.DoesNotContain("data-pems-grid", html);   // no list waits for a script
    }

    [Fact]
    public async Task The_list_shows_its_columns_as_wide_as_they_are_defined()   // SCRUM-1412
    {
        var grid = new DataGridOptions { Id = "orders", Url = "/d/orders", Columns = [new GridColumn { Key = "code", Width = 260 }, new GridColumn { Key = "secret", Width = 90, Hidden = true }] };
        var html = await new SampleComponentRenderer(_renderer).RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = grid }, English);
        Assert.Contains("inline-size:260px", html);
        Assert.DoesNotContain("inline-size:90px", html);
    }

    [Fact]
    public async Task The_details_and_the_form_show_every_field_of_the_draft()
    {
        var preview = Preview(("model", Model));
        var details = await HtmlAsync(preview, "page", "preview-shop.order._detail", English);
        Assert.Contains("Due day", details);
        Assert.Contains("Sample 1", details);
        var form = await HtmlAsync(preview, "form", "preview-shop.order", Persian);
        Assert.Contains("روز سررسید", form);
        Assert.Contains("name=\"code\"", form);
    }

    [Fact]
    public async Task Two_drafts_of_one_set_are_shown_together_and_the_flow_is_a_picture()
    {
        var preview = Preview(("model", Model), ("flow", Flow));
        Assert.Contains("workflow:preview-shop.order", (await preview.ScreensAsync()).Select(s => s.Reference));
        var html = await HtmlAsync(preview, "workflow", "preview-shop.order", English);
        Assert.Contains("Checked", html);
        Assert.Contains("<svg", html);
    }

    [Fact]
    public void A_status_stands_as_many_rows_down_as_it_is_steps_away_and_one_no_step_reaches_stands_apart()
    {
        var picture = FlowPicture.Of((JsonObject)JsonNode.Parse(Flow)!, English);
        Assert.Equal(["draft:0", "check:1", "done:1", "lost:2"], picture.Nodes.Select(n => $"{n.Id}:{n.Layer}"));
        Assert.Equal(["draft>check Send", "draft>done Close", "check>done Close"], picture.Links.Select(l => $"{l.From}>{l.To} {l.Label}"));   // a step that stays has no arrow
        Assert.Equal(["primary", null, "success", null], picture.Nodes.Select(n => n.Tone));
        Assert.Empty(FlowPicture.Of([], English).Nodes);
    }

    [Fact]
    public void A_record_keeps_its_values_and_gets_a_sample_for_the_missing_ones()
    {
        var record = new RecordViewOptions { Fields = [new() { Key = "a", Label = "A" }, new() { Key = "b", Label = "B", Type = "date" }], Values = new Dictionary<string, string?> { ["a"] = "kept" } };
        var values = SampleComponentRenderer.Filled(record, English).Values!;
        Assert.Equal("kept", values["a"]);
        Assert.Equal("2026-03-22T00:00:00", values["b"]);
    }

    [Fact]
    public void The_asked_screen_is_shown_else_the_one_of_the_reference_else_the_first()
    {
        PreviewScreen a = new("page", "m.x", "core", null), b = new("form", "m.x", "core", null), c = new("page", "m.y", "core", null);
        Assert.Equal(c, DefinitionPreviewHostController.Shown([a, b, c], "page:m.y", "core:model:m.x"));
        Assert.Equal(b, DefinitionPreviewHostController.Shown([a, b, c], null, "core:form:m.x"));
        Assert.Equal(c, DefinitionPreviewHostController.Shown([a, b, c], "page:gone", "core:model:m.y@stored"));
        Assert.Equal(a, DefinitionPreviewHostController.Shown([a, b, c], null, "core:module:m"));
        Assert.Null(DefinitionPreviewHostController.Shown([], null, null));
    }

    [Fact]
    public void The_document_lists_the_other_screens_and_lets_the_browser_send_and_run_nothing()
    {
        var html = DefinitionPreviewHostController.Document(new DefinitionPreviewHostController.PreviewOptions("en", "ltr", "light"), "/preview/definition?ref=x", "t", new RenderedPage("", null, []),
            [new("Page: A", "/preview/definition?ref=x&show=page%3Aa", true), new("Form: A", "/preview/definition?ref=x&show=form%3Aa", false)]);
        Assert.Contains("href=\"/preview/definition?ref=x&amp;show=form%3Aa&amp;culture=en&amp;dir=ltr&amp;theme=light\">Form: A</a>", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("form-action 'none'", DefinitionPreviewHostController.Policy);
        Assert.StartsWith("default-src 'none'", DefinitionPreviewHostController.Policy);
        Assert.DoesNotContain("script-src", DefinitionPreviewHostController.Policy);
    }
}
