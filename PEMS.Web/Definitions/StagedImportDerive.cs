using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The <c>derive</c> rules of an import profile: fields of a row, or of a child, worked out from other texts.</summary>
public static partial class StagedImportClassifier
{
    /// <summary>
    /// SCRUM-1250 (wave 2, E1-a): one <c>derive</c> rule: a field of the row worked out from its child rows or from another field of the row. <c>{ field, group, from, pick: latest | last-filled, order, keep }</c>
    /// takes the field <c>from</c> of the last child by <c>order</c> (latest) or of the last child that has a value (last-filled); <c>keep</c> leaves the field as it is when there is none.
    /// <c>ifGroup</c> (any rule) applies the rule only to a row that has child rows in that group.
    /// <c>{ field, from, cases: { text: result }, blank, else }</c> maps another field's text; <c>{ field, copy }</c> copies another field. The result is converted as the field's text would be.
    /// </summary>
    private static void Derive(RecordType target, JsonObject rule, Dictionary<string, object?> mapped, IReadOnlyDictionary<string, IReadOnlyList<ChildRow>> groups, List<string> written, List<Message> messages, string? userName, string sheet)
    {
        if (RecordFields.Of(target, EntityJson.Str(rule["field"])) is not { } field) return;
        if (EntityJson.Str(rule["ifGroup"]) is { } onlyWith && (groups.GetValueOrDefault(onlyWith)?.Count ?? 0) == 0) return;   // the rule applies only to a row that has child rows
        // SCRUM-1250 (wave 2, MDR): conditions of any rule: the sheet name holds a word, another field has a value, this field has none yet
        if (rule["whenSheet"] is JsonObject whenSheet && !EntityJson.Names(whenSheet["contains"]).Any(w => w.Length > 0 && sheet.Contains(w, StringComparison.OrdinalIgnoreCase))) return;
        if (EntityJson.Str(rule["whenField"]) is { } whenField && Blank(mapped.GetValueOrDefault(whenField))) return;
        if (rule["whenBlank"] is JsonValue wb && wb.TryGetValue<bool>(out var onlyBlank) && onlyBlank && !Blank(mapped.GetValueOrDefault(field.Name))) return;
        var keep = rule["keep"] is JsonValue kv && kv.TryGetValue<bool>(out var kept) && kept;   // leaves the field as it is when the rule gives nothing
        object? value;
        if (EntityJson.Str(rule["group"]) is { } groupName)
        {
            var from = EntityJson.Str(rule["from"]) ?? "";
            var children = (groups.GetValueOrDefault(groupName) ?? []).ToList();
            if (EntityJson.Str(rule["order"]) is { } order) children = children.OrderBy(c => c.Values.GetValueOrDefault(order), Comparer<object?>.Create(CompareValues)).ToList();
            value = EntityJson.Str(rule["pick"]) == "last-filled"
                ? children.Select(c => c.Values.GetValueOrDefault(from)).LastOrDefault(v => !Blank(v))
                : children.LastOrDefault()?.Values.GetValueOrDefault(from);
        }
        else if (rule["cases"] is JsonObject cases)
        {
            var source = EntityJson.Show(mapped.GetValueOrDefault(EntityJson.Str(rule["from"]) ?? ""));
            value = Blank(source) ? EntityJson.Str(rule["blank"]) : EntityJson.Str(rule["else"]);
            if (!Blank(source))
                foreach (var (key, result) in cases)
                    if (string.Equals(key, source, StringComparison.OrdinalIgnoreCase)) { value = EntityJson.Str(result); break; }
        }
        else if (EntityJson.Str(rule["copy"]) is { } copy) value = mapped.GetValueOrDefault(copy);
        else if (rule["fromSheet"] is JsonObject fromSheet)   // the sheet name, or what follows a word in it
        {
            var after = EntityJson.Str(fromSheet["after"]);
            var at = after is null ? -1 : sheet.IndexOf(after, StringComparison.OrdinalIgnoreCase);
            value = (at >= 0 ? sheet[(at + after!.Length)..] : sheet).Trim();
        }
        else if (EntityJson.Str(rule["set"]) is { } set) value = StagedImportTemplates.Expand(set, name => mapped.GetValueOrDefault(name));
        else return;
        if (Blank(value) && keep) return;
        if (Blank(value)) value = null;
        if (value is DateTime time) value = time.ToString("s", CultureInfo.InvariantCulture);

        var converted = value is null ? null : RecordValues.Convert(field, EntityJson.Show(value), userName);
        if (converted is EntityJson.NotConvertible)
            messages.Add(new(field.Name, "invalid", Levels.Error, TranslatableText.Of(("en", $"{field.Name}: the derived value does not fit."), ("fa", $"{field.Name}: مقدار محاسبه‌شده معتبر نیست."))));
        else
        {
            mapped[field.Name] = converted;
            if (!written.Contains(field.Name)) written.Add(field.Name);
        }
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, MDR): one rule of a group without a record type, over the texts of its block: <c>{ field, from, cases, else, blank }</c> maps a text, <c>{ field, join: [templates], separator }</c> joins the
    /// parts that have something to say, <c>{ field, copy }</c> copies, <c>{ field, set }</c> sets a template (<c>{now}</c>); <c>whenBlank</c> applies the rule only to a field with no value, <c>keep</c> leaves it when the rule gives nothing.
    /// </summary>
    private static void ChildDerive(JsonObject rule, Dictionary<string, object?> bag)
    {
        if (EntityJson.Str(rule["field"]) is not { } field) return;
        if (rule["whenBlank"] is JsonValue wb && wb.TryGetValue<bool>(out var onlyBlank) && onlyBlank && !Blank(bag.GetValueOrDefault(field))) return;
        object? Of(string name) => bag.GetValueOrDefault(name);
        object? value;
        if (rule["cases"] is JsonObject cases)
        {
            var source = EntityJson.Show(Of(EntityJson.Str(rule["from"]) ?? ""));
            value = Blank(source) ? EntityJson.Str(rule["blank"]) : EntityJson.Str(rule["else"]);
            if (!Blank(source))
                foreach (var (key, result) in cases)
                    if (string.Equals(key, source, StringComparison.OrdinalIgnoreCase)) { value = EntityJson.Str(result); break; }
        }
        else if (rule["join"] is JsonArray parts)
        {
            var joined = string.Join(EntityJson.Str(rule["separator"]) ?? " ", parts.Select(x => StagedImportTemplates.Text(EntityJson.Str(x) ?? "", Of)).Where(t => !string.IsNullOrEmpty(t)));
            value = joined.Length == 0 ? null : joined;
        }
        else if (EntityJson.Str(rule["copy"]) is { } copy) value = Of(copy);
        else if (EntityJson.Str(rule["set"]) is { } set) value = StagedImportTemplates.Expand(set, Of);
        else return;
        if (value is DateTime time) value = time.ToString("s", CultureInfo.InvariantCulture);
        if (Blank(value))
        {
            if (!(rule["keep"] is JsonValue kv && kv.TryGetValue<bool>(out var kept) && kept)) bag.Remove(field);
            return;
        }
        bag[field] = value;
    }

    private static int CompareValues(object? a, object? b)
        => a is IComparable ca && b is not null && a.GetType() == b.GetType() ? ca.CompareTo(b) : string.CompareOrdinal(EntityJson.Show(a), EntityJson.Show(b));
}
