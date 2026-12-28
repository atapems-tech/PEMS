using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>The designer operations (SCRUM-439, 604, 606, 607, 608); see <see cref="IDefinitionDesigner"/>. Edits are made on the open draft; nothing is
/// published here.</summary>
public sealed partial class DefinitionDesigner(IDefinitionService definitions, IDefinitionWorkbench workbench) : IDefinitionDesigner
{
    public Task<(bool Success, string? Error)> SetValueAsync(string reference, string pointer, string valueJson, string actor)
        => EditAsync(reference, actor, "Designer: set " + pointer, root =>
        {
            var value = ParseJson(valueJson, out var error);
            if (error != null) return error;
            var (parent, last) = Locate(root, pointer, createMissing: true, out var locateError);
            if (locateError != null) return locateError;
            switch (parent)
            {
                case JsonObject o: o[last!] = value; return null;
                case JsonArray a when int.TryParse(last, out var i) && i >= 0 && i < a.Count: a[i] = value; return null;
                default: return
                    T($"نشانی «{pointer}» به جایی که بتوان مقدار داد اشاره نمی‌کند.", $"The pointer '{pointer}' does not point at a place that can be set.");
            }
        });

    private Task<(bool Success, string? Error)> AddItemAsync(string reference, string arrayPointer, string itemJson, string actor)
        => EditAsync(reference, actor, "Designer: add to " + arrayPointer, root =>
        {
            var item = ParseJson(itemJson, out var error);
            if (error != null) return error;
            var array = EnsureArray(root, arrayPointer, out var arrayError);
            if (arrayError != null) return arrayError;
            array!.Add(item);
            return null;
        });

    private Task<(bool Success, string? Error)> RemoveItemAsync(string reference, string pointer, string actor)
        => EditAsync(reference, actor, "Designer: remove " + pointer, root =>
        {
            var (parent, last) = Locate(root, pointer, createMissing: false, out var error);
            if (error != null) return error;
            switch (parent)
            {
                case JsonObject o when o.ContainsKey(last!): o.Remove(last!); return null;
                case JsonArray a when int.TryParse(last, out var i) && i >= 0 && i < a.Count: a.RemoveAt(i); return null;
                default: return T($"در «{pointer}» چیزی برای حذف نیست.", $"Nothing at '{pointer}' to remove.");
            }
        });

    private Task<(bool Success, string? Error)> MoveItemAsync(string reference, string arrayPointer, int from, int to, string actor)
        => EditAsync(reference, actor, $"Designer: move {from} to {to} in {arrayPointer}", root =>
        {
            var array = EnsureArray(root, arrayPointer, out var error, createMissing: false);
            if (error != null) return error;
            if (from < 0 || from >= array!.Count || to < 0 || to >= array.Count)
                return T("جایگاه‌ها بیرون از فهرست است.", "The positions are outside the list.");
            var node = array[from];
            array.RemoveAt(from);
            array.Insert(to, node);
            return null;
        });

    public Task<(bool Success, string? Error)> RemoveRowAsync(string rowId, string actor)
    {
        var (reference, pointer, index, error) = SplitRow(rowId);
        return error != null ? Task.FromResult((false, (string?)error)) : RemoveItemAsync(reference, JsonPointer.Append(pointer, index), actor);
    }

    public Task<(bool Success, string? Error)> MoveRowAsync(string rowId, string direction, string actor)
    {
        var (reference, pointer, index, error) = SplitRow(rowId);
        if (error != null) return Task.FromResult((false, (string?)error));
        if (!int.TryParse(index, out var from))
            return Task.FromResult((false, (string?)T("فقط ردیف‌های یک فهرست را می‌توان جابه‌جا کرد.", "Only rows of a list can be moved.")));
        var to = string.Equals(direction, "up", StringComparison.OrdinalIgnoreCase) ? from - 1 : from + 1;
        return MoveItemAsync(reference, pointer, from, to, actor);
    }

    private static (string Reference, string Pointer, string Index, string? Error) SplitRow(string rowId)
    {
        var parts = (rowId ?? "").Split('|', 3);
        return parts.Length == 3 && parts[1].StartsWith('/') ? (parts[0], parts[1], parts[2], null)
            : ("", "", "", T("این ردیف از فهرست‌های طراح نیست.", "The row is not one of a designer list."));
    }

