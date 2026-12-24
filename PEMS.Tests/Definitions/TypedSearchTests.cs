using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1087: a search with a type of its own (<see cref="RecordSearchTyped"/>): its check, its parts, and the searches the shipped models declare, whose rights and row scope the search providers in C# held before.</summary>
public sealed class TypedSearchTests
{
    private static IReadOnlyList<string> Errors(string search) => new RecordTypeKind().Validate($$"""
        { "titleField": "title",
          "fields": [
            { "name": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
            { "name": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "name": "link", "type": "text", "maxLength": 200, "title": { "fa": "نشانی", "en": "Link" } },
            { "name": "rank", "type": "number", "title": { "fa": "رتبه", "en": "Rank" } } ],
          "search": {{search}} }
        """, new DefinitionLimits()).Select(e => e.Pointer).ToList();

    [Theory]
    [InlineData("""{ "type": "Order", "fields": ["code", "title"], "label": "{code} {title}", "subLabel": ["title"], "url": ["/p/a?id={id}", "/p/b"], "codes": ["code"], "order": ["-rank"], "pick": true, "near": true, "meaning": "Order" }""")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "palette": false }""")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "{link}" }""")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "where": { "$or": [ { "rank": { "in": [1, 2] } }, { "rank": null } ] } }""")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "subLabel": ["title"], "texts": { "title": { "A": { "fa": "الف", "en": "A" } } } }""")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "mark": { "when": "row.rank <= 3", "text": { "fa": "بالا", "en": "Top" } } }""")]
    public void A_typed_search_passes_the_check(string search) => Assert.Empty(Errors(search));

    [Theory]
    [InlineData("""{ "fields": ["code"], "url": "/p/a?id={id}", "pick": true }""", "/search/pick")]   // only with a type
    [InlineData("""{ "type": "an order", "fields": ["code"], "url": "/p/a?id={id}" }""", "/search/type")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "near": "yes" }""", "/search/near")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "codes": ["title"] }""", "/search/codes")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "order": ["nope"] }""", "/search/order")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": ["https://example.org/{id}"] }""", "/search/url")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": ["/{link}"] }""", "/search/url")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "{rank}" }""", "/search/url")]
    [InlineData("""{ "type": "Order", "fields": ["code"] }""", "/search/url")]   // the palette needs a page
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "label": "{nope}" }""", "/search/label")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "where": { "rank": "param:rank" } }""", "/search/where")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "where": { "nope": 1 } }""", "/search/where/nope")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "texts": { "title": { "A": { "fa": "الف", "en": "A" } } } }""", "/search/texts/title")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "mark": { "when": "row.nope <= 3", "text": { "fa": "بالا", "en": "Top" } } }""", "/search/mark/when")]
    [InlineData("""{ "type": "Order", "fields": ["code"], "url": "/p/a?id={id}", "mark": { "when": "row.rank <= 3" } }""", "/search/mark/text")]
    public void A_wrong_input_is_refused_at_its_pointer(string search, string pointer) => Assert.Contains(pointer, Errors(search));

    [Fact]
    public void A_label_template_is_one_sql_text_and_its_own_quotes_are_escaped()
    {
        Assert.Equal("CONCAT([no], N' Rev''s ', [rev])", RecordSearchTyped.LabelSql("{document.no} Rev's {rev}", f => f == "rev" ? "[rev]" : "[no]"));
        Assert.Equal("[no]", RecordSearchTyped.LabelSql("{no}", _ => "[no]"));
        Assert.Equal(["document.no", "rev"], RecordSearchTyped.LabelTemplate("{document.no} Rev's {rev}"));
        Assert.Null(RecordSearchTyped.LabelTemplate("title"));
    }

    [Fact]
    public void The_address_is_the_first_one_whose_fields_have_a_value()
    {
        string[] urls = ["/EngineeringDocuments/Details/{document}", "/Letter/Details/{letter}"];

        Assert.Equal("/EngineeringDocuments/Details/7", RecordSearchTyped.AddressOf(urls, 1, new Dictionary<string, string> { ["document"] = "7", ["letter"] = "9" }));
        Assert.Equal("/Letter/Details/9", RecordSearchTyped.AddressOf(urls, 1, new Dictionary<string, string> { ["document"] = "", ["letter"] = "9" }));
        Assert.Null(RecordSearchTyped.AddressOf(urls, 1, new Dictionary<string, string>()));
        Assert.Equal("/p/x?id=1", RecordSearchTyped.AddressOf(["/p/x?id={id}"], 1, new Dictionary<string, string>()));
    }

    // ------------------------------------------------------------------ the shipped searches

    private static JsonObject Model(string key) => ShippedDefinitions.ContainerPayload("model", key);

    /// <summary>The searched models with their type, and the permission without which none of their rows is found (null: every signed-in user, within the row scope).</summary>
    public static readonly TheoryData<string, string, string?> Searched = new()
    {
        { "core.vendor", "Vendor", "Vendors.View" }, { "core.project", "Project", null }, { "supply.contract", "Contract", "Contracts.View" }, { "warehouse.spare-part", "SparePart", null },
        { "documents.technical-query", "TechnicalQuery", null }, { "work.work-order", "WorkOrder", "WorkOrder.View" }, { "supply.material-requisition", "MaterialRequisition", "MaterialRequisition.View" },
        { "organization.discipline", "Discipline", "DisciplineWorkspace.View" }, { "documents.item", "EngineeringDocument", "EngineeringDocuments.View" }, { "documents.revision", "DocumentRevision", "EngineeringDocuments.View" },
        { "documents.attachment", "Attachment", null }, { "assets.equipment", "Equipment", null }, { "assets.equipment-tag", "EquipmentTag", null }, { "correspondence.letter", "Letter", null }, { "workspace.notification", "Notification", null },
    };

    [Theory]
    [MemberData(nameof(Searched))]
    public void Every_searched_model_passes_the_check_and_only_the_holder_of_its_permission_finds_all_rows(string key, string type, string? permission)
    {
        var payload = Model(key);
        var flat = ShippedDefinitions.Payload("model", key).ToJsonString();   // the check and the engine read the document without its sections
        Assert.Empty(new ModelDefinitionKind().Validate(flat, new DefinitionLimits()));
        var spec = ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], flat).Search!;
        Assert.Equal(type, spec.Typed!.Type);
        Assert.True(spec.Typed.Palette);
        Assert.NotNull(spec.Title);
        Assert.NotNull(spec.Icon);

        if (permission is null) return;
        var rules = payload["access"]!["rowAccess"]!["rules"]!.AsArray();
        Assert.Equal("none", payload["access"]!["rowAccess"]!["default"]!.GetValue<string>());
        Assert.Contains(rules, r => (string?)r!["permission"] == permission && r["where"] is null);
        Assert.DoesNotContain(rules, r => r!["everyone"] is not null && r["where"] is null);
    }

    [Fact]
    public void A_person_is_found_by_pickers_only()
    {
        var typed = ModelRecords.Parse("organization", "employee", Model("organization.employee").ToJsonString()).Search!.Typed!;

        Assert.Equal((false, true), (typed.Palette, typed.Pick));
    }

    [Theory]
    [InlineData("documents.item", "discipline")]
    [InlineData("documents.revision", "document.discipline")]
    [InlineData("documents.attachment", "document.discipline")]
    public void Documents_of_another_discipline_are_found_only_with_the_right_to_view_all(string key, string field)
    {
        var where = Model(key)["search"]!["where"]!.AsObject();

        Assert.Equal([$$"""{"{{field}}":"$userDisciplines"}""", $$"""{"{{field}}":null}"""], RecordWhereWhen.Apply(where, null)!["$or"]!.AsArray().Select(b => b!.ToJsonString()));
        Assert.Empty(RecordWhereWhen.Apply(where, null, new HashSet<string> { "EngineeringDocuments.ViewAllDisciplines" })!);
    }

    [Fact]
    public void A_file_of_a_confidential_letter_is_found_by_who_registered_it_got_it_referred_or_approves_letters()
    {
        var rules = Model("documents.attachment")["access"]!["rowAccess"]!["rules"]!.AsArray().Select(r => r!.ToJsonString()).ToList();

        Assert.Equal(5, rules.Count);
        Assert.Contains("""{"permission":"Correspondence.Approve"}""", rules);
        Assert.Contains("""{"everyone":true,"where":{"letter":null}}""", rules);
        Assert.Contains("""{"everyone":true,"where":{"letter.confidentiality":{"in":["Public","Internal"]}}}""", rules);
        Assert.Contains("""{"everyone":true,"where":{"letter.registered-by":"$userId"}}""", rules);
        Assert.Contains("""{"everyone":true,"where":{"exists":{"entity":"LetterReferral","match":{"LetterId":"letter"},"employee":"ReferredToEmployeeId"}}}""", rules);
    }

    [Fact]
    public void A_notification_is_found_by_its_own_user_only()
        => Assert.Equal("""[{"everyone":true,"where":{"user":"$userId"}}]""", Model("workspace.notification")["access"]!["rowAccess"]!["rules"]!.ToJsonString());

    [Theory]
    [InlineData("FT 6001")]
    [InlineData("ft6001")]
    [InlineData("80.FT.6001")]
    public void A_tag_is_a_code_so_its_separators_do_not_count(string text)
    {
        Assert.Contains("tag-number", ModelRecords.Parse("assets", "equipment", Model("assets.equipment").ToJsonString()).Search!.Typed!.Codes);
        Assert.Contains(string.Concat(RecordSearchWords.Split(text)), string.Concat(RecordSearchWords.Split("80-FT-6001")), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_picker_type_a_field_names_is_declared_by_a_model()
    {
        var declared = ShippedModels().Select(p => EntityJson.Str(p["search"]?["type"])).OfType<string>().ToHashSet();
        var asked = Directory.EnumerateFiles(ShippedDefinitions.Folder, "*.json", SearchOption.AllDirectories)
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\"searchSource\": \"([A-Za-z]+)\"").Select(m => m.Groups[1].Value)).Distinct().ToList();

        Assert.NotEmpty(asked);
        Assert.All(asked, type => Assert.Contains(type, declared));
    }

    [Fact]
    public void A_search_type_is_declared_once()
        => Assert.All(ShippedModels().Select(p => EntityJson.Str(p["search"]?["type"])).OfType<string>().GroupBy(t => t), g => Assert.Single(g));

    private static IEnumerable<JsonNode> ShippedModels()
        => Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, "model"), "*.json", SearchOption.AllDirectories).Select(f => JsonNode.Parse(File.ReadAllText(f))!["payload"]!);

    [Fact]
    public void The_search_page_reads_the_engine_source()
    {
        var source = ShippedDefinitions.Payload("data-source", "global-search-grid");

        Assert.Equal("global-search", source["provider"]!.GetValue<string>());
        Assert.Empty(new GlobalSearchRowsProvider(null!).ValidateParameters(source["parameters"] as JsonObject));
        Assert.Contains(new GlobalSearchRowsProvider(null!).ValidateParameters(new JsonObject { ["perType"] = 50 }), e => e.Pointer == "/perType");
    }
}
