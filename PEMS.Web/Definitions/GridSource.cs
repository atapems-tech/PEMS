using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>What a grid read asks: a data source by its key, or (<paramref name="Read"/>) the rows of a model by the parameters of the provider record, as a
/// rows-pipeline, or a join or union of it, writes them in place of a source. Only a published definition gives a read, never the text of a request.</summary>
public sealed record GridSource(string Key, JsonObject? Read = null)
{
    public const string ReadProperty = "read";

    // the parameter of a read that takes a value of the row: "row:vendorId" is asked as param:row_vendorId
    private const string RowParam = "row_";
    private static readonly Regex Param = new(@"\bparam[:.]([A-Za-z][A-Za-z0-9_-]*)", RegexOptions.Compiled);

    public static implicit operator GridSource(string key) => new(key);

    /// <summary>The name a message says: the key, or the model that is read.</summary>
    public string Name => Str(Read?["recordType"]) ?? Key;

    /// <summary>The names of the request parameters <paramref name="json"/> asks (param:name, param.name).</summary>
    internal static IEnumerable<string> ParamsIn(string json) => Param.Matches(json).Select(m => m.Groups[1].Value);

    /// <summary>What a rows-pipeline, or a join or union of it, reads, and the filters handed to it: its own
    /// <c>args</c>, and for a <c>read</c> also each parameter and each value of the row it names. Pure.</summary>
    public static (GridSource Source, JsonObject? Args) Of(JsonObject stage)
    {
        var args = stage["args"] as JsonObject;
        if (stage[ReadProperty] is not JsonObject written) return (Str(stage["source"])!, args);
        var handed = (JsonObject?)args?.DeepClone() ?? [];
        var asked = ParamsIn(written.ToJsonString(PemsJson.Options)).ToList();
        var read = (JsonObject)OfRow(written, handed)!;
        foreach (var name in asked) if (!handed.ContainsKey(name)) handed[name] = $"param:{name}?";
        return (new GridSource(read.ToJsonString(PemsJson.Options), read), handed);
    }

    // a copy of the read with every row:column as a parameter, which args fills from the row
    private static JsonNode? OfRow(JsonNode? node, JsonObject args)
    {
        switch (node)
        {
            case JsonObject o: return new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, OfRow(p.Value, args))).ToList());
            case JsonArray list: return new JsonArray(list.Select(n => OfRow(n, args)).ToArray());
        }
        if (Str(node) is not { } text || !RowsPipelineEach.IsRow(text)) return node?.DeepClone();
        var name = RowParam + text[RowsPipelineEach.Prefix.Length..];
        args[name] = text;
        return "param:" + name;
    }
}
