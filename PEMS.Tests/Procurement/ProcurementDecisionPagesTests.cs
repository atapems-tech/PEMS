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
/// - 544: Vendor details has the qualification form (Vendor Edit) and history, posting to the record steps of the model core.vendor (SCRUM-1250).
/// - 546: the PO page offers "Route again" for an invalid route; the authority page offers only roles with PurchaseOrder Approve.
/// - 547: the IRN QA buttons only for IRN Approve.
/// </summary>
public class ProcurementDecisionPagesTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { SupportedReleases.RepoRoot() }.Concat(parts).ToArray()));

    // ------------------------------------------------------------ SCRUM-544

    [Fact]
    public void SCRUM544_Vendor_details_posts_the_qualification_form_to_the_steps_of_the_vendor_model()
    {
        // SCRUM-1250 (ERP round 1): the qualification is three record steps of the model core.vendor (the vendor is read, one history row is added, the vendor keeps the latest values)
        var form = PEMS.Tests.TestSupport.ShippedDefinitions.Load("form", "vendor-qualification");
        var names = form["payload"]!["fields"]!.AsArray().Select(f => (string)f!["name"]!).ToList();
        foreach (var name in new[] { "newStatus", "category", "effectiveDate", "expiryDate", "evidenceReference", "reason" })
            Assert.Contains(name, names);
        var action = PEMS.Tests.TestSupport.ShippedDefinitions.Load("action", "vendor-qualification")["payload"]!;
        Assert.Equal("action.steps", (string)action["handler"]!);
        Assert.Equal("Vendors.Edit", (string)action["permission"]!);
        var steps = action["parameters"]!["steps"]!.AsArray();
        Assert.Equal(new[] { "record.read", "record.create", "record.update" }, steps.Select(s => (string)s!["handler"]!).ToArray());
        Assert.Equal(new[] { "core.vendor", "core.vendor-qualification", "core.vendor" }, steps.Select(s => (string)s!["parameters"]!["recordType"]!).ToArray());
        Assert.Equal("step:vendor.qualification-status", (string)steps[1]!["values"]!["previousStatus"]!);   // the history row keeps the status the vendor had
        Assert.Equal("context:employeeId", (string)steps[1]!["values"]!["changedBy"]!);
        Assert.Equal("qualification-notes", (string)steps[2]!["parameters"]!["map"]!["reason"]!);
        Assert.Contains("vendor-qualification-history", PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vendor-details"));   // history for every viewer
    }

    [Fact]
    public void SCRUM544_The_qualification_refuses_an_unknown_status_and_dates_out_of_order_before_anything_is_written()
    {
        var create = PEMS.Tests.TestSupport.ShippedDefinitions.Load("action", "vendor-qualification")["payload"]!["parameters"]!["steps"]![1]!["parameters"]!;
        var deny = create["deny"]!.AsArray();
        Assert.Equal(2, deny.Count);
        foreach (var status in new[] { "NotQualified", "Pending", "Qualified", "Suspended", "Expired" })
            Assert.Contains("'" + status + "'", (string)deny[0]!["when"]!);
        Assert.Equal("The qualification status is not valid.", (string)deny[0]!["message"]!["en"]!);
        Assert.Equal("The expiry date is before the effective date.", (string)deny[1]!["message"]!["en"]!);
        Assert.Equal("Vendor not found.", (string)PEMS.Tests.TestSupport.ShippedDefinitions.Load("action", "vendor-qualification")["payload"]!["parameters"]!["steps"]![0]!["parameters"]!["missing"]!["en"]!);
    }

    [Theory]
    [InlineData("vendor", "Vendors")]
    [InlineData("vendor-qualification", "VendorQualificationHistories")]
    public void SCRUM1250_The_vendor_models_parse_on_their_tables(string slug, string table)
    {
        var payload = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "core." + slug);
        Assert.NotEmpty(PEMS.Web.Definitions.ModelRecords.Parse("core", slug, payload.ToJsonString()).Fields);
        Assert.Equal(table, (string)payload["adopt"]!["table"]!["name"]!);
    }

    [Fact]
    public void SCRUM1250_The_qualification_history_is_read_from_the_model_newest_first_and_the_service_is_gone()
    {
        var source = PEMS.Tests.TestSupport.ShippedDefinitions.Load("data-source", "vendor-qualification-history")["payload"]!;
        Assert.Equal("record", (string)source["provider"]!);
        Assert.Equal("Vendors.View", (string)source["permission"]!);
        Assert.Equal("core.vendor-qualification", (string)source["parameters"]!["recordType"]!);
        Assert.Equal("param:id", (string)source["parameters"]!["where"]!["vendor"]!);
        Assert.Equal(new[] { "-change-date", "-id" }, source["parameters"]!["sort"]!.AsArray().Select(x => (string)x!).ToArray());
        foreach (var column in new[] { "index", "date", "from", "to", "effective", "expiry", "evidence" })   // the names the page binds
            Assert.NotNull(source["parameters"]!["as"]![column]);

        var web = typeof(PEMS.Web.Definitions.EngineRegistrations).Assembly;
        foreach (var gone in new[] { "VendorQualification", "VendorReads", "VendorService" })   // SCRUM-1350: the find-or-create by name is the engine's (IRecordCreator.FindOrCreateByTitleAsync)
            Assert.Null(web.GetType("PEMS.Web.Functions.Supply." + gone));
        Assert.Null(typeof(PEMS.Application.Interfaces.IRecordCreator).Assembly.GetType("PEMS.Application.Interfaces.IVendorService"));
    }

    [Fact]
    public void SCRUM547_The_IRN_QA_decision_needs_IRN_Approve_as_an_operation_floor()
    {
        // SCRUM-1250 (ERP round 1): the QA decision and the disposition are steps of the flow warehouse.irn; the floor is the permission of their gates on the model
        var gates = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "warehouse.irn")["gates"]!;
        Assert.Equal("IRN.Approve", (string?)gates["approve"]!["permission"]);
        Assert.Equal("IRN.Edit", (string?)gates["disposition"]!["permission"]);
    }

    // ------------------------------------------------------------ SCRUM-546


    // ------------------------------------------------------------ SCRUM-547

}
