using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1400: pages had lost the link to an action or a source in an earlier conversion, and nothing told so: the action still stood in the definitions, but no page led to it.
/// One test for each of them over the SHIPPED definitions, and one for each class of fault: a member nothing names, and an address nothing serves (beside the links DefinitionGuardTests checks). Pure: no database.
/// </summary>
public sealed class LostLinksShippedTests
{
    /// <summary>The sources and actions no definition names, each with its reason. A new line here needs one; a lost link is repaired, not listed.</summary>
    private static readonly Dictionary<string, string> Unnamed = new(StringComparer.Ordinal)
    {
        ["action organization-import-reject"] = "the engine gives every import its six actions; this import never had a rejection, only commit and discard",
        ["action grid-view-delete"] = "pems-grid.js deletes a saved view of any list with it",
        ["action grid-view-save"] = "pems-grid.js saves the view of any list with it",
        ["data-source grid-views"] = "pems-grid.js reads the saved views of any list from it",
        ["data-source notification-dropdown"] = "the bell in the top bar (NotificationList) reads it",
        ["data-source notification-unread-count"] = "notifications-hub.js reads the number on the bell from it",
        ["data-source store-requisition-awaiting-count"] = "the badge of a menu entry; the entry is a row of the database",
        ["data-source work-order-open-count"] = "the badge of a menu entry; the entry is a row of the database",
    };

    private static readonly Regex Address = new(@"(?:^|[^A-Za-z0-9_])/(f|d|a|x)/([A-Za-z0-9][A-Za-z0-9._-]*)", RegexOptions.Compiled);
    /// <summary>An address a page puts together from a parameter: <c>/a/{{params.import|url}}-row-include</c>.</summary>
    private static readonly Regex Built = new(@"/(f|d|a|x)/\{\{params\.(\w+)[^}]*\}\}([A-Za-z0-9._-]*)", RegexOptions.Compiled);
    /// <summary>A parameter an address hands over: <c>&amp;import=mrs-import</c>.</summary>
    private static readonly Regex Given = new(@"[?&](\w+)=([A-Za-z0-9][A-Za-z0-9._-]*)", RegexOptions.Compiled);
    /// <summary>Properties that never hold the key of a source or an action.</summary>
    private static readonly HashSet<string> NoKey = new(StringComparer.Ordinal) { "recordType", "model", "slug", "field", "name", "id", "key", "type", "kind", "value" };

    private static string KindOf(string prefix) => prefix switch { "f" => "form", "a" => "action", _ => "data-source" };

    private static IEnumerable<(string? Property, string Text)> Texts(JsonNode? node, string? property = null) => node switch
    {
        JsonObject o => o.SelectMany(p => Texts(p.Value, p.Key)),
        JsonArray a => a.SelectMany(v => Texts(v, property)),
        JsonValue v when v.TryGetValue<string>(out var text) => [(property, text)],
        _ => [],
    };

