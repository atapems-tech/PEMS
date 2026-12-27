using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>
/// A form that takes a step of the flow of its model says so in <c>step</c>, and its save writes no transition:
/// <list type="bullet">
/// <item><c>"step": "reject"</c>: the save takes this step on the posted record (<c>field:id</c>); a list names the steps of which the first that is offered is taken;</item>
/// <item>the field of the form called <c>comment</c> is the reason of the step;</item>
/// <item>an object says it in <c>take</c>, with what differs: <c>id</c> and <c>comment</c> name other fields of the form, anything else (<c>deny</c>, <c>when</c>) belongs to the step.</item>
/// </list>
/// Steps written in the save run before it. tools/unify/form_steps.py holds the same rules.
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
        var steps = save[Steps] as JsonArray ?? [];
        steps.Add((JsonNode)Move(written, FieldNames(form), model));
        save[Steps] = steps;
        if (save.Parent is null) whole[Save] = save;
        return whole;
    }

    private static JsonObject Move(JsonNode written, HashSet<string?> fields, string? model)
    {
        var said = written as JsonObject ?? new() { [Take] = written.DeepClone() };
        var values = new JsonObject { [Id] = Posted(Lines.Str(said[Id]) ?? Id), [Transition] = "literal:" + Names(said[Take]) };
        if ((Lines.Str(said[Comment]) ?? (fields.Contains(Comment) ? Comment : null)) is { } reason) values[Comment] = Posted(reason);
        var move = Lines.Over(new() { ["as"] = "move", ["handler"] = "workflow.transition" }, said.Where(p => p.Key is not (Take or Id or Comment)));
        move[Values] = Lines.Over(values, said[Values] as JsonObject ?? []);
        StepShapes.WriteOut(move, model);
        return move;
    }

    private static string Posted(string field) => "field:" + field;

    private static string Names(JsonNode? take)
        => take is JsonArray list ? string.Join(',', list.Select(Lines.Str)) : Lines.Str(take) ?? throw new FormatException("step names a step of the flow, or says it in take.");

    private static HashSet<string?> FieldNames(JsonObject form)
        => (form["fields"] as JsonArray ?? []).Select(f => f is JsonObject o ? Lines.Str(o["name"]) : Lines.Str(f)).ToHashSet();
}
