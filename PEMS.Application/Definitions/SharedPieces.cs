using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>What a container writes once and uses in several places.</summary>
public static partial class SharedPieces
{
    public const string Section = "shared", Use = "use", With = "with", Each = "each", Part = "part", Let = "let", More = "more";

    [GeneratedRegex(@"\blet\.([A-Za-z][A-Za-z0-9-]*)")]
    private static partial Regex LetName();

    /// <summary>The container with every piece written out; the container itself when it uses none.</summary>
    public static JsonObject Whole(JsonObject payload, List<DefinitionFieldError> problems, ModulePieces? modules = null)
    {
        if (ModulePieces.AccessOf(payload, modules) is { } access)
        {
            payload = (JsonObject)payload.DeepClone();
            payload[ModulePieces.Access] = access;
        }
        if (!payload.ContainsKey(Section) && !Holds(payload)) return payload;
        if (payload[Section] is not (null or JsonObject)) problems.Add(Wrong("/" + Section, "shared gives each piece a name: { name: piece }."));
        var reader = new Reader(payload[Section] as JsonObject ?? [], modules, problems);
        var whole = new JsonObject(payload.Where(p => p.Key != Section).Select(p => KeyValuePair.Create(p.Key, reader.Read(p.Value, "/" + p.Key))));
        foreach (var (at, name) in Unnamed(whole, ""))
            problems.Add(Wrong(at, $"{Let}.{name} is read here, and no {Let} around it says what it is."));
        return whole;
    }

    // the names of a let that are still there once everything is written out
    private static IEnumerable<(string At, string Name)> Unnamed(JsonNode? node, string at) => node switch
    {
        JsonObject o => o.SelectMany(p => Unnamed(p.Value, $"{at}/{DefinitionSections.Escape(p.Key)}")),
        JsonArray list => list.SelectMany((n, i) => Unnamed(n, $"{at}/{i}")),
        _ => LetName().Matches(Str(node) ?? "").Select(m => (at, m.Groups[1].Value)),
    };

    /// <summary>A stored definition as the studio shows it: the pieces it uses written out, and its own pieces beside them (a copy).</summary>
    public static JsonObject Shown(JsonObject payload)
    {
        var kind = payload[DefinitionSections.Model] is null ? DefinitionSections.Module : DefinitionSections.Model;
        var shown = (JsonObject)Whole(NestedDefinitions.Without(kind, payload), []).DeepClone();
        if (payload[Section] is { } own) shown[Section] = own.DeepClone();
        foreach (var (nest, entry, inner) in NestedDefinitions.In(kind, payload))   // each with its own pieces
        {
            var written = (JsonObject)entry.DeepClone();
            written["payload"] = Shown(inner);
            NestedDefinitions.EntryIn(shown, nest, make: true);
            shown[nest.Section]![nest.Key] = written;
        }
        return shown;
    }

    /// <summary>Changes <paramref name="payload"/> by what <paramref name="change"/> does to it as it is <see cref="Shown"/>; a section it leaves alone keeps
    /// its pieces, and in a changed one only what was changed is written out.</summary>
    public static string? Edit(JsonObject payload, Func<JsonObject, string?> change)
    {
        var (before, after) = (Shown(payload), Shown(payload));
        if (change(after) is { } problem) return problem;
        foreach (var name in before.Select(p => p.Key).Where(name => !after.ContainsKey(name)).ToList()) payload.Remove(name);
        foreach (var (name, value) in after)
            if (!before.ContainsKey(name) || !JsonNode.DeepEquals(before[name], value)) payload[name] = KeptShort.Of(payload[name], before[name], value);
        return null;
    }

    /// <summary>The names of the pieces <paramref name="node"/> uses, each as often as it stands there.</summary>
    public static IEnumerable<string> Used(JsonNode? node) => node switch
    {
        JsonObject o => (IsUse(o) ? [Str(o[Use])!] : Enumerable.Empty<string>()).Concat(o.SelectMany(p => Used(p.Value))),
        JsonArray list => list.SelectMany(Used),
        _ => [],
    };

