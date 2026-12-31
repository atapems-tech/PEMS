using System.Text.RegularExpressions;
using System.Text.Json;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1247: a text left out of a definition takes the engine's standard text for that place; a text given in the definition still wins.</summary>
public sealed class DefaultTextsTests
{
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, PemsJson.Options)!;

    [Fact]
    public void A_grid_column_without_a_header_takes_the_standard_one()
    {
        Assert.Equal(DefaultTexts.ActionsColumn, Read<GridColumn>("""{"key":"_actions","type":"actions"}""").Header);
        Assert.Equal("Status", Read<GridColumn>("""{"key":"status"}""").Header.Texts["en"]);
        Assert.Equal("assetNumber", Read<GridColumn>("""{"key":"assetNumber"}""").Header.Texts[TranslatableText.NeutralKey]);
        Assert.Equal("State", Read<GridColumn>("""{"key":"status","header":{"en":"State","fa":"وضعیت"}}""").Header.Texts["en"]);
    }

    [Fact]
    public void A_row_action_without_a_label_takes_the_standard_one_and_a_form_saves()
    {
        Assert.Equal("ویرایش", Read<GridRowAction>("""{"key":"edit","url":"/f/x/{id}"}""").Label.Texts["fa"]);
        Assert.Equal("Rename", Read<GridRowAction>("""{"key":"edit","label":{"en":"Rename","fa":"تغییر نام"},"url":"/f/x/{id}"}""").Label.Texts["en"]);
        Assert.Equal(DefaultTexts.Save, Read<FormDefinition>("""{"id":"x","title":{"en":"X","fa":"ایکس"},"fields":[]}""").SubmitLabel);
    }

    [Fact]
    public void The_default_is_written_out_so_the_browser_sees_the_same_text()
    {
        var json = JsonSerializer.Serialize(Read<GridColumn>("""{"key":"_actions","type":"actions"}"""), PemsJson.Options);
        Assert.Contains("عملیات", json);
    }

    private static readonly Regex Placeholder = new(@"\{\d+\}", RegexOptions.Compiled);
    private static readonly Regex Persian = new(@"[؀-ۿ]", RegexOptions.Compiled);

    [Fact]
    public void Every_engine_text_of_the_resource_is_in_fa_and_en_with_the_same_placeholders()
    {
        Assert.NotEmpty(DefaultTexts.Keys);
        foreach (var key in DefaultTexts.Keys)
        {
            var text = DefaultTexts.Text(key);
            var (en, fa) = (DefaultTexts.In(text, "en"), DefaultTexts.In(text, "fa"));
            Assert.False(string.IsNullOrWhiteSpace(en), key);
            Assert.False(string.IsNullOrWhiteSpace(fa), key);
            Assert.Equal(Placeholder.Matches(en).Select(m => m.Value).Order(), Placeholder.Matches(fa).Select(m => m.Value).Order());
            Assert.DoesNotMatch(Persian, en);
            if (Placeholder.Replace(fa, "").Any(char.IsLetter)) Assert.Matches(Persian, fa);
        }
    }

    [Fact]
    public void A_template_is_filled_in_each_language_and_a_bilingual_argument_gives_each_its_own_text()
    {
        var staged = DefaultTexts.Format("stagedImport.committed", 3, 1);
        Assert.Equal("Committed 3 approved rows (1 skipped).", staged.Texts["en"]);
        Assert.Equal("3 ردیف تأییدشده ثبت نهایی شد (1 ردیف رد شد).", staged.Texts["fa"]);
        var created = DefaultTexts.Format("success.created", TranslatableText.Of(("en", "Item"), ("fa", "قلم")));
        Assert.Equal(("Item saved.", "قلم ثبت شد."), (created.Texts["en"], created.Texts["fa"]));
        Assert.Equal("""{"en":"New","fa":"جدید"}""", DefaultTexts.Json(DefaultTexts.Text("new")).ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Null(DefaultTexts.Find("no.such.text"));
        Assert.Throws<KeyNotFoundException>(() => DefaultTexts.Text("no.such.text"));
    }

    /// <summary>A text two places share is written at one of them; the other says where it stands, and both give the same.</summary>
    [Fact]
    public void A_text_is_written_once()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(UiScripts.Root, "PEMS.UI.Abstractions", "default-texts.json")));
        var written = new[] { "columns", "rowActions", "states", "texts" }.SelectMany(group => file.RootElement.GetProperty(group).EnumerateObject()
            .Where(text => text.Value.ValueKind == JsonValueKind.Object)
            .Select(text => (Key: $"{group}.{text.Name}", Text: (text.Value.GetProperty("en").GetString(), text.Value.GetProperty("fa").GetString()))));
        Assert.Empty(written.GroupBy(w => w.Text).Where(same => same.Count() > 1).Select(same => string.Join(" = ", same.Select(w => w.Key))));
        Assert.Equal(DefaultTexts.ColumnHeader("status", null), DefaultTexts.Text("stagedImport.status"));
    }

    /// <summary>SCRUM-1445: a changed text stands before the shipped one, a language left out keeps its words, and one that cannot be filled is not
    /// used.</summary>
    [Fact]
    public void An_administrator_changes_an_engine_text_by_its_key()
    {
        const string Key = "package.refused";
        try
        {
            DefaultTexts.Change(new Dictionary<string, TranslatableText> { [Key] = TranslatableText.Of(("en", "No: {0}")), ["no.such.text"] = "x" });
            var text = DefaultTexts.Format(Key, "why");
            Assert.Equal("No: why", text.Texts["en"]);
            Assert.Equal(DefaultTexts.In(DefaultTexts.Shipped(Key)!, "fa").Replace("{0}", "why"), text.Texts["fa"]);
            Assert.Null(DefaultTexts.Find("no.such.text"));
            DefaultTexts.Change(new Dictionary<string, TranslatableText> { [Key] = TranslatableText.Of(("en", "No: {7}")) });
            Assert.Equal(DefaultTexts.In(DefaultTexts.Shipped(Key)!, "en").Replace("{0}", "why"), DefaultTexts.Format(Key, "why").Texts["en"]);
        }
        finally { DefaultTexts.Change(new Dictionary<string, TranslatableText>()); }
    }

    [Fact]
    public void The_standard_header_of_a_column_and_label_of_a_row_action_are_changed_like_every_text()
    {
        Assert.Contains("columns.status", DefaultTexts.Keys);
        try
        {
            DefaultTexts.Change(new Dictionary<string, TranslatableText> { ["columns.failureMode"] = TranslatableText.Of(("en", "Defect")), ["rowActions.down"] = TranslatableText.Of(("en", "Lower")) });
            var header = DefaultTexts.ColumnHeader("failureMode", null)!;
            Assert.Equal(("Defect", DefaultTexts.In(DefaultTexts.Shipped("columns.failureMode")!, "fa")), (header.Texts["en"], header.Texts["fa"]));
            Assert.Equal("Lower", DefaultTexts.RowActionLabel("down")!.Texts["en"]);
        }
        finally { DefaultTexts.Change(new Dictionary<string, TranslatableText>()); }
        Assert.Null(DefaultTexts.ColumnHeader(null, null));
        Assert.Null(DefaultTexts.RowActionLabel("no-such-action"));
    }

    /// <summary>SCRUM-1279: every key the engines ask for (<c>DefaultTexts.Text/Format/Find</c>, <c>ChangeSetText.Of</c>, the action conventions' <c>Std</c>) is in the resource.
    /// A key built from a prefix and a value (<c>changeSet.status.*</c>, <c>migrator.action.*</c>, ...) is checked for every value of its constants
    /// or enum by <c>PEMS.Tests.Definitions.DefaultTextPrefixKeysTests</c>, which sees the types of PEMS.Web.</summary>
    [Fact]
    public void Every_key_the_code_asks_for_is_in_the_resource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Web", "Views"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var call = new Regex(@"(?:DefaultTexts\.(?:Text|Format)|ChangeSetText\.Of|\bStd|\bEngine(?:Text|Json|Both)|\b(?:InBoth|Shipped)|\b(?:Say|Twice|PackageText\.Of)\((?!""\w+"")(?:(?:_fa|fa|persian|true|false|DefinitionChanges\.IsPersian\(culture\)),)?|\b(?:Told|Finding)\((?:[^;]*?, )??(?=""[a-z]+\.[A-Za-z0-9.]+"")|\bWorded\((?:[^""\[\n]|\[""[^""\n]*""\])+)\(?\s*""([A-Za-z0-9.-]+)""");
        var asked = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var project in new[] { "PEMS.Web", "PEMS.Application", "PEMS.Persistence", "PEMS.Infrastructure", "PEMS.UI", "PEMS.UI.Abstractions" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!.FullName, project), "*.cs", SearchOption.AllDirectories))
                foreach (Match m in call.Matches(File.ReadAllText(file))) asked.Add(m.Groups[1].Value);
        Assert.Contains("changeSet.published", asked);
        Assert.Empty(asked.Where(k => k.EndsWith('.') ? !DefaultTexts.Keys.Any(t => t.StartsWith(k, StringComparison.Ordinal)) : DefaultTexts.Find(k) is null));   // "page." + name is the start of a key
    }
}
