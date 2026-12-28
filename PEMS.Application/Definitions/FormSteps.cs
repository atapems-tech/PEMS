using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>A form that takes a step of the flow of its model says so in <c>step</c> and writes only its own words: it has one column and its title on the
/// button, posts its fields to the step under their own names, saves under the permission of the step and goes back to the page of the record. An action
/// without a handler takes a step the same way, after its own steps; it has no fields, so the reason is named in <c>comment</c>. tools/unify/form_steps.py
/// holds the same rules.</summary>
public static class FormSteps
{
    public const string Step = "step";
    private const string Record = "record", Take = "take", Comment = "comment", Id = "id", Save = "save", Steps = "steps", Values = "values",
        Transition = "transition", Permission = "permission", Field = "field:";

    private static readonly CatalogInputs After = CatalogInputs.Of("action.after");

    /// <summary>The form with the step in its save; the form itself when it names none. <paramref name="recordPage"/> is the page of a record of the
    /// model.</summary>
    public static JsonObject Whole(JsonObject form, Lines model, string? recordPage = null)
    {
        if (form[Step] is not { } written)
            return form.FirstOrDefault(p => After.Contains(p.Key)).Key is not { } alone ? form
                : throw new FormatException($"{alone} stands beside step, or in save.");
        var whole = Lines.Over(new() { ["columns"] = 1, ["submitLabel"] = form["title"]?.DeepClone() },
            form.Where(p => p.Key != Step && !After.Contains(p.Key)));
        var said = form.Where(p => After.Contains(p.Key)).Concat(form[Save] as JsonObject ?? []).ToList();
        var save = new JsonObject { [Permission] = (written as JsonObject)?[Permission]?.DeepClone() };
        if (recordPage is not null && RecordOf(form) is { } record && !said.Any(p => p.Key == "redirectBack" && On(p.Value)))
            save["redirect"] = $"/p/{recordPage}?id={{{record}}}";
        save = Lines.Over(save, said);
        Append(save, Move(written, FieldNames(form, model), model));
        whole[Save] = save;
        return whole;
    }

    /// <summary>The field of the form that names the record its step works on; null when it takes no step, or on a record it finds itself.</summary>
    public static string? RecordOf(JsonObject form)
        => form[Step] is { } written && (written as JsonObject)?[Values]?[Id] is null ? Word((written as JsonObject)?[Id]) ?? Id : null;

    /// <summary>The records the form works on without asking for them: those it names in <c>record</c>, each a field of the model it fills or a name of its
    /// own, and the one its step works on. They come with the address of the form as hidden numbers.</summary>
    public static IReadOnlyList<(string Name, string? Field)> Carried(JsonObject form, Lines model)
    {
        var named = (form[Record] as JsonArray ?? (form[Record] is { } one ? [one.DeepClone()] : [])).Select(r => Word(r) is { Length: > 0 } name ? name
            : throw new FormatException("record is the name of a number the form carries, or a list of them."));
        (string Name, string? Field) One(string name) => model.Has(name) ? (model.Filled(name), name) : (name, null);
        var carried = named.Select(One).ToList();
        if (RecordOf(form) is { } taken) carried.Add((taken, null));
        return carried.DistinctBy(r => r.Name).ToList();
    }

    /// <summary>The action with the step it names after its steps; the action itself when it names none.</summary>
    public static JsonObject WholeAction(JsonObject action, Lines model)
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

    private static JsonObject Move(JsonNode written, IEnumerable<string> fields, Lines model)
    {
        var said = written as JsonObject ?? new() { [Take] = written.DeepClone() };
        var values = new JsonObject { [Id] = Posted(Word(said[Id]) ?? Id), [Transition] = Taken(said[Take]) };
        if (Word(said[Comment]) is { } reason) values[Comment] = Posted(reason);
        foreach (var field in fields.Where(f => f != Word(said[Id]) && f != Word(said[Comment]) && !values.ContainsKey(f))) values[field] = Posted(field);
        var move = Lines.Over(new() { ["as"] = "move", ["handler"] = "workflow.transition" }, said.Where(p => p.Key is not (Take or Id or Comment)));
        move[Values] = Lines.Over(values, StepShapes.WholeValues(said[Values] as JsonObject ?? []));
        StepShapes.WriteOut(move, model.Model);
        return move;
    }

    private static string Posted(string field) => Field + field;

    // the step by its name, the first offered of a list, or the one the user chose in a field of the form ("field:decision")
    private static string Taken(JsonNode? take)
        => (take is JsonArray list ? string.Join(',', list.Select(Word)) : Word(take)) is not { } name
            ? throw new FormatException("step names a step of the flow, or says it in take.")
            : name.StartsWith(Field, StringComparison.Ordinal) ? name : "literal:" + name;

    private static IEnumerable<string> FieldNames(JsonObject form, Lines model)
        => Carried(form, model).Select(r => r.Name).Concat((form["fields"] as JsonArray ?? []).Select(line => Word(line) ?? Word((line as JsonObject)?["name"])
            ?? (Word((line as JsonObject)?[Lines.Fills]) is { } slug ? model.Filled(slug) : null)).OfType<string>())
            .Distinct(StringComparer.Ordinal);
}
