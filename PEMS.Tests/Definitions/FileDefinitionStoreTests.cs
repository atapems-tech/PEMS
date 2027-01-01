using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-572 (ADR-0014): the definition files are checked at load, texts need both languages, a wrong file is refused.</summary>
public sealed class FileDefinitionStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "defs-" + Guid.NewGuid());

    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private static IDefinitionPart[] Kinds()
    {
        var registry = new PemsComponentRegistry();
        return ShippedKinds.Build(registry, new ComponentManifestCatalog(registry));
    }

    private FileDefinitionStore Store(bool failOnInvalid = true) => new(Kinds(), new DefinitionLimits(), new DefinitionFileOptions { Folder = _folder, FailOnInvalid = failOnInvalid });

    private void Write(string kind, string key, string json, string appKey = "core")
    {
        var path = Path.Combine(_folder, kind, appKey, key + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    private const string OneRegion = "{\"tag\":\"div\",\"children\":[{\"region\":\"content\",\"required\":true}]}";

    // a module that holds the layout demo
    private static string Layout(string key = "demo", string fa = "نمونه", string en = "Demo", string root = OneRegion)
        => $"{{\"kind\":\"module\",\"key\":\"{key}\",\"appKey\":\"core\",\"title\":{{\"fa\":\"{fa}\",\"en\":\"{en}\"}},\"payload\":{{\"layouts\":{{\"demo\":{{\"payload\":{{\"root\":{root}}}}}}}}}}}";

    [Fact]
    public async Task A_valid_file_is_served_with_its_payload_version_and_hash()
    {
        Write("module", "demo", Layout());
        var store = Store();
        var d = await store.GetPublishedAsync("layout", "demo");
        Assert.NotNull(d);
        Assert.Equal((1, "core"), (d!.VersionNumber, d.AppKey));
        Assert.Contains("\"region\":\"content\"", d.PayloadJson);
        Assert.Equal(64, d.ContentHash.Length);
        Assert.Empty(store.Problems);
        Assert.Null(await store.GetPublishedAsync("layout", "missing"));
    }

    [Fact]
    public void A_layout_map_of_numbers_under_language_like_keys_is_not_a_text()
    {
        // SCRUM-1002: page instances carry "col": { "lg": 4 }; "lg" looks like a language code, but a text has string values only
        Write("screen", "kpi", $"{{\"kind\":\"screen\",\"key\":\"kpi\",\"title\":{{\"fa\":\"a\",\"en\":\"a\"}},\"payload\":{DefinitionTestWorld.Holding("page", "kpi", PEMS.Tests.TestSupport.ShippedDefinitions.Find("page", "kpi")!.PayloadJson)}}}");
        var store = Store(failOnInvalid: false);
        Assert.DoesNotContain(store.Problems, p => p.Message.Contains("translation", StringComparison.Ordinal));
    }

    [Theory]   // SCRUM-1026: a one-key name map ({ "id": "itemId" }) of the record engine looked like a text without "en" and stopped the start
    [InlineData("map")]
    [InlineData("match")]
    [InlineData("values")]
    [InlineData("compute")]   // SCRUM-1444: the values of a step in its short form
    [InlineData("defaults")]
    [InlineData("where")]
    [InlineData("tones")]
    public void A_one_key_name_map_is_not_a_text(string name)
    {
        Write("module", "demo", Layout(root: "{\"tag\":\"div\",\"children\":[{\"region\":\"content\",\"required\":true}],\"steps\":[{\"" + name + "\":{\"id\":\"itemId\"}}]}"));
        var store = Store(failOnInvalid: false);
        Assert.DoesNotContain(store.Problems, p => p.Message.Contains("translation", StringComparison.Ordinal));
    }

    [Fact]
    public void A_one_language_text_beside_a_name_map_is_still_refused()   // SCRUM-1026: only the named maps are skipped
    {
        Write("module", "demo", Layout(root: "{\"tag\":\"div\",\"children\":[{\"region\":\"content\",\"required\":true}],\"steps\":[{\"map\":{\"id\":\"itemId\"},\"label\":{\"fa\":\"ب\"}}]}"));
        var store = Store(failOnInvalid: false);
        Assert.Contains(store.Problems, p => p.Message.Contains("\"en\" translation", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "Demo")]
    [InlineData("نمونه", "")]
    public void A_text_without_both_languages_stops_the_start(string fa, string en)
    {
        Write("module", "demo", Layout(fa: fa, en: en));
        var ex = Assert.Throws<InvalidOperationException>(() => Store());
        Assert.Contains("translation", ex.Message);
    }

    [Fact]
    public void A_file_in_the_wrong_place_an_unknown_kind_and_bad_json_are_all_reported()
    {
        Write("module", "other", Layout("demo"));                       // the name does not match the key
        Write("widget", "x", "{\"kind\":\"widget\",\"key\":\"x\",\"title\":{\"fa\":\"a\",\"en\":\"a\"},\"payload\":{}}");
        Write("module", "broken", "{ not json");
        var store = Store(failOnInvalid: false);
        var all = string.Join("|", store.Problems.Select(p => p.File + p.Pointer + ":" + p.Message));
        Assert.Contains("module/core/other.json", all);
        Assert.Contains("must be module/core/demo.json", all);
        Assert.Contains("\"widget\" is not a kind of definition", all);
        Assert.Contains("Not valid JSON", all);
        Assert.Empty(store.All);
    }

    [Fact]
    public void The_payload_is_checked_by_its_kind()
    {
        Write("module", "demo", Layout(root: "{\"tag\":\"script\",\"children\":[{\"region\":\"content\"}]}"));
        var store = Store(failOnInvalid: false);
        Assert.Contains(store.Problems, p => p.File == "module/core/demo.json" && p.Pointer.StartsWith("/payload/layouts/demo/payload/root/tag"));
    }

    [Fact]
    public void Every_shipped_file_is_valid_and_the_layouts_are_there()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "definitions-system");
        Assert.True(Directory.Exists(shipped), "the definitions folder was not copied next to the application: " + shipped);
        var store = new FileDefinitionStore(Kinds(), new DefinitionLimits(), new DefinitionFileOptions { Folder = shipped });
        Assert.True(store.Problems.Count == 0, "invalid shipped definitions: " + string.Join(" || ", store.Problems.Select(p => $"{p.File}{p.Pointer}: {p.Message}")));
        Assert.Equal(new[] { "dashboard-page", "detail-page", "list-page", "mailbox-page", "split-page" }, store.All.Where(d => d.Kind == "layout" && !d.PayloadJson.Contains("\"program\":true")).Select(d => d.Key).Order(StringComparer.Ordinal));
        // SCRUM-437/578 pilot: the department create form, its data source and its action
        Assert.Contains(store.All, d => d.Kind == "form" && d.Key == "departments");   // SCRUM-1225: one form with a create and an edit mode
        Assert.Contains(store.All, d => d.Kind == "data-source" && d.Key == "departments-grid");
        Assert.Contains(store.All, d => d.Kind == "action" && d.Key == "departments-create");
    }
}
