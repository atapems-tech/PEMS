using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1257 (W2-A of SCRUM-1250): the shipped pages, actions and data sources of the change sets name each other, their handlers and their permissions, in fa and en.</summary>
public sealed class ChangeSetPagesTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Shipped() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "PEMS.Persistence", "Definitions", "System"));
    // SCRUM-1313: by kind and key, its own file or its container
    private static JsonObject Load(string kind, string key) => PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key, Shipped());
    private static IEnumerable<string> Files(string kind) => PEMS.Tests.TestSupport.ShippedDefinitions.All(kind, Shipped()).Select(d => d.Key).Where(k => k.StartsWith("change-set", StringComparison.Ordinal));

    [Theory]
    [InlineData("change-set-ready", ChangeSetAction.Ready, "Definitions.Edit")]
    [InlineData("change-set-send-back", ChangeSetAction.SendBack, "Definitions.Edit")]
    [InlineData("change-set-rename", ChangeSetAction.Rename, "Definitions.Edit")]
    [InlineData("change-set-publish", ChangeSetAction.Publish, "Definitions.Approve")]
    [InlineData("change-set-undo", ChangeSetAction.Undo, "Definitions.Approve")]
    [InlineData("change-set-export", ChangeSetExportAction.HandlerKey, "Definitions.Approve")]
    public void Publish_undo_and_export_need_Approve_the_rest_Edit(string key, string handler, string permission)
    {
        var payload = Load("action", key)["payload"]!;
        Assert.Equal(handler, (string?)payload["handler"]);
        Assert.Equal(permission, (string?)payload["permission"]);
    }

    [Fact]
    public void Every_address_of_the_pages_is_a_shipped_action_data_source_page_or_form()
    {
        foreach (var page in Files("page"))
        {
            var text = Load("page", page).ToJsonString();
            foreach (Match m in Regex.Matches(text, @"/(a|d|p|f)/([a-z0-9-]+)"))
            {
                var kind = m.Groups[1].Value switch { "a" => "action", "d" => "data-source", "p" => "page", _ => "form" };
                Assert.True(PEMS.Tests.TestSupport.ShippedDefinitions.Exists(kind, m.Groups[2].Value, Shipped()), $"{page}: {m.Value} is not shipped.");
            }
            foreach (Match m in Regex.Matches(text, "\"action\":\"([a-z0-9-]+)\""))
                Assert.True(PEMS.Tests.TestSupport.ShippedDefinitions.Exists("action", m.Groups[1].Value, Shipped()), $"{page}: action {m.Groups[1].Value} is not shipped.");
        }
    }

    [Fact]
    public void Every_text_of_the_change_set_definitions_is_in_fa_and_en()
    {
        foreach (var kind in new[] { "page", "action", "data-source", "form" })
            foreach (var key in Files(kind))
                foreach (var node in Walk(Load(kind, key)).OfType<JsonObject>().Where(o => o.ContainsKey("en") || o.ContainsKey("fa")))
                {
                    Assert.False(string.IsNullOrWhiteSpace((string?)node["en"]), $"{kind} {key}: {node.ToJsonString()}");
                    Assert.False(string.IsNullOrWhiteSpace((string?)node["fa"]), $"{kind} {key}: {node.ToJsonString()}");
                }
    }

    [Fact]
    public void The_publish_queue_is_for_those_who_may_publish()
        => Assert.Equal("Definitions.Approve", (string?)Load("page", "change-set-queue")["payload"]!["permission"]);

    [Theory]
    [InlineData("ready", "canReady")]
    [InlineData("publish", "canPublish")]
    [InlineData("send-back", "canSendBack")]
    [InlineData("undo", "canUndo")]
    [InlineData("export", "canExport")]
    public void SCRUM_1261_a_button_of_the_set_page_shows_only_when_its_row_says_the_user_may(string button, string flag)
    {
        var instance = Walk(Load("page", "change-set")).OfType<JsonObject>().Single(o => (string?)o["component"] == "action-button" && (string?)o["id"] == button);
        var record = instance["bindings"]!["record"]!;
        Assert.Equal("/d/change-sets-grid", (string?)record["source"]);
        Assert.Null(record["id"]);   // without it: the id of the page
        Assert.Equal($"record.{flag} == true", (string?)record["showWhen"]);
    }

    [Theory]
    [InlineData("open", "ann", "ann", false, "canReady")]
    [InlineData("open", "ann", "bob", true, "canReady,canPublish")]
    [InlineData("open", "ann", "bob", false, "")]
    [InlineData("ready", "ann", "ann", false, "canSendBack")]
    [InlineData("ready", "ann", "bob", true, "canPublish,canSendBack")]
    [InlineData("published", "ann", "ann", false, "")]
    [InlineData("published", "ann", "bob", true, "canUndo,canExport")]
    [InlineData("undone", "ann", "bob", true, "canExport")]
    public void SCRUM_1261_publish_undo_and_export_need_Approve_and_send_needs_the_own_set_or_Approve(string status, string owner, string user, bool approve, string allowed)
    {
        var may = ChangeSetsGridProvider.May(status, owner, user, approve);
        Assert.Equal(allowed.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), may.Where(m => m.Value).Select(m => m.Key).Order());
    }

    private static IEnumerable<JsonNode> Walk(JsonNode? node)
    {
        if (node is null) yield break;
        yield return node;
        IEnumerable<JsonNode?> children = node switch { JsonObject o => o.Select(p => p.Value), JsonArray a => a.AsEnumerable(), _ => [] };
        foreach (var child in children) foreach (var x in Walk(child)) yield return x;
    }
}
