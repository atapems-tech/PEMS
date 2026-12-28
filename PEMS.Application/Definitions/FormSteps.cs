using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>
/// A form that takes a step of the flow of its model says so in <c>step</c>, and its save writes no transition:
/// <list type="bullet">
/// <item><c>"step": "reject"</c>: the save takes this step on the posted record (<c>field:id</c>); a list names the steps of which the first that is offered is
/// taken;</item>
/// <item>the field of the form called <c>comment</c> is the reason of the step;</item>
/// <item>an object says it in <c>take</c>, with what differs: <c>id</c> and <c>comment</c> name other fields of the form, anything else (<c>deny</c>,
/// <c>when</c>) belongs to the step.</item>
/// </list>
/// Steps written in the save run before it. An action without a handler takes a step the same way, after its own steps; it has no fields, so the reason is
/// named in <c>comment</c>. tools/unify/form_steps.py holds the same rules.
/// </summary>
public static class FormSteps
{
    public const string Step = "step";
    private const string Take = "take", Comment = "comment", Id = "id", Save = "save", Steps = "steps", Values = "values", Transition = "transition";

    /// <summary>The form with the step in its save; the form itself when it names none.</summary>
    public static JsonObject Whole(JsonObject form, string? model)
    {
        if (form[Step] is not { } written) return form;
        var whole = Lines.Over([], form.Where(p => p.Key != Step));
        var save = whole[Save] as JsonObject ?? [];
        Append(save, Move(written, FieldNames(form), model));
        if (save.Parent is null) whole[Save] = save;
        return whole;
    }

    /// <summary>The action with the step it names after its steps; the action itself when it names none.</summary>
    public static JsonObject WholeAction(JsonObject action, string? model)
    {
        if (action[Step] is not { } written) return action;
        if (action["handler"] is not null || action["parameters"] is not null)
            throw new FormatException("step stands in an action that names no handler and no parameters.");
        var whole = Lines.Over([], action.Where(p => p.Key != Step));
        Append(whole, Move(written, [], model));
        return whole;
    }

    private static void Append(JsonObject holder, JsonObject move)
    {
        var steps = holder[Steps] as JsonArray ?? [];
        steps.Add((JsonNode)move);
        if (steps.Parent is null) holder[Steps] = steps;
    }

    private static JsonObject Move(JsonNode written, HashSet<string?> fields, string? model)
    {
        var said = written as JsonObject ?? new() { [Take] = written.DeepClone() };
        var values = new JsonObject { [Id] = Posted(Word(said[Id]) ?? Id), [Transition] = "literal:" + Names(said[Take]) };
        if ((Word(said[Comment]) ?? (fields.Contains(Comment) ? Comment : null)) is { } reason) values[Comment] = Posted(reason);
        var move = Lines.Over(new() { ["as"] = "move", ["handler"] = "workflow.transition" }, said.Where(p => p.Key is not (Take or Id or Comment)));
        move[Values] = Lines.Over(values, said[Values] as JsonObject ?? []);
        StepShapes.WriteOut(move, model);
        return move;
    }

    private static string Posted(string field) => "field:" + field;

    private static string Names(JsonNode? take)
        => take is JsonArray list ? string.Join(',', list.Select(Word)) : Word(take)
            ?? throw new FormatException("step names a step of the flow, or says it in take.");

    private static HashSet<string?> FieldNames(JsonObject form)
        => (form["fields"] as JsonArray ?? []).Select(f => f is JsonObject o ? Word(o["name"]) : Word(f)).ToHashSet();
}
