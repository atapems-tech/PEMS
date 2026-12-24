using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Entities;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1386: where a running record goes on that stands on a stage an administrator added (<see cref="LegacyStages"/>).</summary>
public sealed class LegacyStagesTests
{
    private static readonly Dictionary<int, string> Known = new() { [1] = "review", [2] = "head" };
    private static readonly WorkflowStage[] Stages = [Stage(1, 10), Stage(2, 30), Stage(8, 20), Stage(9, 25)];   // 8 and 9 were added

    private static WorkflowStage Stage(int id, int order) => new() { WorkflowStageId = id, WorkflowVersionId = 1, StageOrder = order, Name = "S" + id };
    private static WorkflowInstance At(int? stage, string status = "Running") => new() { WorkflowInstanceId = 5, WorkflowVersionId = 1, CurrentStageId = stage, Status = status };
    private static WorkflowHistory Step(int id, int? from, int? to, int instance = 5) => new() { WorkflowHistoryId = id, WorkflowInstanceId = instance, FromStageId = from, ToStageId = to };

    [Fact]
    public void An_added_stage_goes_back_to_the_last_known_stage_the_record_left()
    {
        Assert.Equal("review", LegacyStages.Before(At(9), Known, [Step(1, null, 1), Step(2, 1, 8), Step(3, 8, 9), Step(4, 2, 1, instance: 6)], Stages));
        Assert.Equal("head", LegacyStages.Before(At(8), Known, [Step(1, null, 1), Step(2, 1, 2), Step(3, 2, 8)], Stages));   // sent back from the second stage
        Assert.Equal("review", LegacyStages.Before(At(8), Known, [Step(1, null, 8)], Stages));                             // no known stage before it: the first one
    }

    [Fact]
    public void A_known_stage_and_an_ended_record_are_left_alone()
    {
        Assert.Null(LegacyStages.Before(At(1), Known, [Step(1, null, 1)], Stages));
        Assert.Null(LegacyStages.Before(At(9, "Completed"), Known, [Step(1, 1, 9)], Stages));
        Assert.Null(LegacyStages.Before(At(9), new Dictionary<int, string>(), [Step(1, 1, 9)], Stages));
    }

    [Fact]
    public void The_start_log_names_the_added_stage() => Assert.Contains("'S9'", LegacyStages.Line(3, At(9), Stages, "review"));
}
