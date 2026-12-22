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
    public async Task The_totals_of_a_discipline_count_its_vendor_documents_by_id_or_by_the_raw_code_active_or_not()
    {
        using var db = PemsDbContextFactory.CreateInMemory(nameof(The_totals_of_a_discipline_count_its_vendor_documents_by_id_or_by_the_raw_code_active_or_not));
        db.Disciplines.AddRange(new Discipline { DisciplineId = 1, Code = "ME", Name = "Mechanical", IsActive = true }, new Discipline { DisciplineId = 2, Code = "EL", Name = "Electrical", IsActive = true });
        await db.SaveChangesAsync();
        var rows = new FakeRecordRows();
        rows.Add("vdr.item", 1, ("discipline", 1), ("is-active", true));
        rows.Add("vdr.item", 2, ("discipline-code", "ME"), ("is-active", true));
        rows.Add("vdr.item", 3, ("discipline", 1), ("is-active", false));   // inactive: the total always counted it
        rows.Add("vdr.item", 4, ("discipline", 2), ("is-active", true));

        var all = await DisciplineWorkspaceReads.WorkspacesAsync(db, rows);

        Assert.Equal(3, all.Single(d => d.Code == "ME").VDRItemsCount);
        Assert.Equal(1, all.Single(d => d.Code == "EL").VDRItemsCount);
    }

    [Fact]
    public async Task The_vendor_documents_of_a_discipline_are_the_active_ones_with_the_vendor_name_and_at_most_fifty()
    {
        using var db = PemsDbContextFactory.CreateInMemory(nameof(The_vendor_documents_of_a_discipline_are_the_active_ones_with_the_vendor_name_and_at_most_fifty));
        db.Disciplines.Add(new Discipline { DisciplineId = 1, Code = "ME", Name = "Mechanical", IsActive = true });
        db.Vendors.Add(new Vendor { VendorId = 7, Name = "Acme" });
        await db.SaveChangesAsync();
        var rows = new FakeRecordRows();
        for (var i = 1; i <= 60; i++) rows.Add("vdr.item", i, ("discipline", 1), ("is-active", true), ("document-number", "D-" + i), ("vendor", 7), ("workflow-status", "Planned"), ("project", 1));
        rows.Add("vdr.item", 99, ("discipline", 1), ("is-active", false), ("document-number", "OLD"), ("vendor", 7));

        var list = await DisciplineWorkspaceReads.VdrItemsAsync(db, rows, 1);

        Assert.Equal(50, list.Count);
        Assert.All(list, r => Assert.Equal("Acme", r.Vendor));
        Assert.DoesNotContain(list, r => r.DocumentNumber == "OLD");
        Assert.Empty(await DisciplineWorkspaceReads.VdrItemsAsync(db, rows, 1, projectId: 2));
        Assert.Empty(await DisciplineWorkspaceReads.VdrItemsAsync(db, rows, 404));   // no row for an unknown discipline
    }

    [Fact]
    public async Task A_purchase_order_counts_every_vendor_document_that_points_to_it()
    {
        using var db = PemsDbContextFactory.CreateInMemory(nameof(A_purchase_order_counts_every_vendor_document_that_points_to_it));
        db.Projects.Add(new Project { ProjectId = 1, ProjectCode = "P", ProjectName = "P" });
        db.Vendors.Add(new Vendor { VendorId = 1, Name = "V" });
        db.PurchaseOrders.AddRange(new PurchaseOrder { PoId = 1, PoNumber = "PO-1", ProjectId = 1, VendorId = 1 }, new PurchaseOrder { PoId = 2, PoNumber = "PO-2", ProjectId = 1, VendorId = 1 });
        await db.SaveChangesAsync();
        var rows = new FakeRecordRows();
        rows.Add("vdr.item", 1, ("po", 1)); rows.Add("vdr.item", 2, ("po", 1), ("is-active", false)); rows.Add("vdr.item", 3, ("po", 2));

        var orders = await new PurchaseOrderService(db, null, rows).GetAllAsync();

        Assert.Equal(2, orders.Single(o => o.PoId == 1).VDRItemsCount);   // the navigation counted every item, active or not
        Assert.Equal(1, orders.Single(o => o.PoId == 2).VDRItemsCount);
    }

    [Fact]
    public async Task A_comment_of_the_intelligence_service_is_a_row_of_the_comment_model_and_opens_the_stage_of_the_document()
    {
        using var db = PemsDbContextFactory.CreateInMemory(nameof(A_comment_of_the_intelligence_service_is_a_row_of_the_comment_model_and_opens_the_stage_of_the_document));
        var doc = new EngineeringDocument { DocumentNo = "D-1", Title = "T", DocumentType = "DS", ProjectId = 1, Status = "Draft", AIWorkflowStage = "Classified" };
        db.EngineeringDocuments.Add(doc);
        await db.SaveChangesAsync();
        var rows = new FakeRecordRows();
        var service = new EngineeringDocumentIntelligenceService(db, new VendorService(db), rows, rows);

        var id = await service.AddCommentAsync(doc.DocumentId, "check", "QA");
        await service.SetCommentActionStatusAsync(id, "Closed");

        var row = rows.Rows["vdr.comment"].Single();
        Assert.Equal(doc.DocumentId, row["vdr-item"]);
        Assert.Equal("Closed", row["action-status"]);
        Assert.Equal("CommentOpen", (await db.EngineeringDocuments.FindAsync(doc.DocumentId))!.AIWorkflowStage);
        Assert.Equal(1, (await service.GetDashboardAsync()).OpenComments + 1);   // the closed comment is not an open one
    }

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
