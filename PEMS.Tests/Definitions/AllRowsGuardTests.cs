using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1417: a source that reads past the row access of its model (<c>allRows</c>) asks a permission, or is bound to a value the request must give or to the signed-in user. Before, an optional parameter was enough, and leaving it out read the whole model.</summary>
public sealed class AllRowsGuardTests
{
    private static List<DefinitionFieldError> Checked(string where, string? permission = null)
    {
        var parameters = new JsonObject { ["allRows"] = true, ["where"] = JsonNode.Parse(where) };
        if (permission is not null) parameters["permission"] = permission;
        var errors = new List<DefinitionFieldError>();
        RecordAccess.CheckAllRows(parameters, errors);
        return errors;
    }

    [Theory]
    [InlineData("""{ "project": "param:projectId?" }""")]
    [InlineData("""{ "project": { "eq": "param:projectId?" }, "is-active": true }""")]
    [InlineData("""{ "date": { "gte": "param:from" } }""")]                                            // a request may ask from the first day
    [InlineData("""{ "id": { "ne": "param:id" } }""")]
    [InlineData("""{ "$or": [ { "project": "param:projectId" }, { "is-active": true } ] }""")]
    [InlineData("""{ "notExists": { "model": "x.y", "match": { "a": "id" }, "where": { "b": "param:id" } } }""")]
    [InlineData("""{ "class": { "inTree": { "entity": "Node", "parent": "ParentId", "of": "param:classId?" } } }""")]
    [InlineData("""{ "due-date": { "lt": "$now" } }""")]
    public void A_where_a_request_can_leave_open_is_refused_without_a_permission(string where)
    {
        Assert.Equal("/allRows", Assert.Single(Checked(where)).Pointer);
        Assert.Empty(Checked(where, "Shop.View"));
    }

    [Theory]
    [InlineData("""{ "project": "param:projectId", "status": "param:status?" }""")]
    [InlineData("""{ "id": { "in": [ "param:id" ] } }""")]
    [InlineData("""{ "owner": "$userEmployee" }""")]
    [InlineData("""{ "$or": [ { "project": "param:id" }, { "exists": { "model": "x.y", "match": { "a": "id" }, "where": { "b": "param:id" } } } ] }""")]
    [InlineData("""{ "$all": [ { "is-active": true }, { "order.exists": { "model": "x.y", "match": { "a": "id" }, "where": { "b": "param:id" } } } ] }""")]
    [InlineData("""{ "id": { "linkedFrom": { "model": "x.y", "field": "causes", "id": "param:id" } } }""")]
    public void A_where_bound_to_the_request_or_the_user_is_enough(string where) => Assert.Empty(Checked(where));

    [Fact]
    public void Every_shipped_source_that_reads_all_rows_passes()
    {
        var wrong = ShippedDefinitions.All("data-source").Where(d => d.Payload["provider"]?.GetValue<string>() is "record" or "record-aggregate").Where(d =>
        {
            var errors = new List<DefinitionFieldError>();
            RecordAccess.CheckAllRows(d.Payload["parameters"] as JsonObject, errors);
            return errors.Count > 0;
        }).Select(d => d.Key);
        Assert.Empty(wrong);
    }

    /// <summary>These lists and totals gave any signed-in user rows the model keeps for the holders of a right: now that right, or the right of the page they stand on.</summary>
    [Theory]
    [InlineData("equipment-documents", "Equipment.View|EngineeringDocuments.View")]
    [InlineData("equipment-vdr", "Equipment.View|VDR.View")]
    [InlineData("equipment-mrs", "Equipment.View|MaterialRequisition.View")]
    [InlineData("equipment-work-orders", null)]
    [InlineData("equipment-work-requests", null)]
    [InlineData("asset-failures", null)]
    [InlineData("asset-work-orders", null)]
    [InlineData("meeting-action-items", "Task.View")]
    [InlineData("report-correspondence-letters", "Correspondence.View")]
    [InlineData("report-correspondence-referrals", "Correspondence.View")]
    [InlineData("report-correspondence-volume", "Correspondence.View")]
    [InlineData("report-correspondence-chart-by-status-counts", "Correspondence.View")]
    [InlineData("report-correspondence-chart-by-discipline-counts", "Correspondence.View")]
    [InlineData("report-correspondence-top-senders-counts", "Correspondence.View")]
    [InlineData("report-correspondence-top-tags-counts", "Correspondence.View")]
    public void The_related_lists_and_the_letter_totals_ask_a_right(string source, string? permission)
    {
        var parameters = ShippedDefinitions.Payload("data-source", source)["parameters"]!;
        Assert.Null(parameters["allRows"]);
        Assert.Equal(permission, (string?)parameters["permission"]);
        if (permission is null)   // under the row access of the model, which gives nobody a row without a right
            Assert.Equal("none", (string?)ShippedDefinitions.Payload("model", (string)parameters["recordType"]!)["rowAccess"]!["default"]);
    }
}
