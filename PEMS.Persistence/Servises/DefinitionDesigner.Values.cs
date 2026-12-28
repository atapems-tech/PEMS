using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>One place of a definition by its JSON pointer: a value of any type, a text in both languages, or the inputs of a part.</summary>
public sealed partial class DefinitionDesigner
{
    public async Task<List<DefinitionValueRow>> ValueAsync(string reference, string pointer)
    {
        var at = string.IsNullOrWhiteSpace(pointer) ? "/" : pointer.Trim();
        // The document EditAsync changes, so the form opens with the value it will replace
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served
            || await ServedDefinitions.CurrentAsync(definitions, served) is not { Root: { } root } shown) return [];

        var places = ReadOnlyPlaces.Of(served, shown);
        var node = JsonPointer.Resolve(root, at);
        var type = DefinitionValueTypes.Of(node);
        var texts = type == DefinitionValueTypes.Texts ? (JsonObject)node! : null;
        var text = node is JsonValue value ? (value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString()) : "";
        return [new DefinitionValueRow(reference!, at, JsonPointer.Parent(at), type, node?.ToJsonString() ?? "", text,
            texts?["en"]?.GetValue<string>() ?? "", texts?["fa"]?.GetValue<string>() ?? "", places.Told(root, at), places.At(at) is null ? "" : "true")];
    }

    public Task<(bool Success, string? Error)> SetValueAsync(string reference, string pointer, string valueJson, string actor)
    {
        JsonNode? value;
        try { value = JsonNode.Parse(valueJson); }
        catch (JsonException) { return Refuse(T("مقدار JSON معتبری نیست.", "The value is not valid JSON.")); }
        return EditAsync(reference, actor, "Designer: set " + pointer, root => Put(root, pointer, _ => value));
    }

    public Task<(bool Success, string? Error)> SetScalarAsync(string reference, string pointer, string? value, string type, string actor)
    {
        var text = value ?? "";
        JsonNode? node;
        switch ((type ?? "").Trim())
        {
            case DefinitionValueTypes.Text:
                node = JsonValue.Create(text);
                break;
            case DefinitionValueTypes.Number:
                if (!decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                    return Refuse($"'{text}' is not a number (use digits and a dot).");
                node = number == decimal.Truncate(number) && number >= long.MinValue && number <= long.MaxValue ? JsonValue.Create((long)number)
                    : JsonValue.Create(number);
                break;
            case DefinitionValueTypes.YesNo:
                var answer = text.Trim().ToLowerInvariant() switch { "true" or "yes" or "1" => (bool?)true, "false" or "no" or "0" => false, _ => null };
                if (answer is null) return Refuse(T($"«{text}» بله یا خیر نیست (true یا false).", $"'{text}' is not yes or no (true or false)."));
                node = JsonValue.Create(answer.Value);
                break;
            case DefinitionValueTypes.Empty:
                return RemoveAsync(reference, pointer, actor);
            default:
                return Refuse(T("نوع باید متن، عدد، بله/خیر یا خالی باشد.", "The type is text, number, yes-no or empty."));
        }
        return EditAsync(reference, actor, "Designer: set " + pointer, root => Put(root, pointer, _ => node));
    }

    public Task<(bool Success, string? Error)> SetTextAsync(string reference, string pointer, string textEn, string textFa, string actor)
    {
        if (Clean(textEn) is null || Clean(textFa) is null)
            return Refuse(T("متن باید هم انگلیسی و هم فارسی داشته باشد.", "A text needs both English and Persian."));
        return EditAsync(reference, actor, "Designer: text " + pointer, root => Put(root, pointer, before =>
        {
            var text = before is JsonObject there && DefinitionValueTypes.IsTexts(there) ? (JsonObject)there.DeepClone() : [];   // its other languages stay
            (text["en"], text["fa"]) = (textEn.Trim(), textFa.Trim());
            return text;
        }));
    }

    public async Task<OperationAnswer> SavePartAsync(string reference, string pointer, string valuesJson, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (false, ServedDefinitions.Missing(reference));
        var posted = JsonSerializer.Deserialize<Dictionary<string, string?>>(valuesJson) ?? [];
        OperationAnswer? refused = null;
        OperationAnswer saved = await EditAsync(reference, actor, "Designer: part " + pointer, root =>
        {
            var (kind, stored) = (served.Summary.Kind, served.Held is null);
            DefinitionParts.Grow(kind, root, pointer, stored);
            refused = DefinitionParts.Write(root, pointer, posted, DefinitionParts.ShortOf(kind, root, pointer, stored));
            return refused?.Error;
        });
        return refused ?? saved;
    }

    /// <summary>Takes a property or an item of a list out of the draft.</summary>
    private Task<(bool Success, string? Error)> RemoveAsync(string reference, string pointer, string actor)
        => EditAsync(reference, actor, "Designer: remove " + pointer, root =>
        {
            var name = JsonPointer.Segments(pointer).LastOrDefault() ?? "";
            switch (JsonPointer.Resolve(root, JsonPointer.Parent(pointer)))
            {
                case JsonObject o when o.Remove(name): return null;
                case JsonArray list when int.TryParse(name, out var at) && at >= 0 && at < list.Count: list.RemoveAt(at); return null;
                default: return T($"در «{pointer}» چیزی برای حذف نیست.", $"Nothing at '{pointer}' to remove.");
            }
        });

    /// <summary>Writes a value at a place that may be new: the objects on the way to it are made, the items of a list are not.</summary>
    private static string? Put(JsonObject root, string pointer, Func<JsonNode?, JsonNode?> value)
    {
        if (pointer is not ['/', _, ..])
            return T("نشانی با / شروع می‌شود (مانند /fields/0/label).", "A pointer starts with '/' (for example /fields/0/label).");
        var names = pointer.Split('/').Skip(1).Select(JsonPointer.Unescape).ToList();
        JsonNode? node = root;
        foreach (var name in names.SkipLast(1))
        {
            if (node is JsonObject o && o[name] is null) o[name] = new JsonObject();
            node = JsonPointer.Resolve(node, "/" + JsonPointer.Escape(name));
        }
        switch (node)
        {
            case JsonObject o: o[names[^1]] = value(o[names[^1]]); return null;
            case JsonArray list when int.TryParse(names[^1], out var at) && at >= 0 && at < list.Count: list[at] = value(list[at]); return null;
            default:
                return T($"نشانی «{pointer}» به جایی که بتوان مقدار داد اشاره نمی‌کند.", $"The pointer '{pointer}' does not point at a place that can be set.");
        }
    }
}
