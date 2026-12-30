using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Expressions;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1374: the barcode of a record: one active code per record, a code nobody can guess, a code that is disabled, revoked or replaced and never used again,
/// the right of each address, and the engine parts behind the pictures and labels.
/// </summary>
public sealed class BarcodeShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 30, 0);
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static Dictionary<string, object?> Stored(int id, string type, int target, string status = "Active", string symbology = "Code128") => ShippedRows.Row(("id", id), ("code", "PEMS-BR-" + id), ("symbology", symbology),
        ("targetType", type), ("targetId", target), ("status", status), ("createdDate", Now), ("printCount", 0), ("equipmentName", "P-101 - Pump"), ("materialItemName", "M-1 - Bolt"), ("warehouseName", null),
        ("storageLocationName", "A1 - Shelf"), ("productionBatchName", "B-7 - Released"));

    /// <summary>The stored barcodes, narrowed as the record source narrows them.</summary>
    private static ShippedRows Rows(params Dictionary<string, object?>[] rows) => new(Now, [])
    {
        Answers =
        {
            ["barcode-rows"] = asked => rows.Where(r => asked.All(a => a.Key == "ids" ? RecordWhereLists.Parts(a.Value).Contains(r["id"]!.ToString()!) : string.Equals(r[a.Key]?.ToString(), a.Value, StringComparison.OrdinalIgnoreCase))),
        },
    };

    [Theory]
    [InlineData("Equipment", "P-101 - Pump")]
    [InlineData("MaterialItem", "M-1 - Bolt")]
    [InlineData("StorageLocation", "A1 - Shelf")]
    [InlineData("ProductionBatch", "B-7 - Released")]
    [InlineData("Warehouse", "")]
    public void The_label_is_the_name_of_the_record_of_the_target_type(string type, string label)
        => Assert.Equal(label, Assert.Single(Rows(Stored(1, type, 5)).Read("barcode-active", ("targetType", type), ("targetId", "5")))["label"]);

    [Fact]
    public void Only_the_active_barcode_of_the_record_is_read()
    {
        var rows = Rows(Stored(1, "Equipment", 5, "Replaced"), Stored(2, "Equipment", 5), Stored(3, "MaterialItem", 5));
        var row = Assert.Single(rows.Read("barcode-active", ("targetType", "Equipment"), ("targetId", "5")));
        Assert.Equal(new[] { "barcodeIdentityId", "code", "symbology", "targetType", "targetId", "label", "status", "createdDate", "printCount" }, row.Keys);
        Assert.Equal(2, row["barcodeIdentityId"]);
        Assert.Empty(rows.Read("barcode-active", ("targetType", "Warehouse"), ("targetId", "5")));
    }

    [Theory]
    [InlineData(null, false, "BARCODE_INVALID", "")]
    [InlineData("NOPE", false, "BARCODE_NOT_FOUND", "")]
    [InlineData("PEMS-BR-1", true, "", "/p/equipment-passport?id=5")]
    [InlineData("PEMS-BR-2", false, "BARCODE_DISABLED", "")]
    [InlineData("PEMS-BR-3", false, "BARCODE_REVOKED", "")]
    [InlineData("PEMS-BR-4", false, "BARCODE_REVOKED", "")]
    [InlineData("PEMS-BR-5", true, "", "/p/material-item-details?id=9")]
    [InlineData("PEMS-BR-6", true, "", "/p/inventory-master-data")]
    public void A_scanned_code_always_gets_one_answer(string? code, bool success, string error, string url)
    {
        var rows = Rows(Stored(1, "Equipment", 5), Stored(2, "Equipment", 6, "Disabled"), Stored(3, "Equipment", 7, "Revoked"), Stored(4, "Equipment", 8, "Replaced"), Stored(5, "MaterialItem", 9), Stored(6, "Warehouse", 2));
        var row = Assert.Single(rows.Read("barcode-resolution", ("code", code)));
        Assert.Equal(success, row["success"]);
        Assert.Equal(error, row["errorCode"]);
        Assert.Equal(url, row["targetUrl"]);
        Assert.Equal(success, string.IsNullOrEmpty((string?)row["errorMessage"]));   // every refusal says why
        Assert.Equal(false, row["mismatch"]);
    }

    [Theory]
    [InlineData("Equipment", "P-101", false)]
    [InlineData("equipment", " p-101 ", false)]
    [InlineData(null, "P-101 - Pump", false)]
    [InlineData("Equipment", "P-10", true)]
    [InlineData("Equipment", "P-102", true)]
    [InlineData("MaterialItem", "P-101", true)]
    [InlineData("MaterialItem", null, true)]
    [InlineData("Equipment", null, false)]
    public void A_code_on_the_wrong_record_is_a_mismatch(string? type, string? tag, bool mismatch)
        => Assert.Equal(mismatch, Assert.Single(Rows(Stored(1, "Equipment", 5)).Read("barcode-resolution", ("code", "PEMS-BR-1"), ("expectedTargetType", type), ("expectedTarget", tag)))["mismatch"]);

    [Fact]
    public void Only_an_active_barcode_is_offered_for_print()
        => Assert.Equal("row.status == 'Active'", (string?)ShippedDefinitions.ContainerPayload("model", "barcode.identity")["list"]!["barcodes"]!["buttons"]!.AsArray().Single(b => (string?)b!["key"] == "print")!["showWhen"]);

    [Fact]
    public void A_label_carries_the_record_the_type_and_the_day_and_a_sheet_one_label_per_id()
    {
        var labels = Rows(Stored(1, "Equipment", 5, symbology: "QR"), Stored(2, "Warehouse", 7), Stored(3, "Equipment", 8)).Read("barcode-labels", ("ids", "1,2"));
        Assert.Equal(new object?[] { "P-101 - Pump", "Warehouse #7" }, labels.Select(l => l["titleLine"]));
        Assert.Equal(new object?[] { true, false }, labels.Select(l => l["isQr"]));
        Assert.Equal("Generated 2026-12-24", labels[0]["metaLine"]);
        foreach (var key in new[] { "barcode-label-pdf", "barcode-label-sheet" })
        {
            var parameters = (JsonObject)ShippedRows.Source(key)["parameters"]!;
            Assert.Empty(PdfLayoutRenderer.Validate((JsonObject)parameters["layout"]!, ["labels"]));
            Assert.Equal(2, parameters["layout"]!["body"]!.AsArray().Count(b => (string?)b!["type"] == "code"));
        }
    }

    [Fact]
    public void The_bulk_page_shows_nothing_without_a_filter_and_marks_the_equipment_that_has_a_barcode()
    {
        var rows = new ShippedRows(Now, new() { ["barcode-equipment-found"] = [ShippedRows.Row(("id", 1), ("tagNumber", "P-1"), ("name", "a"), ("equipmentType", "Pump"), ("marked", 1)), ShippedRows.Row(("id", 2), ("tagNumber", "P-2"), ("name", "b"), ("equipmentType", "Pump"), ("marked", null))] });
        Assert.Empty(rows.Read("barcode-candidates"));
        Assert.Equal(new object?[] { true, false }, rows.Read("barcode-candidates", ("tagSearch", "P")).Select(r => r["alreadyBarcoded"]));
    }

    [Fact]
    public void A_target_is_found_only_under_its_own_type()
    {
        var rows = new ShippedRows(Now, new()
        {
            ["barcode-target-equipment"] = [ShippedRows.Row(("id", 5))], ["barcode-target-material"] = [], ["barcode-target-warehouse"] = [ShippedRows.Row(("id", 5))], ["barcode-target-location"] = [], ["barcode-target-batch"] = [],
        });
        Assert.Single(rows.Read("barcode-target", ("targetType", "Equipment"), ("targetId", "5")));
        Assert.Single(rows.Read("barcode-target", ("targetType", "Warehouse"), ("targetId", "5")));
        Assert.Empty(rows.Read("barcode-target", ("targetType", "MaterialItem"), ("targetId", "5")));
        Assert.Empty(rows.Read("barcode-target", ("targetType", "Employee"), ("targetId", "5")));
    }

    private static PEMSDbContext Database(string status = "Active")
    {
        var db = new TestTables(new DbContextOptionsBuilder<PEMSDbContext>().UseInMemoryDatabase("barcodes-" + Guid.NewGuid().ToString("N")).Options);
        db.Set<BarcodeIdentity>().Add(new BarcodeIdentity { BarcodeIdentityId = 1, Code = "PEMS-BR-1", TargetType = "Equipment", TargetId = 5, Status = status });
        db.SaveChanges();
        return db;
    }

    private static Task<ActionOutcome> Run(PEMSDbContext db, string action, params (string Name, object? Value)[] values)
        => ShippedSteps.RunAsync(db, ShippedDefinitions.Payload("action", action), "tester", ["Tester"], values);

    [Theory]
    [InlineData("barcode-print", "Active", true)]
    [InlineData("barcode-print", "Disabled", false)]
    [InlineData("barcode-disable", "Active", true)]
    [InlineData("barcode-disable", "Disabled", false)]
    [InlineData("barcode-revoke", "Disabled", true)]
    [InlineData("barcode-revoke", "Revoked", false)]
    [InlineData("barcode-revoke", "Replaced", false)]
    [InlineData("barcode-replace", "Disabled", true)]
    [InlineData("barcode-replace", "Revoked", false)]
    public async Task A_command_runs_only_from_the_statuses_it_ran_from(string action, string status, bool allowed)
        => Assert.Equal(allowed, (await Run(Database(status), action, ("id", 1), ("reason", "worn"))).Ok);

    [Fact]
    public async Task Printing_counts_and_disabling_and_revoking_keep_the_row_with_its_reason()
    {
        using var db = Database();
        Assert.True((await Run(db, "barcode-print", ("id", 1))).Ok);
        var barcode = db.Set<BarcodeIdentity>().Single();
        Assert.Equal(1, barcode.PrintCount);
        Assert.NotNull(barcode.LastPrintedDate);
        Assert.True((await Run(db, "barcode-disable", ("id", 1), ("reason", "lost"))).Ok);
        Assert.Equal(("Disabled", "lost"), (barcode.Status, barcode.DisableReason));
        Assert.True((await Run(db, "barcode-revoke", ("id", 1), ("reason", "copied"))).Ok);
        Assert.Equal(("Revoked", "copied"), (db.Set<BarcodeIdentity>().Single().Status, barcode.RevokeReason));
        Assert.False((await Run(db, "barcode-print", ("id", 99))).Ok);
    }

    [Fact]
    public async Task Replacing_ends_the_old_code_and_gives_the_same_record_a_new_one()
    {
        using var db = Database();
        Assert.True((await Run(db, "barcode-replace", ("id", 1), ("symbology", "QR"))).Ok);
        var old = db.Set<BarcodeIdentity>().Single(b => b.BarcodeIdentityId == 1);
        var made = db.Set<BarcodeIdentity>().Single(b => b.BarcodeIdentityId != 1);
        Assert.Equal(("Replaced", made.BarcodeIdentityId), (old.Status, old.ReplacedByBarcodeIdentityId!.Value));
        Assert.Equal(("Active", "QR", "Equipment", 5, 1), (made.Status, made.Symbology, made.TargetType, made.TargetId, made.ReplacesBarcodeIdentityId!.Value));
        Assert.NotEqual(old.Code, made.Code);
    }

    [Theory]
    [InlineData("data-source", "barcode-recent", "Barcode.View")]
    [InlineData("data-source", "barcode-active", "Barcode.View")]
    [InlineData("data-source", "barcode-rows", "Barcode.View")]
    [InlineData("data-source", "barcode-resolution", "Barcode.View")]
    [InlineData("data-source", "barcode-svg", "Barcode.View")]
    [InlineData("data-source", "barcode-label-pdf", "Barcode.View")]
    [InlineData("data-source", "barcode-label-sheet", "Barcode.View")]
    [InlineData("data-source", "barcode-candidates", "Barcode.Approve")]
    [InlineData("data-source", "barcode-disciplines-filter", "Barcode.Approve")]
    [InlineData("data-source", "barcode-equipment-types-filter", "Barcode.Approve")]
    [InlineData("action", "barcode-generate", "Barcode.Create")]
    [InlineData("action", "barcode-print", "Barcode.Create")]
    [InlineData("action", "barcode-bulk-generate", "Barcode.Approve")]
    [InlineData("action", "barcode-disable", "Barcode.Delete")]
    [InlineData("action", "barcode-revoke", "Barcode.Delete")]
    [InlineData("action", "barcode-replace", "Barcode.Delete")]
    public void Every_address_asks_its_right(string kind, string key, string permission) => Assert.Equal(permission, (string?)ShippedDefinitions.Payload(kind, key)["permission"]);

    [Fact]
    public void The_model_opens_no_address_of_its_own_and_shows_rows_only_to_a_holder_of_a_barcode_right()
    {
        var access = ShippedDefinitions.ContainerPayload("model", "barcode.identity")["access"]!;
        Assert.Contains("read", ModelDerivedOff.Of(access.AsObject()));
        Assert.Equal("none", (string?)access["rowAccess"]!["default"]);
        Assert.All(access["rowAccess"]!["rules"]!.AsArray(), rule => Assert.StartsWith("Barcode.", (string?)rule!["permission"]));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void A_bulk_makes_codes_only_for_equipment_without_one(int? marked, bool made)
    {
        var make = ShippedDefinitions.Payload("action", "barcode-bulk-generate")["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["handler"] == "record.create-rows")!["parameters"]!;
        var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["marked"] = marked } }, Now);
        Assert.Equal(made, ExpressionCompiler.Compile((string)make["where"]!, ["row"]).EvaluateCondition(context));
    }

    // ---- the engine parts

    [Fact]
    public void A_random_part_of_a_number_is_a_text_of_its_length_nobody_can_guess()
    {
        var numbering = (string)ShippedDefinitions.ContainerPayload("model", "barcode.identity")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "code")!["numbering"]!;
        Assert.True(RecordNumbers.IsComposed(numbering));
        var part = NumberTokens.Parse(numbering, out _)!.Single(p => p.Kind == "random");
        Assert.Equal(16, part.Width);
        Assert.Equal("PEMS-BR-ABC", NumberTokens.Compose(NumberTokens.Parse(numbering, out _)!, Now, null, _ => null, p => p == part ? "ABC" : null));
        foreach (var wrong in new[] { "X-{random}", "X-{random:3}", "X-{random:33}", "X-{random:x}" }) Assert.NotNull(NumberTokens.Check(wrong));
        Assert.DoesNotContain(NumberTokens.RandomAlphabet, c => "0O1IL".Contains(c));
    }

    [Theory]
    [InlineData("""{ "id": { "in": "param:ids" } }""", "1, 2;2 3", """{"id":{"in":["1","2","3"]}}""")]
    [InlineData("""{ "id": { "in": "param:ids" } }""", " ,; ", null)]
    [InlineData("""{ "id": { "in": "param:ids" } }""", null, null)]
    [InlineData("""{ "id": { "in": "param:ids?" }, "state": "Open" }""", null, """{"state":"Open"}""")]
    [InlineData("""{ "$or": [ { "id": { "in": "param:ids" } }, { "state": "Open" } ] }""", "7", """{"$or":[{"id":{"in":["7"]}},{"state":"Open"}]}""")]
    public void A_list_of_the_request_stands_in_a_where_and_a_missing_one_keeps_no_row(string where, string? given, string? expected)
        => Assert.Equal(expected, RecordWhereLists.Resolve(Json(where), name => name == "ids" ? given : null)?.ToJsonString());

    [Fact]
    public void A_code_is_drawn_as_a_picture_and_the_definition_of_a_picture_is_checked()
    {
        var provider = new CodeImageProvider();
        Assert.Empty(provider.ValidateParameters((JsonObject)ShippedRows.Source("barcode-svg")["parameters"]!));
        Assert.Equal(new[] { "/code", "/source" }, provider.ValidateParameters([]).Select(e => e.Pointer).Order());
        Assert.NotEmpty(provider.ValidateParameters(Json("""{ "source": "a", "code": "b", "format": "gif" }""")));

        var row = ShippedRows.Row(("code", "PEMS-BR-TESTCODE1234"), ("kind", "QR"));
        var svg = CodeImageProvider.Picture(Json("""{ "code": "code", "symbology": "kind" }"""), row)!;
        Assert.Equal(("image/svg+xml", "PEMS-BR-TESTCODE1234.svg"), (svg.ContentType, svg.Name));
        Assert.Contains("<svg", System.Text.Encoding.UTF8.GetString(svg.Bytes));
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, CodeImageProvider.Picture(Json("""{ "code": "code", "format": "png" }"""), row)!.Bytes[..4]);
        Assert.Null(CodeImageProvider.Picture(Json("""{ "code": "nothing" }"""), row));
    }

    [Fact]
    public void A_code_block_of_a_layout_names_its_text_and_a_known_symbology()
    {
        static int Errors(string block) => PdfLayoutRenderer.Validate(Json($$"""{ "body": [ {{block}} ] }"""), []).Count;
        Assert.Equal(0, Errors("""{ "type": "code", "field": "code", "symbology": "QR" }"""));
        Assert.Equal(0, Errors("""{ "type": "code", "field": "code", "symbology": "{{kind}}" }"""));
        Assert.Equal(1, Errors("""{ "type": "code", "symbology": "QR" }"""));
        Assert.Equal(1, Errors("""{ "type": "code", "field": "code", "symbology": "Morse" }"""));
    }
}
