using System.Text.Json.Nodes;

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
    private static void Derive(RecordType target, JsonObject rule, Dictionary<string, object?> mapped, IReadOnlyDictionary<string, IReadOnlyList<ChildRow>> groups, List<string> written,
        List<Message> messages, string? userName, string sheet)
    {
        if (RecordFields.Of(target, EntityJson.Str(rule["field"])) is not { } field) return;
        if (EntityJson.Str(rule["ifGroup"]) is { } onlyWith && (groups.GetValueOrDefault(onlyWith)?.Count ?? 0) == 0) return;   // the rule applies only to a row that has child rows
        // SCRUM-1250 (wave 2, MDR): conditions of any rule: the sheet name holds a word, another field has a value, this field has none yet
        if (rule["whenSheet"] is JsonObject whenSheet && !EntityJson.Names(whenSheet["contains"]).Any(w => w.Length > 0 && sheet.Contains(w, StringComparison.OrdinalIgnoreCase))) return;
        if (EntityJson.Str(rule["whenField"]) is { } whenField && Blank(mapped.GetValueOrDefault(whenField))) return;
        if (On(rule["whenBlank"]) && !Blank(mapped.GetValueOrDefault(field.Name))) return;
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
        else if (rule["fromSheet"] is JsonObject fromSheet)   // the sheet name, or what follows a word in it
        {
            var after = EntityJson.Str(fromSheet["after"]);
            var at = after is null ? -1 : sheet.IndexOf(after, StringComparison.OrdinalIgnoreCase);
            value = (at >= 0 ? sheet[(at + after!.Length)..] : sheet).Trim();
        }
        else if (!Worked(rule, name => mapped.GetValueOrDefault(name), out value)) return;
        if (Blank(value) && On(rule["keep"])) return;   // keep leaves the field as it is when the rule gives nothing

        var converted = Blank(value) ? null : RecordValues.Convert(field, EntityJson.Show(value), userName);
        if (converted is EntityJson.NotConvertible)
            messages.Say(field.Name, "invalid", Levels.Error, $"{field.Name}: the derived value does not fit.", $"{field.Name}: مقدار محاسبه‌شده معتبر نیست.");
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
        if (On(rule["whenBlank"]) && !Blank(bag.GetValueOrDefault(field))) return;
        object? Of(string name) => bag.GetValueOrDefault(name);
        object? value;
        if (rule["join"] is JsonArray parts && rule["cases"] is not JsonObject)
            value = string.Join(EntityJson.Str(rule["separator"]) ?? " ", parts.Select(x => StagedImportTemplates.Text(EntityJson.Str(x) ?? "", Of)).Where(t => !string.IsNullOrEmpty(t)));
        else if (!Worked(rule, Of, out value)) return;
        if (!Blank(value)) bag[field] = value is DateTime ? EntityJson.Show(value) : value;
        else if (!On(rule["keep"])) bag.Remove(field);
    }

    /// <summary>The value of a rule of the three kinds that a row and a child share (<c>cases</c>, <c>copy</c>, <c>set</c>) over the texts <paramref name="of"/>; false for another kind.</summary>
    private static bool Worked(JsonObject rule, Func<string, object?> of, out object? value)
    {
        value = null;
        if (rule["cases"] is JsonObject cases)
        {
            var source = EntityJson.Show(of(EntityJson.Str(rule["from"]) ?? ""));
            value = Blank(source) ? EntityJson.Str(rule["blank"])
                : cases.Where(c => string.Equals(c.Key, source, StringComparison.OrdinalIgnoreCase)).Select(c => EntityJson.Str(c.Value)).DefaultIfEmpty(EntityJson.Str(rule["else"])).First();
        }
        else if (EntityJson.Str(rule["copy"]) is { } copy) value = of(copy);
        else if (EntityJson.Str(rule["set"]) is { } set) value = StagedImportTemplates.Expand(set, of);
        else return false;
        return true;
    }

    private static int CompareValues(object? a, object? b)
        => a is IComparable ca && b is not null && a.GetType() == b.GetType() ? ca.CompareTo(b) : string.CompareOrdinal(EntityJson.Show(a), EntityJson.Show(b));
}
