using System.Text.Json.Nodes;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Functions.Documents;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2g): the readers of the vendor document models after the entities VDRItem, VDRSubmission, DocumentComment and DocumentHold left the EF model: they read the rows of the
/// models through <see cref="PEMS.Application.Interfaces.IRecordRows"/> (here the in-memory <see cref="FakeRecordRows"/>), with the access and the answers they had. The SQL behind the real
/// implementation and the model's own rules are checked on a running main against the test copy of the database.
/// </summary>
public class Wave2gVdrTests
{
    [Fact]
    public async Task The_fake_rows_keep_the_where_grammar_the_services_use()
    {
        var rows = new FakeRecordRows();
        rows.Add("m.x", 1, ("a", 1), ("b", null)); rows.Add("m.x", 2, ("a", 2), ("b", "t"));
        Assert.Equal(1, await rows.CountAsync("m.x", new JsonObject { ["a"] = 1 }));
        Assert.Equal(1, await rows.CountAsync("m.x", new JsonObject { ["b"] = new JsonObject { ["null"] = true } }));
        Assert.Equal(2, await rows.CountAsync("m.x", new JsonObject { ["$or"] = new JsonArray(new JsonObject { ["a"] = 1 }, new JsonObject { ["a"] = 2 }) }));
        Assert.Equal(new Dictionary<int, int> { [1] = 1, [3] = 0 }, await rows.CountByAsync("m.x", "a", [1, 3]));
    }

    [Theory]
    [InlineData("vdr")]
    [InlineData("core")]
    [InlineData("help")]
    public void A_module_that_holds_settings_names_them_in_its_origin_and_is_enabled(string key)
    {
        // the file loader sections a module by its "module" block: settings without enabled and the origin props are refused at start (found on a running main for vdr)
        var module = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", key + ".json")))!["payload"]!["module"]!;
        Assert.True(module["enabled"]?.GetValue<bool>());
        Assert.Contains("settings", module["origin"]!["props"]!.AsArray().Select(n => n!.GetValue<string>()));
    }
}
