using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>Where a form saves what it asks, for the editor that adds a field to it: each way it saves (a new record, a record that is there, or the form
/// itself) saves what it shows, or has steps that write a record of the model itself. One such step takes the field, of several the one new record;
/// else somebody chooses among <see cref="Choices"/>. A step of another model, or one that says elsewhere what it writes, never takes it.</summary>
public sealed class FormSaves
{
    /// <summary>The choice of every step that writes a record of the model.</summary>
    public const string Everywhere = "all";

    private const string Create = "record.create", Map = "map", Model = "model", Handler = "handler", Steps = "steps", Save = "save", ActionKey = "actionKey",
        Actions = "actions";

    // the handlers whose map says which values of the form a record gets; a save without one works by the name of its action
    private static readonly string?[] Mapping = [null, Create, "record.createFrom", "record.update", "record.save"];
    private static readonly string[] Modes = ["create", "edit"], Usual = ["create", "edit", "update"];
    private static readonly string[] Saving = [.. Modes, Save, ActionKey, FormSteps.Step, SharedPieces.Use];   // what says how a form saves

    /// <summary>A step that writes a record of the model: <paramref name="At"/> is its place among what the way saves with.</summary>
    public sealed record Write(int At, JsonObject Step)
    {
        /// <summary>Its name among the choices.</summary>
        public string Name => At.ToString(CultureInfo.InvariantCulture);
        public bool IsNew => Word(Step[Handler]) == Create;
        /// <summary>It runs every time, not only under a condition.</summary>
        public bool Always => Step["when"] is null;
        /// <summary>It works on the record the form was opened for, not on one another step found.</summary>
        public bool OfTheForm => (Word(Said["id"]) ?? Word((Step["values"] as JsonObject)?["id"]) ?? "field:").StartsWith("field:", StringComparison.Ordinal);
        internal JsonObject Said => InputsOf(Step);
        internal JsonArray? Listed => Said[Model] is null ? Step["writes"] as JsonArray : null;
    }

    /// <summary>One way to save: it shows what it saves (<paramref name="Shown"/>, by the name of its action alone when <paramref name="ByName"/>), or
    /// writes with steps, or takes no field for a reason (the key of its text).</summary>
    private sealed record Way(IReadOnlyList<Write> Writes, bool Shown = false, bool ByName = false, string? Refused = null)
    {
        public Write? Clear { get; } = Writes is [{ Always: true } only] ? only : Writes.Where(w => w.IsNew && w.Always).ToList() is [var made] ? made : null;
        public bool Asks => Writes.Count > 0 && Clear is null;
    }

    private readonly JsonObject _root, _form;
    private readonly string _model;
    private readonly List<JsonObject> _saves = [];
    private readonly List<Way> _ways;

    /// <param name="root">The model as it is stored.</param>
    /// <param name="key">The key of the form in its section <c>form</c>.</param>
    /// <param name="model">The address of the model, <c>module.model</c>.</param>
    public FormSaves(JsonObject root, string key, string model)
    {
        (_root, _form, _model) = (root, (root["form"] as JsonObject)?[key] as JsonObject ?? [], model);
        _ways = WaysOf(_form, key).Select(way => Read(way.Block, way.Action)).ToList();
    }

    /// <summary>Why the form takes no field, as the key of a text; null when it takes one.</summary>
    public string? Refused => _ways.Select(w => w.Refused).FirstOrDefault(r => r is not null) ?? (_ways.Count(w => w.Asks) > 1 ? "designer.ownWay" : null);

    /// <summary>The steps to choose among; none when it is clear which one takes the field, or when none does.</summary>
    public IReadOnlyList<Write> Choices => Refused is null && _ways.FirstOrDefault(w => w.Asks) is { } asking ? asking.Writes : [];

    /// <summary>Saves the field too, in the step that is clear or in the chosen one (<see cref="Everywhere"/>: in each); the line the form shows it with, or
    /// the key of the text that says why not.</summary>
    public (JsonNode? Line, string? Refused) Take(string field, string? step)
    {
        if (Refused is { } refused) return (null, refused);
        var taking = new List<Write>();
        foreach (var way in _ways.Where(w => w.Writes.Count > 0))
        {
            IReadOnlyList<Write> chosen = way.Clear is { } clear ? [clear] : way.Writes.Where(w => step == Everywhere || w.Name == step).ToList();
            if (chosen.Count == 0) return (null, "designer.chooseStep");
            taking.AddRange(chosen);
        }
        // a step that lists the fields it writes takes the value of the form field that fills them, which has a name of its own
        var listed = taking.Any(w => w.Listed is not null);
        if (listed && _ways.Any(w => w.ByName)) return (null, "designer.ownWay");
        var lines = new Lines(_root);
        var posted = listed ? lines.Filled(field) : field;
        foreach (var write in taking) lines.WriteMap(write.Said);
        // its value comes from elsewhere already, or its name means another field there
        if (taking.Any(w => w.Said[Map] is JsonObject map && map.Any(m => (m.Key == posted) != (Word(m.Value) == field)))) return (null, "designer.savedAlready");
        foreach (var write in taking)
            if (write.Listed is { } slugs) { if (slugs.All(s => Word(s) != field)) slugs.Add(field); }
            else if (write.Said[Map] is JsonObject map) map[posted] = field;
            else ((JsonArray)write.Said[Map]!).Add((JsonNode?)(posted == field ? JsonValue.Create(field) : new JsonObject { [posted] = field }));
        return (listed ? new JsonObject { [Lines.Fills] = field } : field, null);
    }

    /// <summary>What the form no longer asks is not saved as empty; a value a step works out itself stays.</summary>
    public void Forget(JsonNode? line)
    {
        var filled = Word((line as JsonObject)?[Lines.Fills]);
        var lines = new Lines(_root);
        var posted = filled is null ? Word(line) ?? Word((line as JsonObject)?["name"]) : lines.Filled(filled);
        if (posted is null) return;
        foreach (var step in _saves)
        {
            lines.WriteMap(InputsOf(step));
            if ((step["values"] as JsonObject)?.ContainsKey(posted) != true) (InputsOf(step)[Map] as JsonObject)?.Remove(posted);
            if (step["writes"] is JsonArray slugs && slugs.FirstOrDefault(s => Word(s) == (filled ?? posted)) is { } gone) slugs.Remove(gone);
        }
    }

    /// <summary>A form that was just added and says nothing of its saving makes a new record, as the model saves one.</summary>
    public static void Begin(JsonObject form)
    {
        if (!Saving.Any(form.ContainsKey)) form[Modes[0]] = new JsonObject();
    }

    private Way Read(JsonObject block, string action)
    {
        var own = block[Save] as JsonObject;
        var takesStep = block[FormSteps.Step] is not null;
        var byName = Usual.Any(verb => action.EndsWith("-" + verb, StringComparison.Ordinal) || action == $"{_model}.{verb}");
        var named = own is null ? ((_form[Actions] as JsonObject)?[action] ?? (_root[Actions] as JsonObject)?[action]) as JsonObject : null;
        if (named is not null && IsShared(action)) return new([], Refused: "designer.savesElsewhere");
        if ((own ?? named) is not { } save)
            return takesStep ? new([], Refused: "designer.savesStep") : byName ? new([], true, true) : new([], Refused: "designer.savesElsewhere");
        var steps = (save[Steps] as JsonArray ?? []).OfType<JsonObject>().Prepend(save).ToList();
        _saves.AddRange(steps);
        if (steps.Any(s => AskedField.SavedBy(Word(s[Handler]), InputsOf(s), s["writes"]) && IsOwn(s))) return new([], true);
        var writes = steps.Select((s, at) => new Write(at, s)).Where(w => w.Listed is not null
            || Mapping.Contains(Word(w.Step[Handler])) && w.Said[Map] is JsonObject or JsonArray && IsOwn(w.Step)).ToList();
        if (writes.Count > 0) return new(writes);
        if (!takesStep && save[Steps] is null && save[Handler] is null && save[SharedPieces.Use] is null && (own is not null || byName)) return new([], true, true);
        if (save[Steps] is null && save[Handler] is null) return new([], Refused: takesStep ? "designer.savesStep" : "designer.savesElsewhere");
        return new([], Refused: takesStep || steps.Any(s => Word(s[Handler]) == "workflow.transition") ? "designer.savesStep"
            : steps.Any(s => Word(s[Handler]) == "operation.invoke") ? "designer.savesByProgram" : "designer.savesOther");
    }

    // a write that takes a shared piece, or that is of a class of the product, says elsewhere what it saves
    // (the model of a written-out piece stands beside its parameters)
    private bool IsOwn(JsonObject step) => InputsOf(step) is var said && said[SharedPieces.Use] is null && said["entity"] is null
        && (Word(said[Model]) ?? Word(step[Model]) ?? _model) == _model;

    private static JsonObject InputsOf(JsonObject step) => step["parameters"] as JsonObject ?? step;   // the inputs of a step stand on it, or under parameters

    // an action that something else than this form runs too would save the field as empty there
    private bool IsShared(string action)
        => (_root["form"] as JsonObject ?? []).Count(f => f.Value is JsonObject form && WaysOf(form, f.Key).Any(way => way.Action == action)) > 1
            || Regex.IsMatch(_root.ToJsonString(), $@"/a/{Regex.Escape(action)}(?![\w.-])", RegexOptions.CultureInvariant);

    // each way with its action: that of the form, or its own name when it gives none, as ModelSections writes it
    private static IEnumerable<(JsonObject Block, string Action)> WaysOf(JsonObject form, string key)
    {
        var ways = Modes.Where(mode => form[mode] is JsonObject).Select(mode => (Block: (JsonObject)form[mode]!, Name: $"{key}-{mode}")).ToList();
        return (ways.Count > 0 ? ways : [(form, key)]).Select(way => (way.Block, Word(way.Block[ActionKey]) ?? Word(form[ActionKey]) ?? way.Name));
    }
}
