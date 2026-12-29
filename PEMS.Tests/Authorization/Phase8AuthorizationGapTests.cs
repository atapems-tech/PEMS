using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Authorization;

/// <summary>
/// PEMS Phase 8 (independent audit): creating a crew for a work order ran without any permission check once. SCRUM-1250: the write is the action work-order-create-crew of the model
/// organization.crew (steps over the record engine), so the gap stays closed by the definition: the action names WorkOrder.Edit and asks the section guard before it writes.
/// </summary>
public class Phase8AuthorizationGapTests
{
    [Fact]
    public void Creating_a_crew_for_a_work_order_requires_WorkOrder_Edit()
        => Assert.Equal("WorkOrder.Edit", ShippedDefinitions.Payload("action", "work-order-create-crew")["permission"]!.GetValue<string>());

    [Fact]
    public void Creating_a_crew_for_a_work_order_asks_the_section_guard_before_the_write_and_never_skips_it()
    {
        var steps = ShippedDefinitions.Payload("action", "work-order-create-crew")["parameters"]!["steps"]!.AsArray();

        Assert.Equal(new[] { "record.read", "record.create", "access.record", "record.create" }, steps.Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        Assert.Equal("requirements", (string?)steps[0]!["parameters"]!["gate"]);
        Assert.Null(steps[0]!["when"]);   // on this page the work order is required: no work order is a refusal, not a pass
        Assert.Equal("organization.crew", steps[1]!["parameters"]!["model"]!.GetValue<string>());
        Assert.Equal("work-order", steps[1]!["parameters"]!["map"]!["workOrderId"]!.GetValue<string>());
    }
}
