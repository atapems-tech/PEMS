using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Web.Definitions;

/// <summary>A text an expression stores or shows stands beside it in both languages: <c>"texts": { "why": { "fa": "...", "en": "..." } }</c>, read as
/// <c>step.texts.why</c> anywhere in the object that holds <c>texts</c>. Before the action runs or the source is read, each one is replaced by the text in the
/// language of the user, so no handler has an input of its own for it.</summary>
public sealed partial class ParameterSettings
{
    private const string OwnTexts = "texts";

    [GeneratedRegex(@"\bstep\.texts\.(?<name>[A-Za-z][A-Za-z0-9]*)", RegexOptions.CultureInvariant)]
    private static partial Regex OwnText();

    /// <summary>A copy of <paramref name="node"/> with the texts that stand beside their expressions filled in; the same object when it reads none.
    /// Pure.</summary>
    public static JsonNode? WithOwnTexts(JsonNode? node, string culture)
    {
        if (node is null || !OwnText().IsMatch(node.ToJsonString())) return node;
        var copy = node.DeepClone();
        Fill(copy, culture);
        return copy;
    }

    // from the inside out: the nearest texts that has the name gives it
    private static void Fill(JsonNode? node, string culture)
    {
        if (node is JsonArray list) foreach (var item in list) Fill(item, culture);
        if (node is not JsonObject holder) return;
        foreach (var (_, part) in holder.ToList()) Fill(part, culture);
        if (holder[OwnTexts] is not JsonObject { Count: > 0 } texts || !texts.All(t => IsInBoth(t.Value))) return;
        var read = new HashSet<string>(StringComparer.Ordinal);
        Replace(holder, said => OwnText().Replace(said, m =>
        {
            if (texts[m.Groups["name"].Value] is not { } text) return m.Value;
            read.Add(m.Groups["name"].Value);
            return Quoted(ValuesComputeStep.TextIn(text, culture));
        }));
        foreach (var name in read) texts.Remove(name);   // one that nothing reads stays, for the check of the handler
        if (texts.Count == 0) holder.Remove(OwnTexts);
    }

    private static void Replace(JsonNode node, Func<string, string> change)
    {
        if (node is JsonObject holder)
            foreach (var (name, part) in holder.Where(p => p.Key != OwnTexts || p.Value is not JsonObject).ToList())
                if (Str(part) is { } said) { if (change(said) is var now && now != said) holder[name] = now; }
                else if (part is not null) Replace(part, change);
        if (node is JsonArray list)
            for (var i = 0; i < list.Count; i++)
                if (Str(list[i]) is { } said) { if (change(said) is var now && now != said) list[i] = now; }
                else if (list[i] is { } part) Replace(part, change);
    }
}
