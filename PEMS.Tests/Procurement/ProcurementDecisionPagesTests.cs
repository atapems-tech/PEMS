using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-544, 546, 547 (Sprint 1 review bugs): every procurement decision has a page its role can open and act on.
/// - 544: Vendor details has the qualification form (Vendor Edit) and history, posting to the existing SetQualification action.
/// - 546: the PO page offers "Route again" for an invalid route; the authority page offers only roles with PurchaseOrder Approve.
/// - 547: the IRN QA buttons only for IRN Approve.
/// </summary>
public class ProcurementDecisionPagesTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { SupportedReleases.RepoRoot() }.Concat(parts).ToArray()));

    // ------------------------------------------------------------ SCRUM-544

    [Fact]
    public void SCRUM544_Vendor_details_posts_the_qualification_form_to_SetQualification_with_the_action_parameter_names()
    {
        // SCRUM-763: the vendor page is a definition; its qualification form carries the parameter names of the SetQualification operation
        var form = System.Text.Json.Nodes.JsonNode.Parse(PEMS.Tests.TestSupport.ShippedDefinitions.Text("form", "vendor-qualification"))!;
        var names = form["payload"]!["fields"]!.AsArray().Select(f => (string)f!["name"]!).ToList();
        foreach (var name in new[] { "newStatus", "category", "effectiveDate", "expiryDate", "evidenceReference", "reason" })
            Assert.Contains(name, names);
        var action = System.Text.Json.Nodes.JsonNode.Parse(PEMS.Tests.TestSupport.ShippedDefinitions.Text("action", "vendor-qualification"))!;
        Assert.Equal("SetQualification", (string)action["payload"]!["parameters"]!["action"]!);
        Assert.Contains("vendor-qualification-history", PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vendor-details"));   // history for every viewer
    }

    [Fact]
    public void SCRUM547_The_IRN_QA_decision_needs_IRN_Approve_as_an_operation_floor()
    {
        // SCRUM-1250 (ERP round 1): the QA decision and the disposition are steps of the flow warehouse.irn; the floor is the permission of their gates on the model
        var gates = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "warehouse.irn")["gates"]!;
        Assert.Equal("IRN.Approve", (string?)gates["approve"]!["permission"]);
        Assert.Equal("IRN.Edit", (string?)gates["disposition"]!["permission"]);
    }

    private static PEMSDbContext NewDb() => new(new DbContextOptionsBuilder<PEMSDbContext>()
        .UseInMemoryDatabase("vq_" + Guid.NewGuid().ToString("N")).Options);

    [Fact]
    public async Task SCRUM544_Qualifying_a_vendor_records_the_history_and_the_view_shows_it_newest_first()
    {
        await using var db = NewDb();
        var vendor = new Vendor { Name = "KMC", IsActive = true };
        db.Vendors.Add(vendor);
        await db.SaveChangesAsync();
        var service = new VendorQualification(db);

        Assert.True((await service.SetQualificationAsync(vendor.VendorId, "Pending", " Mechanical ", null, null, null, "documents received", null)).Success);
        Assert.True((await service.SetQualificationAsync(vendor.VendorId, "Qualified", "Mechanical", new DateTime(2026, 11, 1), new DateTime(2027, 10, 31), "QA-REP-17", "audit passed", null)).Success);

        var view = (await service.GetAsync(vendor.VendorId))!;
        Assert.Equal(("Qualified", "Mechanical", "QA-REP-17"), (view.Status, view.Category, view.EvidenceReference));
        Assert.Equal(new[] { "Qualified", "Pending" }, view.History.Select(h => h.NewStatus));
        Assert.Equal(new[] { "Pending", "NotQualified" }, view.History.Select(h => h.PreviousStatus));
        Assert.Equal("Mechanical", view.History.Last().Category);   // trimmed
        Assert.Null(await service.GetAsync(vendor.VendorId + 1));
    }

    [Fact]
    public async Task SCRUM544_Qualification_errors_are_resource_keys_and_change_nothing()
    {
        await using var db = NewDb();
        var vendor = new Vendor { Name = "KMC", IsActive = true };
        db.Vendors.Add(vendor);
        await db.SaveChangesAsync();
        var service = new VendorQualification(db);

        Assert.Equal("Vq_Err_Status", (await service.SetQualificationAsync(vendor.VendorId, "Gold", null, null, null, null, "x", null)).Error);
        Assert.Equal("Vq_Err_Dates", (await service.SetQualificationAsync(vendor.VendorId, "Qualified", null, new DateTime(2026, 11, 2), new DateTime(2026, 11, 1), null, "x", null)).Error);
        Assert.Equal("Vq_Err_NotFound", (await service.SetQualificationAsync(vendor.VendorId + 1, "Qualified", null, null, null, null, "x", null)).Error);

        Assert.Equal("NotQualified", (await service.GetAsync(vendor.VendorId))!.Status);
        Assert.Empty(db.VendorQualificationHistories);
        Assert.Equal(new[] { "NotQualified", "Pending", "Qualified", "Suspended", "Expired" }, VendorQualification.Statuses);
    }

    // ------------------------------------------------------------ SCRUM-546


    // ------------------------------------------------------------ SCRUM-547

}
