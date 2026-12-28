using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1374: what the AI read is reviewed by a person through definitions: the tables of the AI are the models ai.*, the review pages read them and the decisions are steps. The rules are those of the old
/// services: an approved tag reuses the tag of the equipment, a confirmed table row fills only what the instrument leaves empty, a row is confirmed once, a file outside the queue is not shown.
/// </summary>
public sealed class AiReviewShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 30, 0);

    private static PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("ai-review-" + Guid.NewGuid());

    private static Task<ActionOutcome> Run(PEMSDbContext db, string action, params (string Name, object? Value)[] values)
        => ShippedSteps.RunAsync(db, ShippedDefinitions.Payload("action", action), "tester", ["Tester"], values);

    private static async Task<PEMSDbContext> WithTagAsync()
    {
        var db = Db();
        db.Equipments.Add(new Equipment { EquipmentId = 7, TagNumber = "P-101", Name = "Pump", IsActive = true });
        db.AIExtractedTags.Add(new AIExtractedTag { ExtractedTagId = 3, AttachmentId = 1, TagNumber = "P-101A", TagType = null, Area = "A1", ReviewStatus = "Draft" });
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task An_approved_tag_makes_one_equipment_tag_and_reuses_the_active_one()
    {
        await using var db = await WithTagAsync();
        db.AIExtractedTags.Add(new AIExtractedTag { ExtractedTagId = 4, AttachmentId = 1, TagNumber = "P-101A", ReviewStatus = "Draft" });
        await db.SaveChangesAsync();

        foreach (var id in new[] { 3, 4 })
        {
            var outcome = await Run(db, "ai-tag-approve", ("extractedTagId", id), ("equipmentId", 7), ("attachmentId", 1));
            Assert.True(outcome.Ok, outcome.FormError?.ToString());
        }

        var made = Assert.Single(await db.Set<EquipmentTag>().AsNoTracking().ToListAsync());
        Assert.Equal(("P-101A", 7, "A1"), (made.TagNumber, made.EquipmentId, made.Area));
        Assert.All(await db.AIExtractedTags.AsNoTracking().ToListAsync(), t => Assert.Equal(("Approved", (int?)7, (int?)made.TagId), (t.ReviewStatus, t.LinkedEquipmentId, t.CreatedTagId)));
    }

    [Theory]
    [InlineData(9, 7)]
    [InlineData(3, 8)]
    public async Task A_missing_tag_or_equipment_is_refused_and_nothing_is_written(int tag, int equipment)
    {
        await using var db = await WithTagAsync();
        Assert.False((await Run(db, "ai-tag-approve", ("extractedTagId", tag), ("equipmentId", equipment), ("attachmentId", 1))).Ok);
        Assert.Empty(await db.Set<EquipmentTag>().AsNoTracking().ToListAsync());
        Assert.Equal("Draft", (await db.AIExtractedTags.AsNoTracking().SingleAsync()).ReviewStatus);
    }

    [Theory]
    [InlineData("ai-tag-reject", "AIExtraction.Create")]
    [InlineData("ai-spec-reject", "AIExtraction.Create")]
    [InlineData("ai-spec-approve", "AIExtraction.Approve")]
    [InlineData("ai-tag-approve", "AIExtraction.Approve")]
    [InlineData("table-extraction-confirm-row", "TableExtraction.Approve")]
    [InlineData("table-extraction-confirm-match", "TableExtraction.Approve")]
    [InlineData("table-extraction-confirm-row-manual", "TableExtraction.Approve")]
    [InlineData("table-extraction-bulk-confirm", "TableExtraction.Approve")]
    [InlineData("table-extraction-reject-row", "TableExtraction.Create")]
    public void Each_decision_keeps_its_right(string action, string permission) => Assert.Equal(permission, (string?)ShippedDefinitions.Payload("action", action)["permission"]);

    [Fact]
    public async Task A_confirmed_row_fills_only_the_empty_fields_of_the_instrument_and_is_confirmed_once()
    {
        await using var db = Db();
        db.Equipments.Add(new Equipment { EquipmentId = 7, TagNumber = "80-ZSX-1", Name = "Switch", IsActive = true });
        db.Set<Instrument>().Add(new Instrument { InstrumentId = 5, EquipmentId = 7, InstrumentType = "Switch", JunctionBox = "JB-OLD", IsActive = true });
        db.Set<TableExtractionRow>().Add(new TableExtractionRow { TableExtractionRowId = 2, TableExtractionBatchId = 1, TagNumber = "80_ZSX_1", JunctionBox = "JB-1", CableNo = "C-9", IoChannel = "3", SignalClass = null, MatchStatus = "MatchedHasInstrument", MatchedEquipmentId = 7 });
        await db.SaveChangesAsync();

        var outcome = await Run(db, "table-extraction-confirm-row", ("rowId", 2), ("equipmentId", 7), ("batchId", 1));
        Assert.True(outcome.Ok, outcome.FormError?.ToString());

        var instrument = await db.Set<Instrument>().AsNoTracking().SingleAsync();
        Assert.Equal(("JB-OLD", "C-9"), (instrument.JunctionBox, instrument.CableNumber));
        var point = await db.Set<IOPoint>().AsNoTracking().SingleAsync();
        Assert.Equal((5, "80_ZSX_1", "3"), (point.InstrumentId, point.TagNumber, point.Channel));
        var row = await db.Set<TableExtractionRow>().AsNoTracking().SingleAsync();
        Assert.Equal(("Confirmed", (int?)5), (row.MatchStatus, row.ResultInstrumentId));

        Assert.False((await Run(db, "table-extraction-confirm-row", ("rowId", 2), ("equipmentId", 7), ("batchId", 1))).Ok);
        Assert.Single(await db.Set<IOPoint>().AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task A_rejected_file_and_its_newest_open_classification_are_closed()
    {
        await using var db = Db();
        db.DocumentAttachments.AddRange(new DocumentAttachment { AttachmentId = 1, FileName = "a.pdf", IntakeStage = "PendingManualClassification" }, new DocumentAttachment { AttachmentId = 2, FileName = "letter.pdf" });
        db.Set<AIDocumentClassification>().AddRange(new AIDocumentClassification { AIDocumentClassificationId = 1, AttachmentId = 1 }, new AIDocumentClassification { AIDocumentClassificationId = 2, AttachmentId = 1 });
        await db.SaveChangesAsync();

        Assert.True((await Run(db, "intake-reject", ("attachmentId", 1))).Ok);
        Assert.Equal("Rejected", (await db.DocumentAttachments.AsNoTracking().SingleAsync(a => a.AttachmentId == 1)).IntakeStage);
        Assert.Equal(new[] { "Draft", "Rejected" }, await db.Set<AIDocumentClassification>().AsNoTracking().OrderBy(c => c.AIDocumentClassificationId).Select(c => c.ReviewStatus).ToArrayAsync());

        Assert.False((await Run(db, "intake-reject", ("attachmentId", 2))).Ok);   // a file that is not in the queue
    }

    [Fact]
    public void The_reviewer_sees_the_file_with_its_newest_classification_or_the_words_of_none()
    {
        Dictionary<string, object?> file = ShippedRows.Row(("id", 1), ("file-name", "a.pdf"), ("projectName", "P"), ("ai-status", "Completed"), ("ai-error", null), ("intake-stage", "Uploaded"), ("routed-module", null));
        var none = Assert.Single(new ShippedRows(Now, new() { ["intake-file"] = [file], ["intake-classification"] = [] }).Read("intake-detail", ("id", "1")));
        Assert.Equal(("0 %", "Low", "Draft"), (none["confidence"], none["confidenceLevel"], none["reviewStatus"]));

        var found = Assert.Single(new ShippedRows(Now, new()
        {
            ["intake-file"] = [file],
            ["intake-classification"] = [ShippedRows.Row(("id", 9), ("file", 1), ("category", "Contract"), ("confidence", 0.874), ("confidence-level", "High"), ("target-module", "Contract"), ("review-status", "Draft"))],
        }).Read("intake-detail", ("id", "1")));
        Assert.Equal(("a.pdf", "Contract", "87 %", "High"), (found["fileName"], found["category"], found["confidence"], found["confidenceLevel"]));
    }

    [Fact]
    public void Only_an_administrator_changes_the_routing_and_the_shipped_rules_are_added_to_an_empty_table_only()
    {
        foreach (var action in new[] { "routing-rules-edit", "routing-confidence-edit" })
        {
            var payload = ShippedDefinitions.Payload("action", action);
            Assert.Equal(new[] { "SystemAdmin" }, payload["roles"]!.AsArray().Select(r => (string?)r));
            Assert.Equal(false, (bool?)payload["parameters"]!["create"]);
        }
        var seed = (JsonObject)ShippedDefinitions.ContainerPayload("model", "ai.routing-rule")["seed"]!["ai-routing-rules"]!["payload"]!;
        var text = seed.ToJsonString();
        Assert.True(ReferenceDataKind.Options(text).OnlyEmpty);
        var rows = ReferenceDataKind.Rows(text);
        Assert.Equal(17, rows.Count);
        Assert.Equal(6, rows.Count(r => r.Values["auto-route"] == "true"));
        Assert.All(rows.Where(r => r.Values["auto-route"] == "true"), r => Assert.Contains(r.Values["target-module"], new[] { "MDR", "VDR" }));   // only a drawing register is filled without a person
    }

    [Fact]
    public void A_chat_message_is_read_and_cleared_by_its_own_user_only()
    {
        var model = ShippedDefinitions.ContainerPayload("model", "ai.chat-message");
        Assert.Equal("none", (string?)model["access"]!["rowAccess"]!["default"]);
        Assert.Equal("$userId", (string?)Assert.Single(model["access"]!["rowAccess"]!["rules"]!.AsArray())!["where"]!["owner"]);
        Assert.Equal("$userId", (string?)ShippedDefinitions.Payload("action", "chat-clear")["parameters"]!["where"]!["owner"]);
    }

    [Theory]
    [InlineData("Admin/RoutingRules")]
    [InlineData("Admin/RoutingRules/SetRule")]
    public void The_old_addresses_of_the_routing_rules_lead_to_the_page(string oldAddress) => Assert.Equal("/p/routing-rules", ShippedRouteTable.Resolve(oldAddress));
}
