using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-34/38 (ADR-0017): the record-type kind (the sample of the harness), the SQL it produces, the value rules, and the parameter checks of the record providers and handlers.</summary>
public sealed class RecordTypeTests
{
    private const string Sample = """
        { "titleField": "toolName",
          "fields": [
            { "name": "code", "type": "text", "maxLength": 30, "required": true, "unique": true, "title": { "fa": "شماره", "en": "Number" } },
            { "name": "toolName", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "ابزار", "en": "Tool" } },
            { "name": "categoryId", "type": "lookup", "target": "tool-loans-tool-category", "title": { "fa": "گروه", "en": "Category" } },
            { "name": "borrower", "type": "user", "required": true, "default": "$user", "title": { "fa": "امانت‌گیرنده", "en": "Borrower" } },
            { "name": "dueDate", "type": "date", "title": { "fa": "سررسید", "en": "Due back" } },
            { "name": "quantity", "type": "number", "default": 1, "min": 1, "max": 99, "title": { "fa": "تعداد", "en": "Quantity" } },
            { "name": "cost", "type": "decimal", "precision": 12, "scale": 2, "title": { "fa": "هزینه", "en": "Cost" } },
            { "name": "returned", "type": "bool", "title": { "fa": "بازگشته", "en": "Returned" } },
            { "name": "receipt", "type": "file", "title": { "fa": "رسید", "en": "Receipt" } },
            { "name": "kind", "type": "choice", "list": "tool-loans-kind", "title": { "fa": "نوع", "en": "Kind" } },
            { "name": "status", "type": "status", "workflow": "tool-loans-loan-approval", "title": { "fa": "وضعیت", "en": "Status" } } ],
          "permissions": { "read": "ToolLoans.View", "create": "ToolLoans.Create", "edit": "ToolLoans.Create", "delete": "ToolLoans.Approve" },
          "roles": { "read": ["ToolLoans.StoreKeeper"], "write": ["ToolLoans.StoreKeeper"] } }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new RecordTypeKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void The_sample_is_valid_and_parses()
    {
        Assert.Empty(Check(Sample));
        var type = RecordTypeKind.Parse("tool-loans-loan", Sample);
        Assert.Equal("tool_loans_loan", type.Table);
        Assert.Equal(11, type.Fields.Count);
        Assert.Equal("toolName", type.TitleField);
        Assert.Equal("ToolLoans.Approve", type.DeletePermission);
        Assert.Contains("ToolLoans.StoreKeeper", type.WriteRoles!);
        Assert.True(type.Readable("isActive"));
        Assert.False(type.Readable("rowVersion"));
    }

    [Theory]
    [InlineData("""{ "fields": [] }""", "/fields", "required")]
    [InlineData("""{ "fields": [ { "name": "Code", "type": "text", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/name", "invalid-name")]
    [InlineData("""{ "fields": [ { "name": "isActive", "type": "bool", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/name", "reserved")]
    [InlineData("""{ "fields": [ { "name": "id", "type": "number", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/name", "reserved")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "text", "title": { "fa": "ا", "en": "A" } }, { "name": "A1", "type": "text", "title": { "fa": "ا", "en": "A" } }, { "name": "a", "type": "text", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/2/name", "duplicate")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "money", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/type", "unknown-type")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "text", "title": { "en": "A" } } ] }""", "/fields/0/title", "missing-translation")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "text", "maxLength": 5000, "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/maxLength", "range")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "number", "maxLength": 5, "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/maxLength", "range")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "decimal", "precision": 4, "scale": 6, "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/precision", "range")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "lookup", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/target", "required")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "choice", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/list", "required")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "number", "default": "many", "title": { "fa": "ا", "en": "A" } } ] }""", "/fields/0/default", "wrong-type")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "text", "title": { "fa": "ا", "en": "A" } } ], "titleField": "b" }""", "/titleField", "unknown-field")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "text", "title": { "fa": "ا", "en": "A" } } ], "permissions": { "read": "view" } }""", "/permissions/read", "wrong-permission")]
    [InlineData("""{ "fields": [ { "name": "a", "type": "text", "title": { "fa": "ا", "en": "A" } } ], "table": "dbo.Users" }""", "/table", "unknown-property")]
    public void A_wrong_record_type_is_refused_with_a_pointer(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void A_record_type_points_to_its_lookup_targets_lists_and_workflow()
    {
        var refs = new RecordTypeKind().References(Sample);
        Assert.Contains(refs, r => r.ToKind == "record-type" && r.ToKey == "tool-loans-tool-category");
        Assert.Contains(refs, r => r.ToKind == "reference-data" && r.ToKey == "tool-loans-kind");
        Assert.Contains(refs, r => r.ToKind == "workflow" && r.ToKey == "tool-loans-loan-approval");
    }

    [Fact]
    public void The_table_has_the_system_columns_and_one_nullable_column_per_field()
    {
        var type = RecordTypeKind.Parse("tool-loans-loan", Sample);
        var sql = RecordSql.CreateTable(type);
        Assert.StartsWith("CREATE TABLE [mod].[tool_loans_loan] (", sql);
        foreach (var system in new[] { "[Id] int IDENTITY(1,1)", "[RecordKey] nvarchar(100) NULL", "[IsActive] bit NOT NULL", "[CreatedAtUtc] datetime2 NOT NULL", "[CreatedBy]", "[UpdatedAtUtc]", "[UpdatedBy]", "[RowVersion] rowversion" })
            Assert.Contains(system, sql);
        Assert.Contains("[code] nvarchar(30) NULL", sql);
        Assert.Contains("[categoryId] int NULL", sql);
        Assert.Contains("[dueDate] date NULL", sql);
        Assert.Contains("[cost] decimal(12,2) NULL", sql);
        Assert.Contains("[returned] bit NULL", sql);
        Assert.Contains("[borrower] nvarchar(256) NULL", sql);
        Assert.Equal("ALTER TABLE [mod].[tool_loans_loan] ADD [kind] nvarchar(100) NULL;", RecordSql.AddColumn(type, type.Field("kind")!));
        Assert.Contains("WHERE [RecordKey] IS NOT NULL", RecordSql.CreateRecordKeyIndex(type));
    }

    [Fact]
    public void Identifiers_come_only_from_the_record_type()
    {
        var type = RecordTypeKind.Parse("tool-loans-loan", Sample);
        Assert.Equal("[code]", RecordSql.Column(type, "code"));
        Assert.Equal("[IsActive]", RecordSql.Column(type, "isActive"));
        Assert.Throws<ArgumentException>(() => RecordSql.Column(type, "code]; DROP TABLE x; --"));
        Assert.Throws<ArgumentException>(() => RecordSql.Column(type, "rowVersion"));
        Assert.Throws<ArgumentException>(() => RecordSql.TableName("Bad_Key"));
        Assert.Throws<ArgumentException>(() => RecordSql.TableName("a]--"));
    }

    [Theory]
    [InlineData("nvarchar", 60, 0, 0, "nvarchar(30)")]
    [InlineData("nvarchar", -1, 0, 0, "nvarchar(max)")]
    [InlineData("decimal", 9, 12, 2, "decimal(12,2)")]
    [InlineData("int", 4, 10, 0, "int")]
    public void An_existing_column_is_described_in_the_words_of_the_definition(string type, int max, int precision, int scale, string expected)
        => Assert.Equal(expected, RecordSql.Declared(type, max, precision, scale));

    [Fact]
    public void A_search_text_is_a_literal_never_a_wildcard()
        => Assert.Equal("%50\\% off\\_now\\[1]%", RecordSql.Like("50% off_now[1]", true, true));

    [Fact]
    public void Values_fit_the_type_size_and_range_of_their_field()
    {
        var type = RecordTypeKind.Parse("tool-loans-loan", Sample);
        object? Fit(string field, string? text, string? user = null) => RecordValues.TryConvert(type.Field(field)!, text, user, out var v) ? v : "NOT-FIT";
        Assert.Equal("ab", Fit("code", " ab "));
        Assert.Equal("NOT-FIT", Fit("code", new string('x', 31)));
        Assert.Equal(3, Fit("quantity", "3"));
        Assert.Equal("NOT-FIT", Fit("quantity", "0"));
        Assert.Equal("NOT-FIT", Fit("quantity", "100"));
        Assert.Equal("NOT-FIT", Fit("quantity", "many"));
        Assert.Equal("demo.user", Fit("borrower", "$user", "demo.user"));
        Assert.Equal("NOT-FIT", Fit("quantity", "$user", "demo.user"));
        Assert.Equal(DateTime.Today, Fit("dueDate", "$now"));
        Assert.Equal(true, Fit("returned", "true"));
        Assert.Null(Fit("cost", ""));
    }

    [Fact]
    public void The_record_providers_check_their_parameters()
    {
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "fields": ["code", "categoryId", "isActive"], "search": ["code"], "sort": ["-code"], "where": { "borrower": "$user" }, "lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ] }""")));
        Assert.Contains(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "ToolLoans", "fields": ["code"] }""")), e => e.Pointer == "/recordType");
        Assert.Contains(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "fields": ["code"], "search": ["toolName"] }""")), e => e.Pointer == "/search");
        Assert.Contains(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "fields": ["code; drop"] }""")), e => e.Pointer == "/fields");
        Assert.Empty(new RecordOptionsProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-tool-category", "label": "title" }""")));
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "groupBy": "status", "measures": [ { "name": "loans", "fn": "count" }, { "name": "items", "fn": "sum", "field": "quantity" } ] }""")));
        Assert.Contains(new RecordAggregateProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "groupBy": "status", "measures": [ { "name": "items", "fn": "sum" } ] }""")), e => e.Pointer == "/measures/0/field");
    }

    [Fact]
    public void The_record_handlers_check_their_parameters()
    {
        Assert.Empty(new RecordCreateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "map": { "code": "code", "toolName": "toolName" }, "defaults": { "borrower": "$user" }, "required": ["code"], "unique": [ { "fields": ["code"], "message": { "fa": "تکراری", "en": "Exists" } } ], "redirect": "/p/tool-loans-detail?id={id}" }""")));
        Assert.Contains(new RecordCreateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan" }""")), e => e.Pointer == "/map");
        Assert.Contains(new RecordCreateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "map": { "a": "a" }, "redirect": "https://elsewhere" }""")), e => e.Pointer == "/redirect");
        Assert.Contains(new RecordUpdateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "map": { "a": "a" }, "unique": [ { "fields": [] } ] }""")), e => e.Pointer == "/unique/0");
        Assert.Empty(new RecordDeleteAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "deactivate": true }""")));
        Assert.Empty(new RecordToggleAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "field": "returned" }""")));
        Assert.Contains(new RecordToggleAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans-loan", "field": "Returned!" }""")), e => e.Pointer == "/field");
    }

    [Fact]
    public void A_data_source_or_action_naming_a_missing_field_is_reported_at_start()
    {
        var types = new Dictionary<string, RecordType> { ["tool-loans-loan"] = RecordTypeKind.Parse("tool-loans-loan", Sample) };
        Assert.Empty(RecordSchemaApplier.Usage("data-source x", Obj("""{ "recordType": "tool-loans-loan", "fields": ["code", "isActive", "createdBy"], "where": { "borrower": "$user" } }"""), types));
        Assert.Contains(RecordSchemaApplier.Usage("action y", Obj("""{ "recordType": "tool-loans-loan", "map": { "name": "toolname" } }"""), types), p => p.Contains("'toolname'", StringComparison.Ordinal));
        Assert.Contains(RecordSchemaApplier.Usage("action z", Obj("""{ "recordType": "tool-loans-missing", "map": { "a": "a" } }"""), types), p => p.Contains("does not exist", StringComparison.Ordinal));
    }

    [Fact]
    public void The_record_type_kind_is_registered_and_known_to_the_module_guard()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddPemsDefinitionKinds();
        Assert.Contains(services, s => s.ImplementationType == typeof(RecordTypeKind));
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "tools", "module-guard", "kinds.txt"))) dir = dir.Parent;
        Assert.NotNull(dir);
        Assert.Contains("record-type", File.ReadAllLines(Path.Combine(dir!.FullName, "tools", "module-guard", "kinds.txt")));
    }

    [Fact]
    public void ListPage_grid_hints_unique_rules_and_defaults_are_read_and_checked()   // SCRUM-1233
    {
        var payload = Obj(Sample);
        payload["listPage"] = "/p/tool-loans";
        payload["unique"] = new JsonArray(Obj("""{ "fields": ["toolName", "dueDate"], "message": { "fa": "تکراری است.", "en": "Already there." }, "ignoreEmpty": true }"""));
        payload["defaults"] = Obj("""{ "returned": false }""");
        payload["fields"]![1]!["searchable"] = true;
        payload["fields"]![4]!["sortable"] = "desc";
        Assert.Empty(Check(payload.ToJsonString()));
        var type = RecordTypeKind.Parse("tool-loans-loan", payload.ToJsonString());
        Assert.Equal("/p/tool-loans", type.ListPage);
        Assert.Single(type.UniqueRules!);
        Assert.True(type.Defaults!.ContainsKey("returned"));
        Assert.True(type.Field("toolName")!.Searchable);
        Assert.Equal("desc", type.Field("dueDate")!.Sortable);
        Assert.Null(RecordTypeKind.Parse("x", Sample).ListPage);

        payload["listPage"] = "//elsewhere";
        payload["unique"] = new JsonArray(Obj("""{ "fields": ["nope"] }"""));
        payload["defaults"] = Obj("""{ "nope": 1 }""");
        payload["fields"]![0]!["sortable"] = "up";
        var errors = Check(payload.ToJsonString());
        Assert.Contains(errors, e => e.Pointer == "/listPage");
        Assert.Contains(errors, e => e.Pointer == "/unique/0/fields");
        Assert.Contains(errors, e => e.Pointer == "/defaults");
        Assert.Contains(errors, e => e.Pointer == "/fields/0/sortable");
        Assert.Contains(errors, e => e.Pointer == "/fields" && e.Code == "duplicate");
    }

    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;
}
