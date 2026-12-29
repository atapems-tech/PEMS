using PEMS.UI.Abstractions;

namespace PEMS.Web.Models;

/// <summary>How a page shows an act of a flow (<see cref="Definitions.FlowTransition.Action"/>): its button and its line in the history. Pure.</summary>
public static class WorkflowComponents
{
    /// <summary>Whether an act has a text and a look of its own; one that only its flow knows has not.</summary>
    public static bool Knows(string action) => DefaultTexts.FlowAct(action) is not null;

    /// <summary>The line of an act that was taken; an act without a text of its own shows its name.</summary>
    public static (string Title, string Tone) Taken(string action, string language)
        => DefaultTexts.FlowAct(action) is { } act ? (DefaultTexts.In(DefaultTexts.Text("flowAct." + act.Key), language), act.Tone) : (action, "neutral");

    /// <summary>The tone of the button of an act.</summary>
    public static string Tone(string action) => DefaultTexts.FlowAct(action)?.Button ?? "primary";

    /// <summary>What the button of an act asks before it is taken; null for one that asks nothing.</summary>
    public static TranslatableText? Question(string? action)
        => DefaultTexts.FlowAct(action) is { Confirm: true } ? DefaultTexts.Text("flowAct.confirm") : null;
}