    /// <summary>Takes away the expressions of the object's <c>let</c> that <paramref name="before"/> named and nothing in the object names any more. A name
    /// that <paramref name="before"/> did not name itself is read by a piece it uses, or beside the piece it stands in, and stays.</summary>
    public static void DropUnusedNames(JsonObject node, JsonObject before)
    {
        if (node[Let] is not JsonObject named) return;
        var (was, now) = (Asked(before), Asked(node));
        foreach (var name in named.Select(n => n.Key).Where(n => was.Contains(n) && !now.Contains(n)).ToList()) named.Remove(name);
        if (named.Count == 0) node.Remove(Let);
    }

    // the names an object with a let reads itself, and the names those use
    private static HashSet<string> Asked(JsonObject node)
    {
        static IEnumerable<string> In(string? text) => LetName().Matches(text ?? "").Select(m => m.Groups[1].Value);
        var asked = node.Where(p => p.Key != Let).SelectMany(p => In(p.Value?.ToJsonString())).ToHashSet(StringComparer.Ordinal);
        for (var more = asked.ToList(); more.Count > 0;) more = more.SelectMany(name => In(Str(node[Let]?[name]))).Where(asked.Add).ToList();
        return asked;
    }

    private static bool IsUse(JsonNode? node) => node is JsonObject o && Str(o[Use]) is not null;

    // the text of a button called more is no list that goes on
    private static bool IsMore(JsonNode? node) => node is JsonObject { Count: > 0 } o && o.All(p => p.Value is JsonArray or JsonObject);

    private static bool IsRepeat(JsonNode? node) => node is JsonObject { Count: 2 } o && o[Each] is JsonArray && o[Part] is JsonObject;

    private static bool Holds(JsonNode? node) => node switch
    {
        JsonObject o => IsUse(o) || IsRepeat(o) || o[Let] is JsonObject || o.Any(p => Holds(p.Value)),
        JsonArray list => list.Any(Holds),
        _ => false,
    };

    private static DefinitionFieldError Wrong(string at, string message) => new(at, "wrong-type", "Def_Err_Type", message);

    private sealed class Reader(JsonObject pieces, ModulePieces? modules, List<DefinitionFieldError> problems)
    {
        private readonly Stack<string> _open = new();   // the pieces being written out, so one that uses itself is found

        public JsonNode? Read(JsonNode? node, string at) => node switch
        {
            JsonArray list => ReadList(list, at),
            JsonObject o when IsUse(o) => ReadUse(o, at),
            JsonObject o when IsRepeat(o) => Refused(at, "each with part stands in a list."),
            JsonObject o => Named(ReadObject(o, at), o[Let], at),
            _ => node?.DeepClone(),
        };

        private JsonObject ReadObject(JsonObject o, string at)
            => new(o.Where(p => !IsLet(p)).Select(p => KeyValuePair.Create(p.Key, Read(p.Value, $"{at}/{DefinitionSections.Escape(p.Key)}"))));

        private JsonArray ReadList(JsonArray list, string at)
        {
            var read = new JsonArray();
            void Add(JsonNode? entry) => read.Add(entry);
            for (var i = 0; i < list.Count; i++)
            {
                var place = $"{at}/{i}";
                if (IsRepeat(list[i]))
                    foreach (var entry in (JsonArray)list[i]![Each]!)
                        if (entry is JsonObject words) Into(read, Read(Filled(list[i]![Part], words), place));
                        else problems.Add(Wrong(place + "/" + Each, "each is a list of objects: { word: value }."));
                else if (IsUse(list[i])) Into(read, ReadUse((JsonObject)list[i]!, place));
                else Add(Read(list[i], place));
            }
            return read;
        }

        private static void Into(JsonArray list, JsonNode? made)
        {
            if (made is not JsonArray several) { if (made is not null) list.Add(made); return; }
            foreach (var one in several) list.Add(one?.DeepClone());
        }

