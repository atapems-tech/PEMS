using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1562: what the program shows itself is read-only in the editor.</summary>
public sealed class ProgramPagesTests
{
    [Theory]
    [InlineData("screens", "admin.account-reset")]
    [InlineData("layouts", "form-showcase")]
    public void What_the_program_shows_itself_cannot_be_changed_or_removed(string section, string key)
    {
        var admin = JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", "admin.json")))!["payload"]!.ToJsonString();
        Assert.Empty(ReadOnlyParts.Changed("module", admin, admin));
        var draft = JsonNode.Parse(admin)!;
        draft[section]![key]!["title"]!["en"] = "Other";
        Assert.Contains(ReadOnlyParts.Changed("module", admin, draft.ToJsonString()), e => e.Code == "read-only");
        draft[section]!.AsObject().Remove(key);
        Assert.Contains(ReadOnlyParts.Changed("module", admin, draft.ToJsonString()), e => e.Code == "read-only");
        draft = JsonNode.Parse(admin)!;
        draft["layouts"]!["list-page"]!["title"]!["en"] = "Other";   // the layouts of every other page stay free
        Assert.Empty(ReadOnlyParts.Changed("module", admin, draft.ToJsonString()));
    }

    [Fact]   // one finding closes the whole module for a publish
    public void Every_shipped_module_screen_can_be_published()
    {
        var screens = ShippedDefinitions.All(SlugKinds.Screen)
            .Where(d => Slug.TryParseKey(SlugKinds.Screen, d.Key, out _, out var model, out _) && model is null).ToList();
        Assert.Contains(screens, s => s.Key == "admin.status");
        Assert.Empty(screens.SelectMany(s => ScreenFields.ModuleScreen(JsonNode.Parse(s.PayloadJson)!.AsObject()).Select(e => $"{s.Key} {e.Pointer} {e.Code}")));
        Assert.Single(ScreenFields.ModuleScreen(new JsonObject { ["pages"] = new JsonObject() }));   // pages alone are only the program's
    }
}
