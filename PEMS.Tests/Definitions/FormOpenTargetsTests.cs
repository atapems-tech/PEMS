using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-939, G-12 (owner decision 2026-12-03): a form opens as its own page by default, as at the baseline; "openIn": "dialog" opens a link to it in the shared dialog.</summary>
public class FormOpenTargetsTests
{
    [Theory]
    [InlineData("""{"id":"a","openIn":"dialog"}""", true)]
    [InlineData("""{"id":"a","openIn":"page"}""", false)]
    [InlineData("""{"id":"a"}""", false)]
    [InlineData("""{"id":"a","openIn":"Dialog"}""", false)]
    [InlineData("""{"id":"a","openIn":true}""", false)]
    [InlineData("not json", false)]
    [InlineData("", false)]
    public void Only_openIn_dialog_opens_the_form_in_the_dialog(string payload, bool dialog)
        => Assert.Equal(dialog, FormOpenTargets.OpensInDialog(payload));

    [Fact]
    public async Task The_layout_list_holds_the_dialog_forms_in_order_and_follows_a_republished_form()
    {
        var store = new Forms(
            new PublishedDefinition("form", "z-comment", "core", 1, """{"openIn":"dialog"}""", "h1"),
            new PublishedDefinition("form", "work-order", "core", 1, """{"id":"wo"}""", "h2"),
            new PublishedDefinition("form", "a-upload", "core", 1, """{"openIn":"dialog"}""", "h3"));
        Assert.Equal("a-upload z-comment", await FormOpenTargets.DialogFormsAsync(store));

        store.Items[1] = new PublishedDefinition("form", "work-order", "core", 2, """{"id":"wo","openIn":"dialog"}""", "h4");
        Assert.Equal("a-upload work-order z-comment", await FormOpenTargets.DialogFormsAsync(store));
    }

    [Fact]
    public async Task A_store_that_cannot_answer_leaves_every_form_on_its_page()
        => Assert.Equal("", await FormOpenTargets.DialogFormsAsync(new Broken()));

    [Fact]
    public void The_grid_script_opens_the_dialog_only_for_dialog_forms_or_a_link_that_asks_for_it()
    {
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-grid.js"));
        Assert.Contains("data-pems-dialog-forms", js);
        Assert.Contains("if (a && a.getAttribute('data-pems-modal') !== '1' && !opensInDialog(a.getAttribute('href'))) a = null;", js);
        var layout = File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", "_Layout.cshtml"));
        Assert.Contains("data-pems-dialog-forms=\"@(await PEMS.Web.Definitions.FormOpenTargets.DialogFormsAsync(DefinitionStore))\"", layout);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repository root");
    }

    private sealed class Forms(params PublishedDefinition[] items) : IDefinitionStore
    {
        public PublishedDefinition[] Items { get; } = items;
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(i => i.Kind == kind && i.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(Items.Where(i => i.Kind == kind).ToList());
    }

    private sealed class Broken : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => throw new InvalidOperationException("down");
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => throw new InvalidOperationException("down");
    }
}
