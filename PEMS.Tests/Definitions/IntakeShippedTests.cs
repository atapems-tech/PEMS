using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>The shipped intake of a vendor document, and the work request an inspection raises (a record of the work request model with its texts from the row).</summary>
public sealed class IntakeShippedTests
{
    [Fact]
    public void The_intake_action_carries_the_area_of_the_file_to_the_item()
    {
        var step = ShippedDefinitions.Payload("action", "vdr-intake-create")["parameters"]!["steps"]![0]!;
        Assert.Equal("area", (string?)step["parameters"]!["map"]!["area"]);
        Assert.Equal("field:area", (string?)step["values"]!["area"]);
        var defaults = step["parameters"]!["defaults"]!;   // the not-null columns the old service filled (found on a running main)
        Assert.Equal(0, (int?)defaults["sequence-no"]);
        Assert.False((bool?)defaults["multi-discipline"]);
    }

    [Fact]
    public void The_inspection_work_request_is_a_record_create_of_the_work_request_model_with_the_texts_of_the_row_and_no_function_of_its_own()
    {
        var payload = ShippedDefinitions.Payload("action", "inspection-raise-work-request");
        var parameters = payload["parameters"]!;
        Assert.Equal("record.create", (string?)payload["handler"]);   // SCRUM-1250 (wave 3): the record engine, no longer WorkRequestPage.Create
        Assert.Equal("work.work-request", (string?)parameters["recordType"]);
        Assert.Equal("High", (string?)parameters["defaults"]!["requested-priority"]);
        Assert.Equal("reported-condition", (string?)parameters["map"]!["reportedCondition"]);
        foreach (var screen in new[] { "core.inspections", "core.equipment-passport" })
        {
            var text = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", screen + ".json"));
            Assert.Contains("Inspection Alert - {raw.inspectionType} - Equipment #{raw.equipmentId}", text);
            Assert.Contains("\"reportedCondition\": \"Inspection {raw.inspectionType} on", text);   // the reported condition is the same text as the description
        }
    }
}
