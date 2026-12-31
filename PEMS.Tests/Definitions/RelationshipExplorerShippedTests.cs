using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1349: the shipped sources of the relationship explorer, run over given rows: the start point (a record by kind and id, or a text) and what it is linked to, a kind at a time.
/// </summary>
public sealed class RelationshipExplorerShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0);

    private static Func<IReadOnlyDictionary<string, string?>, IEnumerable<Dictionary<string, object?>>> By(params Dictionary<string, object?>[] rows)
        => asked => rows.Where(r => asked.All(a => string.Equals(Convert.ToString(r.GetValueOrDefault(a.Key)), a.Value, StringComparison.OrdinalIgnoreCase)));

    private static readonly Dictionary<string, object?>[] Vendors =
    [
        Row(("id", 50), ("name", "Acme Pumps"), ("risk-level", "Low"), ("statusText", "Low"), ("vdr.item.equipment", 1), ("vdr.item.is-active", true)),
        Row(("id", 51), ("name", "Beta"), ("risk-level", "High"), ("statusText", "High")), Row(("id", 52), ("name", "Gamma"), ("risk-level", null), ("statusText", null)),
    ];

    // the rows of a model carry what an exists condition finds as model.field beside their own columns, so By answers as the where of the read would
    private static ShippedRows World() => new(Now, new(StringComparer.Ordinal))
    {
        Answers = new(StringComparer.Ordinal)
        {
            ["assets.equipment"] = By(
                Row(("id", 1), ("tag-number", "P-101"), ("name", "Pump"), ("area", "U1"), ("project", 9), ("related-mr", 70), ("is-active", false), ("vdr.item.vendor", 50), ("vdr.item.is-active", true),
                    ("ownDocument", null), ("projectDocument", 12), ("documentCount", 3)),
                Row(("id", 2), ("tag-number", "P-102"), ("name", "Spare"), ("area", "U2"), ("project", 9), ("related-mr", null), ("is-active", true), ("ownDocument", null), ("projectDocument", 12), ("documentCount", 0)),
                Row(("id", 3), ("tag-number", "V-3"), ("name", "Vessel"), ("area", null), ("project", 8), ("related-mr", null), ("is-active", true))),
            ["assets.equipment-tag"] = By(Row(("id", 5), ("equipment", 3), ("documents.tag-link.document", 10), ("documents.tag-link.review-status", "Approved")),
                Row(("id", 6), ("equipment", 2), ("documents.tag-link.document", 10), ("documents.tag-link.review-status", "Rejected"))),
            ["documents.item"] = By(
                Row(("id", 10), ("document-no", "D-10"), ("title", "Data sheet"), ("status", "IFA"), ("statusText", "IFA"), ("vendor", 51), ("contract", 61), ("related-mr", 71), ("equipment", 1), ("is-active", true),
                    ("planned-date", new DateTime(2026, 12, 20)), ("actual-date", null)),
                Row(("id", 11), ("document-no", "D-11"), ("title", "Old"), ("status", "IFC"), ("statusText", "IFC"), ("equipment", 1), ("is-active", true), ("planned-date", new DateTime(2026, 12, 20)), ("actual-date", new DateTime(2026, 12, 18, 12, 0, 0))),
                Row(("id", 13), ("document-no", "D-13"), ("title", "Later"), ("status", "IFC"), ("statusText", "IFC"), ("equipment", 1), ("is-active", true), ("planned-date", new DateTime(2027, 1, 20)), ("actual-date", null)),
                Row(("id", 12), ("document-no", "D-2"), ("title", "Free"), ("status", "IFR"), ("statusText", "IFR"), ("vendor", 52), ("contract", null), ("related-mr", null), ("equipment", null), ("is-active", true))),
            ["vdr.item"] = By(
                Row(("id", 20), ("document-number", "VD-1"), ("document-description", "GA"), ("workflow-status", "Submitted"), ("statusText", "Submitted"), ("vendor", 50), ("equipment", 1), ("po", 30), ("is-active", true), ("planned-date", new DateTime(2026, 11, 1))),
                Row(("id", 22), ("document-number", "VD-3"), ("document-description", null), ("workflow-status", "Closed"), ("statusText", "Closed"), ("vendor", 51), ("equipment", null), ("po", 30), ("is-active", false))),
            ["supply.vendor"] = asked => asked.ContainsKey("word") ? Vendors.Where(v => ((string)v["name"]!).Contains(asked["word"]!, StringComparison.OrdinalIgnoreCase)) : By(Vendors)(asked),
            ["supply.contract"] = By(Row(("id", 60), ("vendor", 50), ("contract-no", "C-60"), ("statusText", "Signed")), Row(("id", 61), ("vendor", 51), ("contract-no", "C-61"), ("statusText", "Active"))),
            ["supply.purchase-order"] = By(Row(("id", 30), ("vendor-id", 50), ("contract-id", 60), ("po-number", "PO-30"), ("statusText", "Issued"), ("vdr.item.equipment", 1), ("vdr.item.is-active", true)),
                Row(("id", 31), ("vendor-id", 51), ("contract-id", 61), ("po-number", "PO-31"), ("statusText", "Draft"))),
            ["supply.material-requisition"] = By(
                Row(("id", 70), ("equipment-tag", "P-101"), ("project-id", 9), ("package", null), ("mr-number", "MR-70"), ("statusText", "Approved"), ("required-date", new DateTime(2027, 1, 1))),
                Row(("id", 71), ("equipment-tag", "P-101"), ("project-id", 9), ("package", 80), ("mr-number", "MR-71"), ("statusText", "Draft"), ("required-date", null))),
            ["supply.mr-quotation"] = By(Row(("id", 90), ("requisition", 70), ("package", null), ("vendor-name", "Acme Pumps"), ("mrq-number", "Q-90"), ("quotation-status", "Received"), ("statusText", "Received")),
                Row(("id", 91), ("requisition", 71), ("package", 80), ("vendor-name", "Zed"), ("mrq-number", "Q-91"), ("quotation-status", "Open"), ("statusText", "Open"))),
            ["work.work-order"] = By(Row(("id", 100), ("equipment", 1), ("work-order-number", null), ("status", "Open"), ("statusText", "Open"), ("start-date", new DateTime(2026, 12, 1)), ("due-date", null), ("planned-finish", new DateTime(2026, 12, 20)), ("priority", "High"))),
            ["supply.procurement-package"] = By(Row(("id", 80), ("package-number", "PK-80"), ("title", "Pumps"), ("is-active", false))),
            ["supply.tender"] = By(Row(("id", 110), ("package", 80), ("contract", 61), ("tender-number", "T-110"), ("tender-status", "Awarded"), ("statusText", "Awarded")),
                Row(("id", 111), ("package", 80), ("contract", null), ("tender-number", "T-111"), ("tender-status", "Open"), ("statusText", "Open"), ("supply.tender-invited-vendor.vendor", 50))),
            ["supply.bid"] = By(Row(("id", 120), ("tender", 110), ("tender.package", 80), ("vendor", 51), ("bid-number", "B-120"), ("bid-status", "Won"), ("statusText", "Won")),
                Row(("id", 121), ("tender", 110), ("tender.package", 80), ("vendor", 52), ("bid-number", "B-121"), ("bid-status", "Lost"), ("statusText", "Lost"))),
            ["supply.contract-ntp"] = By(Row(("id", 130), ("contract", 61), ("contract.vendor", 51), ("ntp-number", "N-130"), ("status", "Issued"), ("statusText", "Issued"))),
            ["tasks.meeting"] = By(Row(("id", 140), ("meeting-type", "KickOff"), ("contract", 61), ("supply.contract.vendor", 51), ("title", "Kick-off"), ("status", "Held"), ("statusText", "Held")),
                Row(("id", 141), ("meeting-type", "Weekly"), ("contract", 61), ("supply.contract.vendor", 51), ("title", "Week 1"), ("status", "Held"), ("statusText", "Held"))),
            ["quality.itp"] = By(Row(("id", 150), ("package", 80), ("contract", null), ("itp-number", "I-150"), ("statusText", "Active")), Row(("id", 151), ("package", null), ("contract", 61), ("itp-number", "I-151"), ("statusText", "Draft"))),
            ["relationship-ai-links"] = By(Row(("id", 1), ("sourceType", "Equipment"), ("source", 1), ("target-type", "Document"), ("target-id", 12)), Row(("id", 2), ("sourceType", "Document"), ("source", 10), ("target-type", "Document"), ("target-id", 22)),
                Row(("id", 3), ("sourceType", "Document"), ("source", 10), ("target-type", "Equipment"), ("target-id", 2)), Row(("id", 4), ("sourceType", "Equipment"), ("source", 1), ("target-type", "Document"), ("target-id", 999)),
                Row(("id", 5), ("sourceType", "Equipment"), ("source", 1), ("target-type", "Document"), ("target-id", 10))),
            ["equipment-ncrs"] = By(Row(("id", 1), ("nodeId", 200), ("nodeType", "NCR"), ("label", "NCR-1"), ("subLabel", "Major — Open"), ("priority", "High"), ("plannedOrDueDate", null))),
            ["equipment-mocs"] = By(), ["equipment-tqs"] = By(),
        }
    };

    private static List<Dictionary<string, object?>> Linked(string list, params (string Name, string? Value)[] start) => World().Read("relationship-linked", [("list", list), .. start]);

    private static string Nodes(string list, params (string Name, string? Value)[] start)
        => string.Join(" | ", Linked(list, start).Select(n => $"{n["nodeType"]}#{n["nodeId"]} {n["label"]} [{n["subLabel"]}]"));

    private static Dictionary<string, object?>? Head(params (string Name, string? Value)[] start) => World().Read("relationship-head", start).SingleOrDefault();

    [Theory]
    [InlineData("equipment", "1", null, "Equipment", 1, "P-101 - Pump", "U1", false)]
    [InlineData("document", "10", null, "Document", 10, "D-10 - Data sheet", "U1", false)]
    [InlineData("document", "22", null, "Document", 22, "VD-3 - ", null, true)]
    [InlineData("vendor", "50", null, "Vendor", 50, "Acme Pumps", null, true)]
    [InlineData("package", "80", null, "ProcurementPackage", 80, "PK-80 - Pumps", null, false)]
    [InlineData("contract", "61", null, "Contract", 61, "C-61", null, true)]
    [InlineData(null, null, "where is p-102?", "Equipment", 2, "P-102 - Spare", "U2", true)]
    [InlineData(null, null, "papers of D-2", "Document", 12, "D-2 - Free", null, true)]
    [InlineData("vendor", "x", "what does Acme send", "Vendor", 50, "Acme Pumps", null, true)]
    public void The_start_point_is_the_record_asked_for_or_the_first_one_a_text_names(string? kind, string? id, string? q, string type, int root, string label, string? area, bool active)
    {
        var head = Head(("kind", kind), ("id", id), ("q", q))!;
        Assert.Equal((type, root, label, area, active), ((string)head["rootType"]!, Convert.ToInt32(head["rootId"]), (string)head["rootLabel"]!, head["rootArea"] as string, (bool)head["rootIsActive"]!));
    }

    [Theory]
    [InlineData("equipment", "1", "Equipment")]
    [InlineData("document", "10", "Document")]
    [InlineData("vendor", "50", "Vendor")]
    [InlineData("package", "80", "ProcurementPackage")]
    [InlineData("contract", "61", "Contract")]
    public void A_record_chosen_in_the_filter_is_the_start_point_before_a_text(string filter, string id, string type)
        => Assert.Equal((type, int.Parse(id)), ((string)Head((filter, id), ("q", "what does Beta send"))!["rootType"]!, Convert.ToInt32(Head((filter, id))!["rootId"])));

    [Theory]
    [InlineData("package", "999", null)]
    [InlineData("contract", "999", null)]
    [InlineData("vendor", "999", "Acme")]
    [InlineData(null, null, "nothing known")]
    [InlineData("search", null, " ")]
    [InlineData(null, null, null)]
    public void Without_a_known_start_point_every_list_is_empty(string? kind, string? id, string? q)
    {
        Assert.Null(Head(("kind", kind), ("id", id), ("q", q)));
        Assert.Equal("", Nodes("documents", ("kind", kind), ("id", id), ("q", q)) + Nodes("purchase-orders", ("kind", kind), ("id", id), ("q", q)));
    }

    [Fact]
    public void An_equipment_shows_what_its_documents_orders_and_requisitions_lead_to()
    {
        (string, string?)[] start = [("kind", "equipment"), ("id", "1")];
        Assert.Equal("Document#10 D-10 - Data sheet [IFA] | Document#11 D-11 - Old [IFC] | Document#13 D-13 - Later [IFC] | Document#12 D-2 - Free [AI-detected reference]", Nodes("documents", start));
        Assert.Equal("VDR#20 VD-1 [Submitted]", Nodes("vendor-documents", start));
        Assert.Equal("Vendor#50 Acme Pumps [Low]", Nodes("vendors", start));
        Assert.Equal("PurchaseOrder#30 PO-30 [Issued]", Nodes("purchase-orders", start));
        Assert.Equal("Contract#60 C-60 [Signed]", Nodes("contracts", start));
        Assert.Equal("MR#70 MR-70 [Approved] | MR#71 MR-71 [Draft (probable - only by the match of the tag number)]", Nodes("mrs", start));
        Assert.Equal("MRQ#90 Q-90 [Received] | MRQ#91 Q-91 [Open]", Nodes("quotations", start));
        Assert.Equal("WorkOrder#100 WO-100 [Open]", Nodes("work-orders", start));

        var documents = Linked("documents", start);
        Assert.Equal([4, -1, null, null], documents.Select(d => d["delayDays"] is { } days ? Convert.ToInt32(days) : (int?)null));   // late until now, a day early, not due yet, no date
        Assert.Equal([false, false, false, true], documents.Select(d => (bool)d["isAIProposed"]!));
        Assert.Equal([true, false], Linked("mrs", start).Select(d => (bool)d["isConfirmed"]!));   // only the tag number agrees: not confirmed
        Assert.Equal("High", Assert.Single(Linked("work-orders", start))["priority"]);
        Assert.Equal("2026-12-20", $"{Assert.Single(Linked("work-orders", start))["plannedOrDueDate"]:yyyy-MM-dd}");   // what is due is the planned end, not the day it began
        Assert.Null(Assert.Single(Linked("ncrs", start))["priority"]);   // only a critical one is urgent here
        Assert.All(documents, d => Assert.Equal("RelatesTo", d["relationshipType"]));
    }

    [Fact]
    public void A_document_adds_its_own_links_to_the_ones_of_its_equipment()
    {
        (string, string?)[] start = [("kind", "document"), ("id", "10")];
        Assert.Equal("Equipment#1 P-101 [Pump] | Equipment#3 V-3 [Vessel] | Equipment#2 P-102 [AI-detected reference]", Nodes("equipment", start));
        Assert.Equal("VDR#20 VD-1 [Submitted] | Document#22 VD-3 [AI-detected reference]", Nodes("vendor-documents", start));
        Assert.Equal("Vendor#50 Acme Pumps [Low] | Vendor#51 Beta [High]", Nodes("vendors", start));
        Assert.Equal(["C-60", "C-61"], Linked("contracts", start).Select(c => (string)c["label"]!).Order());

        (string, string?)[] vendorDocument = [("kind", "document"), ("id", "22")];
        Assert.Equal("PurchaseOrder#30 PO-30 [Issued]", Nodes("purchase-orders", vendorDocument));
        Assert.Equal("Contract#60 C-60 [Signed]", Nodes("contracts", vendorDocument));
        Assert.Equal("Vendor#51 Beta [High]", Nodes("vendors", vendorDocument));
    }

    [Fact]
    public void A_vendor_shows_its_documents_contracts_tenders_and_quotations()
    {
        Assert.Equal("Equipment#1 P-101 [Pump]", Nodes("equipment", ("kind", "vendor"), ("id", "50")));
        Assert.Equal("Tender#111 T-111 [Open]", Nodes("tenders", ("kind", "vendor"), ("id", "50")));
        Assert.Equal("MRQ#90 Q-90 [Received]", Nodes("quotations", ("kind", "vendor"), ("id", "50")));
        Assert.Equal("Bid#120 B-120 [Won]", Nodes("bids", ("kind", "vendor"), ("id", "51")));
        Assert.Equal("ContractNTP#130 N-130 [Issued]", Nodes("ntps", ("kind", "vendor"), ("id", "51")));
        Assert.Equal("Meeting#140 Kick-off [Held]", Nodes("kickoffs", ("kind", "vendor"), ("id", "51")));
    }

    [Fact]
    public void A_procurement_package_shows_the_whole_chain_to_the_contract_its_notice_kick_off_and_order()
    {
        (string, string?)[] start = [("kind", "package"), ("id", "80")];
        Assert.Equal("MR#71 MR-71 [Draft]", Nodes("mrs", start));
        Assert.Equal("MRQ#91 Q-91 [Open]", Nodes("quotations", start));
        Assert.Equal("Tender#110 T-110 [Awarded] | Tender#111 T-111 [Open]", Nodes("tenders", start));
        Assert.Equal("Bid#120 B-120 [Won] | Bid#121 B-121 [Lost]", Nodes("bids", start));
        Assert.Equal("Vendor#51 Beta [High] | Vendor#52 Gamma []", Nodes("vendors", start));
        Assert.Equal("Contract#61 C-61 [Active]", Nodes("contracts", start));
        Assert.Equal("ContractNTP#130 N-130 [Issued]", Nodes("ntps", start));
        Assert.Equal("Meeting#140 Kick-off [Held]", Nodes("kickoffs", start));
        Assert.Equal("PurchaseOrder#31 PO-31 [Draft]", Nodes("purchase-orders", start));
        Assert.Equal("InspectionTestPlan#150 I-150 [Active] | InspectionTestPlan#151 I-151 [Draft]", Nodes("itps", start));   // its own and the one of the contract
    }

    [Fact]
    public void A_contract_leads_back_to_its_tender_and_package()
    {
        (string, string?)[] start = [("kind", "contract"), ("id", "61")];
        Assert.Equal("Tender#110 T-110 [Awarded]", Nodes("tenders", start));
        Assert.Equal("ProcurementPackage#80 PK-80 [Pumps]", Nodes("packages", start));
        Assert.Equal("Bid#120 B-120 [Won] | Bid#121 B-121 [Lost]", Nodes("bids", start));
        Assert.Equal("Vendor#51 Beta [High]", Nodes("vendors", start));   // its vendor, not every bidder
        Assert.Equal("InspectionTestPlan#151 I-151 [Draft]", Nodes("itps", start));
        Assert.Equal("", Nodes("contracts", start));

        (string, string?)[] direct = [("kind", "contract"), ("id", "60")];   // no tender led to it
        Assert.Equal("C-60", Head(direct)!["rootLabel"]);
        Assert.Equal("", Nodes("tenders", direct) + Nodes("packages", direct) + Nodes("bids", direct));
    }

    [Fact]
    public void Only_the_models_of_the_kind_asked_for_are_read()
    {
        string[] Read(string? list) => RowsPipelineProvider.Sources(((JsonObject)Source("relationship-linked")["parameters"]!).ToDictionary(p => p.Key, p => p.Value is JsonValue v ? v.ToString() : p.Value?.ToJsonString()),
            new Dictionary<string, string?> { ["list"] = list }).Select(s => s.Name).Distinct().ToArray();
        Assert.Equal(["relationship-start"], Read(null));
        Assert.Equal(["relationship-start", "supply.bid"], Read("bids"));
        Assert.Equal(["relationship-start", "supply.bid", "supply.vendor"], Read("vendors"));
        Assert.Equal(["relationship-start", "equipment-ncrs"], Read("ncrs"));
    }

    [Theory]
    [InlineData("1", null)]   // it has documents of its own and none is near: the project's are not asked
    [InlineData("2", "D-2")]
    public void The_drawing_of_an_equipment_is_looked_for_in_its_own_documents_first(string equipment, string? drawing)
        => Assert.Equal(drawing, World().Read("relationship-pid", ("kind", "equipment"), ("id", equipment)).SingleOrDefault()?["label"]);

    [Fact]
    public async Task The_assistant_is_told_the_start_point_a_question_names_and_its_lists()
    {
        var steps = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", "chat-ask")["parameters"]!["steps"]!.AsArray();
        JsonObject Step(string name) => (JsonObject)steps.Single(s => (string?)s!["as"] == name)!["parameters"]!;

        var found = RowsReadStep.Returned(Step("foc"), World().Read("relationship-context", ("q", "status of P-101")));
        var told = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(found, "en", [], "tester", Step("focused")), CancellationToken.None);
        // SCRUM-1384: the lists go to the wording as they are, not through an expression that cuts them
        var text = AiTextStep.Prompt((string)Step("ai")["prompt"]!, found.Concat(told.Returned!).ToDictionary(v => v.Key, v => v.Value)).Split("DATA:\n")[1].Split("\n\nQUESTION:")[0];
        Assert.StartsWith("Focused on: Equipment \"P-101 - Pump\" (id 1)\nEngineering Documents: D-10 - Data sheet [IFA] | ", text);
        Assert.Contains("\nRelated Equipment: P-101 (Pump)\nVendors: Acme Pumps (risk: Low)\n", text);
        Assert.EndsWith("Maintenance / Work Orders: WO-100 [Open]", text);
        Assert.All((JsonObject)Step("foc")["texts"]!, t => Assert.Equal(" | and {more} more", (string?)t.Value!["more"]));   // above 200 records of a kind the assistant is told how many are left out
        Assert.Empty(World().Read("relationship-context", ("q", "good morning")));
    }
}
