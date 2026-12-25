using PEMS.Web.Models;

namespace PEMS.Tests.Workflow;

/// <summary>SCRUM-58: the kind of act of a step gives its button and its line in the history, without a status word of the module.</summary>
public sealed class WorkflowComponentsTests
{
    [Fact]
    public void An_act_has_the_tone_of_its_button_and_asks_before_what_cannot_be_undone()
    {
        Assert.Equal(["success", "danger", "warning", "primary"], new[] { "Approve", "Reject", "Return", "Custom" }.Select(WorkflowComponents.Tone));
        Assert.NotNull(WorkflowComponents.Question("Reject"));
        Assert.NotNull(WorkflowComponents.Question("Cancel"));
        Assert.Null(WorkflowComponents.Question("Approve"));
        Assert.Null(WorkflowComponents.Question(null));
    }

    [Fact]
    public void An_act_that_was_taken_is_told_in_the_language_of_the_page_and_an_unknown_one_by_its_name()
    {
        Assert.Equal(("Approved", "success"), WorkflowComponents.Taken("Approve", fa: false));
        Assert.Equal(("تأیید شد", "success"), WorkflowComponents.Taken("approve", fa: true));
        Assert.Equal(("Escalate", "neutral"), WorkflowComponents.Taken("Escalate", fa: false));
    }
}