    public Task<(bool Success, string? Error)> AddFormFieldAsync(string reference, string name, string kind, string titleEn, string titleFa,
        string required, string actor)
    {
        var field = new JsonObject
        {
            ["name"] = name.Trim(), ["kind"] = string.IsNullOrWhiteSpace(kind) ? "text" : kind.Trim(),
            ["label"] = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() }
        };
        if (bool.TryParse(required, out var r) && r) field["required"] = true;
        return AddItemAsync(reference, "/fields", field.ToJsonString(), actor);
    }

    public Task<(bool Success, string? Error)> AddPageInstanceAsync(string reference, string region, string id, string component,
        string? optionsJson, string actor)
    {
        var options = string.IsNullOrWhiteSpace(optionsJson) ? "{}" : optionsJson;
        var instance = new JsonObject { ["id"] = id.Trim(), ["component"] = component.Trim() };
        var parsed = ParseJson(options, out var error);
        if (error != null) return Task.FromResult((false, (string?)error));
        instance["options"] = parsed;
        PEMS.UI.Abstractions.ComponentSettings.Split(instance);   // SCRUM-1217: a rendered component is name + settings + inputs
        return AddItemAsync(reference, "/regions/" + Escape(region.Trim()), instance.ToJsonString(), actor);
    }

    public Task<(bool Success, string? Error)> AddMenuItemAsync(string reference, string itemKey, string? parent, string titleEn, string titleFa,
        string page, int order, string actor)
    {
        var item = new JsonObject
        {
            ["key"] = itemKey.Trim(), ["kind"] = "link", ["order"] = order, ["page"] = page.Trim(),
            ["title"] = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() }
        };
        if (!string.IsNullOrWhiteSpace(parent)) item["parent"] = parent.Trim();
        return AddItemAsync(reference, "/items", item.ToJsonString(), actor);
    }

    public async Task<(bool Success, string? Error)> CreateActionAsync(string key, string? appKey, string model, string action, string? argsJson,
        string successEn, string successFa, string? redirect, string actor)
    {
        var args = ParseJson(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson, out var error);
        if (error != null || args is not JsonObject)
            return (false, error ??
                T("آرگومان‌ها یک شیء JSON از منبع‌های ", "The arguments are a JSON object of ")
                    + T("field:name، literal:text یا context:name است.", "field:name, literal:text or context:name sources."));
        var payload = new JsonObject
        {
            ["kind"] = "handler", ["handler"] = "operation.invoke",
            ["parameters"] = new JsonObject { ["model"] = model.Trim(), ["action"] = action.Trim(), ["args"] = args },
            ["success"] = new JsonObject { ["en"] = successEn.Trim(), ["fa"] = successFa.Trim() }
        };
        if (!string.IsNullOrWhiteSpace(redirect)) payload["redirect"] = redirect.Trim();
        return await workbench.CreateAsync("action", key.Trim(), appKey, $"{model} {action}", $"{model} {action}", payload.ToJsonString(),
            "Designer: action", actor);
    }

    // ------------------------------------------------------------------ typed editors

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public Task<(bool Success, string? Error)> MoveMenuItemAsync(string reference, string itemKey, string? parent, int order, string actor)
        => EditAsync(reference, actor, "Designer: move menu item " + itemKey, root =>
        {
            if (root["items"] is not JsonArray items) return T("منو هیچ موردی ندارد.", "The menu has no items.");
            var item = items.OfType<JsonObject>().FirstOrDefault(i => string.Equals((string?)i["key"], itemKey?.Trim(), StringComparison.Ordinal));
            if (item is null) return T($"منو مورد «{itemKey}» را ندارد.", $"The menu has no item '{itemKey}'.");
            var newParent = Clean(parent);
            if (newParent is not null)
            {
                if (string.Equals(newParent, itemKey.Trim(), StringComparison.Ordinal))
                    return T("یک مورد نمی‌تواند بالاسر خودش باشد.", "An item cannot be its own parent.");
                var target = items.OfType<JsonObject>().FirstOrDefault(i => string.Equals((string?)i["key"], newParent, StringComparison.Ordinal));
                if (target is null) return T($"منو مورد «{newParent}» را ندارد تا زیر آن برود.", $"The menu has no item '{newParent}' to move under.");
                // the new parent may not be a descendant of the item (a loop)
                for (var cursor = target; cursor is not null;)
                {
                    var up = (string?)cursor["parent"];
                    if (string.Equals(up, itemKey.Trim(), StringComparison.Ordinal))
                        return T("یک مورد نمی‌تواند زیر زیرمجموعه‌ی خودش برود.", "An item cannot be moved under its own descendant.");
                    cursor = up is null ? null : items.OfType<JsonObject>().FirstOrDefault(i => string.Equals((string?)i["key"], up, StringComparison.Ordinal));
                }
                item["parent"] = newParent;
            }
            else item.Remove("parent");
            item["order"] = order;
            return null;
        });

    // ------------------------------------------------------------------ SCRUM-809: component instances by id

    private static (JsonArray? List, JsonObject? Instance) FindInstance(JsonNode root, string instanceId)
    {
        if (root["regions"] is not JsonObject regions) return (null, null);
        foreach (var (_, node) in regions)
            if (node is JsonArray list)
                foreach (var instance in list.OfType<JsonObject>())
                    if (string.Equals((string?)instance["id"], instanceId?.Trim(), StringComparison.Ordinal)) return (list, instance);
        return (null, null);
    }

    public Task<(bool Success, string? Error)> SetInstanceOptionAsync(string reference, string instanceId, string option, string? valueJson, string actor)
        => EditAsync(reference, actor, $"Designer: option {option} of {instanceId}", root =>
        {
            var (_, instance) = FindInstance(root, instanceId);
            if (instance is null) return T($"صفحه مؤلفه‌ای با شناسه‌ی «{instanceId}» ندارد.", $"The page has no component with the id '{instanceId}'.");
            if (string.IsNullOrWhiteSpace(option) || option.Contains('/'))
                return T("گزینه باید نام یکی از گزینه‌های مؤلفه باشد.", "The option is the name of one option of the component.");
            // SCRUM-1217: the option goes into its group, settings or inputs; an empty group is left out
            var component = instance["component"] is JsonValue cv && cv.TryGetValue<string>(out var c) ? c : "";
            var group = !component.StartsWith(PEMS.UI.Abstractions.ComponentSettings.DefinitionRefPrefix, StringComparison.Ordinal)
                && PEMS.UI.Abstractions.ComponentSettings.IsSetting(component, option.Trim())
                ? PEMS.UI.Abstractions.ComponentSettings.SettingsKey : PEMS.UI.Abstractions.ComponentSettings.InputsKey;
            if (instance[group] is not JsonObject values) { values = new JsonObject(); instance[group] = values; }
            if (string.IsNullOrWhiteSpace(valueJson)) values.Remove(option.Trim());
            else
            {
                var value = ParseJson(valueJson, out var error);
                if (error != null) return
                    T("مقدار باید JSON باشد: ", "The value is JSON: ")
                        + T("متن در گیومه، عدد، true یا false، یا یک شیء.", "text in quotes, a number, true or false, or an object.");
                values[option.Trim()] = value;
            }
            if (values.Count == 0) instance.Remove(group);
            return null;
        });

    public Task<(bool Success, string? Error)> MoveInstanceAsync(string reference, string instanceId, string region, int position, string actor)
        => EditAsync(reference, actor, $"Designer: move {instanceId} to {region}", root =>
        {
            var (list, instance) = FindInstance(root, instanceId);
            if (list is null || instance is null)
                return T($"صفحه مؤلفه‌ای با شناسه‌ی «{instanceId}» ندارد.", $"The page has no component with the id '{instanceId}'.");
            if (string.IsNullOrWhiteSpace(region)) return T("بگویید مؤلفه به کدام ناحیه برود.", "Say which region to move the component to.");
            if (root["regions"] is not JsonObject regions) return T("صفحه ناحیه‌ای ندارد.", "The page has no regions.");
            var target = regions[region.Trim()] as JsonArray;
            if (target is null) { target = new JsonArray(); regions[region.Trim()] = target; }
            list.Remove(instance);
            target.Insert(Math.Clamp(position, 0, target.Count), instance);
            return null;
        });

    // ---- SCRUM-1201: the generic definition editor

    public async Task<List<DefinitionValueRow>> ValueAsync(string reference, string pointer)
    {
        var at = string.IsNullOrWhiteSpace(pointer) ? "/" : pointer.Trim();
        // SCRUM-767: the document EditAsync changes, so the form opens with the value it will replace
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
                if (!decimal.TryParse(text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number))
                    return Task.FromResult((false, (string?)$"'{text}' is not a number (use digits and a dot)."));
                node = number == decimal.Truncate(number) && number >= long.MinValue && number <= long.MaxValue ? JsonValue.Create((long)number)
                    : JsonValue.Create(number);
                break;
            case DefinitionValueTypes.YesNo:
                var answer = text.Trim().ToLowerInvariant() switch { "true" or "yes" or "1" => (bool?)true, "false" or "no" or "0" => false, _ => null };
                if (answer is null) return Task.FromResult((false,
                    (string?)T($"«{text}» بله یا خیر نیست (true یا false).", $"'{text}' is not yes or no (true or false).")));
                node = JsonValue.Create(answer.Value);
                break;
            case DefinitionValueTypes.Empty:
                return RemoveItemAsync(reference, pointer, actor);
            default:
                return Task.FromResult((false, (string?)T("نوع باید متن، عدد، بله/خیر یا خالی باشد.", "The type is text, number, yes-no or empty.")));
        }
        return SetValueAsync(reference, pointer, node!.ToJsonString(), actor);
    }

    public Task<(bool Success, string? Error)> SetTextAsync(string reference, string pointer, string textEn, string textFa, string actor)
    {
        if (string.IsNullOrWhiteSpace(textEn) || string.IsNullOrWhiteSpace(textFa))
            return Task.FromResult((false, (string?)T("متن باید هم انگلیسی و هم فارسی داشته باشد.", "A text needs both English and Persian.")));
        return EditAsync(reference, actor, "Designer: text " + pointer, root =>
        {
            var (parent, last) = Locate(root, pointer, createMissing: true, out var error);
            if (error != null) return error;
            var current = parent switch
            {
                JsonObject o => o[last!],
                JsonArray a when int.TryParse(last, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null
            };
            var text = current is JsonObject existing && DefinitionValueTypes.IsTexts(existing) ? existing : new JsonObject();
            text["en"] = textEn.Trim();
            text["fa"] = textFa.Trim();
            if (ReferenceEquals(text, current)) return null;
            switch (parent)
            {
                case JsonObject o: o[last!] = text; return null;
                case JsonArray a when int.TryParse(last, out var i) && i >= 0 && i < a.Count: a[i] = text; return null;
                default: return
                    T($"نشانی «{pointer}» به جایی که بتوان مقدار داد اشاره نمی‌کند.", $"The pointer '{pointer}' does not point at a place that can be set.");
            }
        });
    }

    // ------------------------------------------------------------------ the draft edit

    // SCRUM-1315: an old key held by a stored container (model, flow, screen, module) is edited in its container, at its place there
    private Task<(bool Success, string? Error)> EditAsync(string reference, string actor, string summary, Func<JsonNode, string?> change)
        => ServedDefinitions.EditAsync(definitions, reference, actor, summary, (root, _) => change(root));

    // ------------------------------------------------------------------ JSON Pointer helpers

    private static string Escape(string segment) => segment.Replace("~", "~0").Replace("/", "~1");
    private static string Unescape(string segment) => segment.Replace("~1", "/").Replace("~0", "~");

    private static string NothingAt(string pointer) => T($"در «{pointer}» چیزی نیست.", $"Nothing at '{pointer}'.");

    private static JsonNode? ParseJson(string json, out string? error)
    {
        error = null;
        try { return JsonNode.Parse(json); }
        catch (JsonException) { error = T("مقدار JSON معتبری نیست.", "The value is not valid JSON."); return null; }
    }

    /// <summary>The container that holds the last segment of a pointer, and that segment. With <paramref name="createMissing"/> missing objects on the way
    /// are created.</summary>
    private static (JsonNode? Parent, string? Last) Locate(JsonNode root, string pointer, bool createMissing, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(pointer) || pointer[0] != '/')
        {
            error = T("نشانی با / شروع می‌شود (مانند /fields/0/label).", "A pointer starts with '/' (for example /fields/0/label).");
            return (null, null);
        }
        var segments = pointer[1..].Split('/').Select(Unescape).ToArray();
        var node = root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var next = node switch
            {
                JsonObject o => o[segments[i]],
                JsonArray a when int.TryParse(segments[i], out var idx) && idx >= 0 && idx < a.Count => a[idx],
                _ => null
            };
            if (next is null)
            {
                if (!createMissing || node is not JsonObject obj)
                {
                    error = NothingAt("/" + string.Join('/', segments.Take(i + 1).Select(Escape)));
                    return (null, null);
                }
                next = new JsonObject();
                obj[segments[i]] = next;
            }
            node = next;
        }
        return (node, segments[^1]);
    }

    private static JsonArray? EnsureArray(JsonNode root, string pointer, out string? error, bool createMissing = true)
    {
        var (parent, last) = Locate(root, pointer, createMissing, out error);
        if (error != null) return null;
        JsonNode? target = parent switch
        {
            JsonObject o => o[last!],
            JsonArray a when int.TryParse(last, out var i) && i >= 0 && i < a.Count => a[i],
            _ => null
        };
        if (target is JsonArray existing) return existing;
        if (target is null && createMissing && parent is JsonObject po)
        {
            var created = new JsonArray();
            po[last!] = created;
            return created;
        }
        error = $"'{pointer}' is not a list.";
        return null;
    }
}