        private JsonNode? ReadUse(JsonObject use, string at)
        {
            var name = Str(use[Use])!;
            if ((pieces[name] ?? ModulePieces.Find(name, modules)) is not { } piece)
                return Refused($"{at}/{Use}", $"'{name}' is not a piece of shared, here or in the module it names.");
            if (_open.Contains(name)) return Refused($"{at}/{Use}", $"The piece '{name}' uses itself.");
            _open.Push(name);
            try
            {
                var said = use[With] is JsonObject words ? Filled(piece, words) : piece.DeepClone();
                var more = IsMore(use[More]) ? (JsonObject)use[More]! : [];
                var differs = new JsonObject(use.Where(p => p.Key is not (Use or With) && (p.Key != More || more.Count == 0))
                    .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
                if (differs.Count + more.Count == 0) return Read(said, at);
                if (said is not JsonObject whole) return Refused(at, $"The piece '{name}' is no object, so nothing can differ from it.");
                if (IsUse(whole)) whole = Read(whole, at) as JsonObject ?? [];
                var let = Over(whole[Let] as JsonObject ?? [], differs[Let] as JsonObject ?? []);
                var made = Over(ReadObject(whole, at), ReadObject(differs, at));
                GoOn(made, ReadObject(more, at), $"{at}/{More}");
                return Named(made, let, at);
            }
            finally { _open.Pop(); }
        }

        // the lists of the piece go on with what "more" says
        private void GoOn(JsonObject made, JsonObject more, string at)
        {
            foreach (var (name, value) in more)
            {
                var place = $"{at}/{DefinitionSections.Escape(name)}";
                if (made[name] is null) made[name] = value?.DeepClone();
                else if ((made[name], value) is (JsonArray list, JsonArray entries)) foreach (var entry in entries) list.Add(entry?.DeepClone());
                else if ((made[name], value) is (JsonObject held, JsonObject inner)) GoOn(held, inner, place);
                else problems.Add(Wrong(place, $"more goes on with a list, and '{name}' of the piece is none."));
            }
        }

        private JsonNode? Refused(string at, string message)
        {
            problems.Add(Wrong(at, message));
            return null;
        }

        private JsonObject Named(JsonObject read, JsonNode? let, string at)
        {
            if (let is not JsonObject { Count: > 0 } names) return read;
            foreach (var (name, _) in names.Where(n => Str(n.Value) is null)) problems.Add(Wrong($"{at}/{Let}/{name}", "let names an expression: a text."));
            var open = new HashSet<string>(StringComparer.Ordinal);   // the names being written out: one that means itself stays, and is told at the end
            string In(string text) => LetName().Replace(text, Meant);
            string Meant(Match said)
            {
                var name = said.Groups[1].Value;
                if (Str(names[name]) is not { } expression || !open.Add(name)) return said.Value;
                try { return "(" + In(expression) + ")"; }
                finally { open.Remove(name); }
            }
            return (JsonObject)Texts(read, In)!;
        }
    }

    // an object of expressions; a property called let that is anything else belongs to the part it stands in
    private static bool IsLet(KeyValuePair<string, JsonNode?> property) => property is { Key: Let, Value: JsonObject };

    private static JsonObject Over(JsonObject whole, JsonObject differs)
    {
        var made = whole.DeepClone().AsObject();
        foreach (var (name, value) in differs)
            if (value is null) made.Remove(name);
            else made[name] = value is JsonObject inner && made[name] is JsonObject held ? Over(held, inner) : value.DeepClone();
        return made;
    }

    private static JsonNode? Filled(JsonNode? piece, JsonObject words)
    {
        string In(string text) => words.Aggregate(text, (said, w) => w.Value is JsonValue v
            ? said.Replace("{" + w.Key + "}", v.ToString(), StringComparison.Ordinal) : said);
        return piece switch
        {
            JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(In(p.Key), Filled(p.Value, words)))),
            JsonArray list => new JsonArray([.. list.Select(n => Filled(n, words))]),
            JsonValue v when Str(v) is { } text => words.FirstOrDefault(w => text == "{" + w.Key + "}") is { Key: not null } whole ? whole.Value?.DeepClone()
                : JsonValue.Create(In(text)),
            _ => piece?.DeepClone(),
        };
    }

    private static JsonNode? Texts(JsonNode? node, Func<string, string> change) => node switch
    {
        JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, Texts(p.Value, change)))),
        JsonArray list => new JsonArray([.. list.Select(n => Texts(n, change))]),
        JsonValue v when Str(v) is { } text => JsonValue.Create(change(text)),
        _ => node?.DeepClone(),
    };
}
