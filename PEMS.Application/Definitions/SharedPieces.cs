using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>
/// What a container writes once and uses in several places. It is written out before anything else reads the container:
/// <list type="bullet">
/// <item>the section <c>shared</c> gives a piece a name; <c>{ "use": "name" }</c> stands for it anywhere in the container. A piece that is a list goes into the
/// list it is used in;</item>
/// <item>what stands beside <c>use</c> is what differs: an object goes into the object of the piece, any other value takes its place, and null takes a line
/// away;</item>
/// <item><c>"with": { "word": value }</c> fills <c>{word}</c> in the piece; a text that is only <c>{word}</c> becomes the value itself;</item>
/// <item><c>{ "each": [ {...}, {...} ], "part": {...} }</c> in a list stands for the part once per entry, filled with the entry;</item>
/// <item><c>"let": { "due": "expression" }</c> names an expression: <c>let.due</c> in the object that says it, and in all it holds, is that expression. A later
/// name may use an earlier one.</item>
/// <item>a name with a point, <c>{ "use": "module.name" }</c>, is a piece of a module, for all its containers (<see cref="ModulePieces"/>);</item>
/// <item>a model that writes no <c>access</c> has the one its module gives it (<see cref="ModulePieces.AccessOf"/>).</item>
/// </list>
/// tools/unify/shared_pieces.py holds the same rules.
/// </summary>
public static partial class SharedPieces
{
    public const string Section = "shared", Use = "use", With = "with", Each = "each", Part = "part", Let = "let";

    [GeneratedRegex(@"\blet\.([A-Za-z][A-Za-z0-9-]*)")]
    private static partial Regex LetName();

    /// <summary>The container with every piece written out; the container itself when it uses none. <paramref name="modules"/>: the modules at hand.</summary>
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
        return new JsonObject(payload.Where(p => p.Key != Section).Select(p => KeyValuePair.Create(p.Key, reader.Read(p.Value, "/" + p.Key))));
    }

    /// <summary>The names of the pieces <paramref name="node"/> uses, each as often as it stands there.</summary>
    public static IEnumerable<string> Used(JsonNode? node) => node switch
    {
        JsonObject o => (IsUse(o) ? [Str(o[Use])!] : Enumerable.Empty<string>()).Concat(o.SelectMany(p => Used(p.Value))),
        JsonArray list => list.SelectMany(Used),
        _ => [],
    };

    /// <summary>Takes away the expressions of the object's <c>let</c> that nothing in it names any more.</summary>
    public static void DropUnusedNames(JsonObject node)
    {
        if (node[Let] is not JsonObject named) return;
        var asked = LetName().Matches(string.Join('\n', node.Where(p => p.Key != Let).Select(p => p.Value?.ToJsonString()))).Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var (name, expression) in named.Reverse().ToList())   // a later name may use an earlier one
            if (asked.Contains(name)) asked.UnionWith(LetName().Matches(Str(expression) ?? "").Select(m => m.Groups[1].Value));
            else named.Remove(name);
        if (named.Count == 0) node.Remove(Let);
    }

    private static bool IsUse(JsonNode? node) => node is JsonObject o && Str(o[Use]) is not null;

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
                var differs = new JsonObject(use.Where(p => p.Key is not (Use or With)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
                if (differs.Count == 0) return Read(said, at);
                if (said is not JsonObject whole) return Refused(at, $"The piece '{name}' is no object, so nothing can differ from it.");
                if (IsUse(whole)) whole = Read(whole, at) as JsonObject ?? [];
                var let = Over(whole[Let] as JsonObject ?? [], differs[Let] as JsonObject ?? []);
                return Named(Over(ReadObject(whole, at), ReadObject(differs, at)), let, at);
            }
            finally { _open.Pop(); }
        }

        private JsonNode? Refused(string at, string message)
        {
            problems.Add(Wrong(at, message));
            return null;
        }

        /// <summary>The object with the expressions its <c>let</c> names.</summary>
        private JsonObject Named(JsonObject read, JsonNode? let, string at)
        {
            if (let is not JsonObject { Count: > 0 } names) return read;
            foreach (var (name, _) in names.Where(n => Str(n.Value) is null)) problems.Add(Wrong($"{at}/{Let}/{name}", "let names an expression: a text."));
            var open = new HashSet<string>(StringComparer.Ordinal);   // the names being written out: one that means itself stays as it stands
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

    /// <summary>The lines of <paramref name="differs"/> over those of <paramref name="whole"/>, objects in objects; null takes a line away.</summary>
    private static JsonObject Over(JsonObject whole, JsonObject differs)
    {
        var made = whole.DeepClone().AsObject();
        foreach (var (name, value) in differs)
            if (value is null) made.Remove(name);
            else made[name] = value is JsonObject inner && made[name] is JsonObject held ? Over(held, inner) : value.DeepClone();
        return made;
    }

    /// <summary>The piece with its words filled in, also in the names of its properties.</summary>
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