    /// <summary>Every text of the package with the definition it stands in: the pages, forms, sources, actions and screens (a model gives them too) by their keys, and the other sections of each container.</summary>
    private static List<(string Who, string? Property, string Text)> Package()
    {
        string[] members = ["page", "form", "data-source", "action"];
        var held = members.Select(DefinitionSections.MemberSection).ToHashSet(StringComparer.Ordinal);
        var texts = members.Append(DefinitionSections.Screen).SelectMany(kind => ShippedDefinitions.All(kind).SelectMany(d => Texts(d.Payload).Select(t => ($"{kind} {d.Key}", t.Property, t.Text)))).ToList();
        foreach (var kind in DefinitionSections.ContainerKinds)
            foreach (var file in Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, kind, "core"), "*.json"))
            {
                var key = Path.GetFileNameWithoutExtension(file);
                foreach (var (section, value) in ShippedDefinitions.ContainerPayload(kind, key))
                    if (!held.Contains(section) && !ModelSections.Is(kind, section)) texts.AddRange(Texts(value, section).Select(t => ($"{kind} {key}", t.Property, t.Text)));
            }
        return texts;
    }

    private static ILookup<string, string> Handed(IEnumerable<(string Who, string? Property, string Text)> texts)
        => texts.SelectMany(t => Given.Matches(t.Text)).ToLookup(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);

    private static JsonObject Part(string page, string region, string id)
        => ShippedDefinitions.Payload("page", page)["regions"]![region]!.AsArray().Select(p => p!.AsObject()).Single(p => (string?)p["id"] == id);

    [Fact]
    public void Every_source_and_action_is_named_by_another_definition_or_has_a_reason()
    {
        var texts = Package();
        var handed = Handed(texts);
        var users = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Named(string what, string who) { if (what != who) (users.TryGetValue(what, out var by) ? by : users[what] = new(StringComparer.Ordinal)).Add(who); }
        foreach (var (who, property, text) in texts)
        {
            foreach (Match m in Address.Matches(text)) Named($"{KindOf(m.Groups[1].Value)} {m.Groups[2].Value.TrimEnd('.')}", who);
            foreach (Match m in Built.Matches(text))
                foreach (var value in handed[m.Groups[2].Value]) Named($"{KindOf(m.Groups[1].Value)} {value}{m.Groups[3].Value}", who);
            if (property is not null && NoKey.Contains(property)) continue;
            Named("data-source " + text, who);
            Named("action " + text, who);
        }

        var held = DefinitionSections.ContainerKinds.SelectMany(kind => Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, kind, "core"), "*.json").Select(f => (Kind: kind, Key: Path.GetFileNameWithoutExtension(f)!)))
            .SelectMany(c => DefinitionSections.Expand(c.Kind, c.Key, ShippedDefinitions.ContainerPayload(c.Kind, c.Key)).Definitions)
            .Where(d => d.Kind is "data-source" or "action").Select(d => $"{d.Kind} {d.Key}").Distinct(StringComparer.Ordinal).ToList();
        Assert.True(held.Count > 2000, $"only {held.Count} sources and actions were read");   // the package is read, not an empty folder
        Assert.Equal(Unnamed.Keys.Order(StringComparer.Ordinal), held.Where(h => !users.ContainsKey(h)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_old_address_a_definition_sends_to_still_leads_to_a_page_and_every_file_address_has_its_source()
    {
        // the controllers that are still code: account, culture, files, home, theme
        var old = new Regex(@"(?:^|['""(=])/((?!(?:Account|Culture|Files|Home|Theme)\b)[A-Z][A-Za-z]+(?:/[A-Za-z0-9.]+|/\{\{?[^}]*\}?\})*(?:/(?='))?)");
        var texts = Package().Where(t => t.Property is not ("pattern" or "description" or "fa" or "en")).ToList();
        var lost = texts.SelectMany(t => old.Matches(t.Text).Select(m => (t.Who, Address: Regex.Replace(m.Groups[1].Value, @"\{\{?[^}]*\}?\}", "7"))))
            .Select(a => a.Address.EndsWith('/') ? (a.Who, Address: a.Address + "7") : a)   // '/Name/Details/' + id
            .Where(a => ShippedRouteTable.Resolve(a.Address) is null).Select(a => $"{a.Who}: /{a.Address}");
        var files = texts.SelectMany(t => Address.Matches(t.Text).Where(m => m.Groups[1].Value == "x" && !ShippedDefinitions.Exists("data-source", m.Groups[2].Value.TrimEnd('.'))).Select(m => $"{t.Who}: /x/{m.Groups[2].Value}"));
        Assert.Empty(lost.Concat(files).Distinct(StringComparer.Ordinal));
    }

    [Fact]
    public void The_author_of_a_draft_sees_the_notes_on_its_recipients_and_no_other_letter_gives_them()
    {
        var form = ShippedDefinitions.Payload("form", "letter-compose");
        var field = form["fields"]!.AsArray().Single(f => (string?)f!["name"] == "recipientNotes")!;
        Assert.True((bool)field["readOnly"]!);
        Assert.Equal("isEmpty(values.recipientNotes) == false", (string?)field["visible"]);
        Assert.Contains("\"letter-compose-notes\"", ShippedDefinitions.Payload("data-source", "letter-compose-form").ToJsonString());
        Assert.Empty(new RowsPipelineProvider(null!).ValidateParameters(ShippedDefinitions.Payload("data-source", "letter-compose-notes")["parameters"]!.AsObject()));
        Assert.Equal("$userId", (string?)ShippedDefinitions.Payload("data-source", "letter-compose-people")["parameters"]!["where"]!["letter.registered-by"]);
        foreach (var key in new[] { "letter-compose-overdue-referrals", "letter-compose-overdue-tasks" })   // counted over every row, as before, but only for the recipients of the letter
        {
            var source = ShippedDefinitions.Payload("data-source", key);
            Assert.Equal("Correspondence.Create", (string?)source["permission"]);
            Assert.Equal("param:id", (string?)source["parameters"]!["where"]!["exists"]!["where"]!["letter"]);
            var errors = new List<DefinitionFieldError>();
            RecordAccess.CheckAllRows(source["parameters"]!.AsObject(), errors);
            Assert.Empty(errors);
        }
    }

    [Fact]
    public void A_part_request_searches_the_existing_parts_and_its_author_removes_its_files_and_equipment()
    {
        var field = ShippedDefinitions.Payload("form", "pc-request-edit")["fields"]!.AsArray().Single(f => (string?)f!["name"] == "existingPartNumber")!;
        Assert.Equal("/d/pc-existing-parts?q={value}", (string?)field["check"]!["source"]);
        var page = ShippedDefinitions.Payload("page", "pc-request-details").ToJsonString();
        foreach (var (list, action) in new[] { ("pc-request-attachments", "pc-request-remove-attachment"), ("pc-request-equipment", "pc-request-remove-equipment") })
        {
            Assert.Contains($"\"/a/{action}\"", page);
            var gate = ShippedDefinitions.Payload("data-source", list)["parameters"]!["computed"]!.AsArray().Single(c => (string?)c!["name"] == "canRemove")!;
            Assert.Equal("edit", (string?)gate["gate"]);   // the button shows for the rows the action accepts
            var step = ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray().Single()!;
            Assert.Equal(("edit", "field:id"), ((string?)step["parameters"]!["gate"], (string?)step["values"]!["id"]));
        }
    }

    [Fact]
    public void A_returned_letter_is_edited_and_sent_again_by_its_author()
    {
        var button = ShippedDefinitions.ContainerPayload("model", "correspondence.letter")["list"]!["letter-head-actions"]!.ToJsonString(PEMS.UI.Abstractions.PemsJson.Options);
        Assert.Contains("/f/letter-resubmit/{id}", button);
        Assert.Contains("row.canResubmit == true", button);
        var computed = ShippedDefinitions.Payload("data-source", "letter-head-actions")["parameters"]!["computed"]!.AsArray();
        Assert.Equal("row.author and row.status == 'ReturnedForRevision'", (string?)computed.Single(c => (string?)c!["name"] == "canResubmit")!["expression"]);

        var form = ShippedDefinitions.Payload("form", "letter-resubmit");
        Assert.Equal("letter-resubmit", (string?)form["actionKey"]);
        Assert.Equal("letter-resubmit-form", (string?)form["load"]!["source"]);
        Assert.Superset(new HashSet<string?> { "letterId", "rowVersion", "subject", "body" }, form["fields"]!.AsArray().Select(f => (string?)f!["name"]).ToHashSet());

        var source = ShippedDefinitions.Payload("data-source", "letter-resubmit-form");
        Assert.Equal("Correspondence.View", (string?)source["permission"]);
        var where = source["parameters"]!["where"]!;
        Assert.Equal("$userId", (string?)where["registered-by"]);
        Assert.Equal("ReturnedForRevision", (string?)where["status"]);
        Assert.Contains("literal:resubmit", ShippedDefinitions.Payload("action", "letter-resubmit").ToJsonString());
        var step = ShippedDefinitions.ContainerPayload("flow", "correspondence.letter")["transitions"]!.AsArray().Single(t => (string?)t!["slug"] == "resubmit")!;
        Assert.Equal("returned", (string?)step["from"]!.AsArray().Single());
        Assert.Equal("pending-approval", (string?)step["to"]);
    }

    [Fact]
    public void The_trash_folder_has_its_empty_button_which_asks_first()
    {
        var part = Part("letters", "toolbar", "empty-trash");
        Assert.Equal("letter-empty-trash", (string?)part["inputs"]!["action"]);
        Assert.False(string.IsNullOrEmpty((string?)part["inputs"]!["confirm"]!["en"]));
        var shown = (string)part["bindings"]!["record"]!["showWhen"]!;
        Assert.Contains("params.folder == 'Trash'", shown);
        var steps = ShippedDefinitions.Payload("action", "letter-empty-trash")["parameters"]!["steps"]!.AsArray();
        var where = Assert.Single(steps)!["parameters"]!["where"]!;   // only the reader's own rows in the trash
        Assert.True(JsonNode.DeepEquals(where, JsonNode.Parse("""{ "user": "$userId", "trashed": true, "purged": false }""")));
    }

    [Fact]
    public void The_article_page_reads_its_article()
    {
        var part = Part("help-article-view", "content", "head");
        Assert.StartsWith("/d/help-article-row?", (string?)part["bindings"]!["record"]!["source"]);
        var fields = part["inputs"]!["fields"]!.AsArray().Select(f => (string?)f!["key"]).ToList();
        foreach (var field in new[] { "title", "content", "modified" }) Assert.Contains(field, fields);
    }

    [Fact]
    public void Every_readiness_figure_a_page_shows_is_given_by_its_source()
    {
        var parameters = ShippedDefinitions.Payload("data-source", "organization-readiness-rows")["parameters"]!;
        HashSet<string> Measures(string source) => ShippedDefinitions.Payload("data-source", source)["parameters"]!["measures"]!.AsArray().Select(m => (string)m!["name"]!).ToHashSet(StringComparer.Ordinal);
        var given = Measures((string)parameters["source"]!);
        var join = parameters["stages"]!.AsArray().Single()!["join"]!;
        var joined = join["columns"]!.AsObject();
        Assert.Subset(Measures((string)join["source"]!), joined.Select(c => (string)c.Value!).ToHashSet(StringComparer.Ordinal));
        given.UnionWith(joined.Select(c => c.Key));

        var tiles = ShippedDefinitions.Payload("page", "organization-issues")["regions"]!["content"]!.AsArray().Select(p => p!["bindings"]?["record"])
            .Where(r => (string?)r?["source"] == "/d/organization-readiness-rows").Select(r => (string)r!["map"]!["value"]!).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(9, tiles.Count);
        Assert.Subset(given, tiles);
        var list = ShippedDefinitions.Payload("page", "organization-readiness").ToJsonString();
        Assert.Contains("/d/organization-readiness-rows", list);
        Assert.All(given, figure => Assert.Contains($"\"{figure}\"", list));
    }

    [Fact]
    public void Every_import_the_review_page_opens_can_leave_a_row_out_and_take_it_back()
    {
        var imports = Package().Where(t => t.Text.Contains("/p/staged-import-review", StringComparison.Ordinal))
            .SelectMany(t => Given.Matches(t.Text)).Where(m => m.Groups[1].Value == "import").Select(m => m.Groups[2].Value).Distinct(StringComparer.Ordinal).ToList();
        Assert.Contains("mrs-import", imports);
        foreach (var import in imports)
            foreach (var (verb, decision) in new[] { ("include", "Include"), ("exclude", "Exclude") })
            {
                Assert.True(ShippedDefinitions.Exists("action", $"{import}-row-{verb}"), $"{import}-row-{verb} is missing");
                Assert.Equal(decision, (string?)ShippedDefinitions.Payload("action", $"{import}-row-{verb}")["parameters"]!["defaults"]!["decision"]);
            }
    }
}
