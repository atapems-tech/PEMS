using System.Reflection;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

public static partial class ModelAdoptions
{
    /// <summary>
    /// The definition check of <c>adopt</c> (<paramref name="fieldTypes"/>: slug to type of the model's fields): an entity of <paramref name="catalog"/>, each field mapped to a scalar
    /// property whose CLR type fits, the system columns among <see cref="SystemSlugs"/> (is-active and created-at always; all of them when writable), no <c>legacy</c> and no
    /// <c>indexes</c> (the table is not the model's), and no write of an entity the catalog writes.
    /// </summary>
    public static void Validate(JsonObject root, IReadOnlyDictionary<string, string?> fieldTypes, EntityCatalog catalog, List<DefinitionFieldError> errors,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? referenceTargets = null)
    {
        if (root["adopt"] is not { } node) return;
        if (node is not JsonObject adopt) { errors.Add(new(At, "wrong-type", "Def_Err_Type", Both("adopt is { entity, columns, system, write }.", "adopt به شکل { entity, columns, system, write } است."))); return; }
        new AdoptionCheck(root, adopt, catalog, errors).Run(fieldTypes, referenceTargets);
    }

    private const string At = "/adopt";

    private static string Both(string en, string fa) => en + " | " + fa;

    private static bool IsName(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    /// <summary>One run of the check: the place the adoption names (a catalog entity, or a table by its name), then each kind of column map held to it.</summary>
    private sealed class AdoptionCheck(JsonObject root, JsonObject adopt, EntityCatalog catalog, List<DefinitionFieldError> errors)
    {
        // SCRUM-1250 (wave 2f): a table named by the definition has no CLR entity: names are checked as identifiers, the field types are the model's own
        private readonly AdoptedStore? _store = AdoptedStore.Parse(adopt["table"]);
        private readonly bool _tableOnly = adopt["table"] is not null;
        private readonly EntityRegistration? _entity = adopt["table"] is null ? catalog.Get(EntityJson.Str(adopt["entity"])) : null;

        private string Label => _entity?.Name ?? EntityJson.Str(adopt["entity"]) ?? _store?.Name ?? "";

        public void Run(IReadOnlyDictionary<string, string?> fieldTypes, IReadOnlyDictionary<string, IReadOnlyList<string>>? referenceTargets)
        {
            foreach (var p in adopt) if (!CatalogInputs.Of("model.adopt").Contains(p.Key)) errors.Add(new($"{At}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of adopt."));
            if (root["legacy"] is not null) errors.Add(new("/legacy", "not-applicable", "Def_Err_Type", Both("An adopted model takes no legacy record type: its table is the entity's.", "مدلِ پذیرفته‌شده legacy ندارد: جدول آن جدولِ موجودیت است.")));
            if (root["indexes"] is not null) errors.Add(new("/indexes", "not-applicable", "Def_Err_Type", Both("An adopted model declares no indexes: its table is the entity's.", "مدلِ پذیرفته‌شده ایندکس تعریف نمی‌کند: جدول آن جدولِ موجودیت است.")));
            if (!IsPlace()) return;
            var columns = adopt["columns"] as JsonObject ?? [];
            // SCRUM-1250 (P1): base names the catalog entity that is the mapped base type of the adopted one (its base table holds part of the columns)
            if (!_tableOnly && adopt["base"] is { } baseNode && (catalog.Get(EntityJson.Str(baseNode)) is not { } baseEntity || baseEntity.ClrType == _entity!.ClrType || !baseEntity.ClrType.IsAssignableFrom(_entity.ClrType)))
                errors.Add(new($"{At}/base", "unknown-entity", "Def_Err_UnknownEntity", Both($"base is the catalog entity {Label} inherits from (its base table).", $"base موجودیتِ کاتالوگ است که {entity!.Name} از آن ارث می‌برد (جدولِ پایه‌ی آن).")));
            foreach (var (slug, type) in fieldTypes.Where(f => columns.ContainsKey(f.Key)))   // SCRUM-1418: a field without an entry has a column of its own
                Column(slug, type, columns[slug], referenceTargets?.GetValueOrDefault(slug) ?? []);
            foreach (var (slug, _) in columns) if (!fieldTypes.ContainsKey(slug)) errors.Add(new($"{At}/columns/{slug}", "unknown-field", "Def_Err_UnknownField", Both($"'{slug}' is not a field of the model.", $"«{slug}» فیلدِ مدل نیست.")));
            SystemColumns();
        }

        // whether the adoption names a table or an entity the columns can be held to
        private bool IsPlace()
        {
            if (!_tableOnly)
            {
                if (_entity is null) errors.Add(new($"{At}/entity", "unknown-entity", "Def_Err_UnknownEntity", Both($"entity is one of the catalog: {string.Join(", ", catalog.Names)}.", "entity یکی از موجودیت‌های کاتالوگ است.")));
                return _entity is not null;
            }
            if (_store is null || !AdoptedStore.IsIdentifier(_store.Name) || !AdoptedStore.IsIdentifier(_store.Key) || !AdoptedStore.IsIdentifier(_store.Schema)
                || (_store.Base is { } sb && (!AdoptedStore.IsIdentifier(sb.Name) || !AdoptedStore.IsIdentifier(sb.Key) || !AdoptedStore.IsIdentifier(sb.Schema) || sb.Columns.Any(c => !AdoptedStore.IsIdentifier(c)))))
            {
                errors.Add(new($"{At}/table", "wrong-type", "Def_Err_Type", Both("table is { name, key, schema (optional), base (optional: { name, key, schema, columns }) } with plain identifiers.", "table به شکل { name, key, schema, base } با شناسه‌های ساده است.")));
                return false;
            }
            if (adopt["base"] is not null) errors.Add(new($"{At}/base", "not-allowed", "Def_Err_Type", Both("A table-only adoption names its base table inside table.base.", "پذیرشِ فقط‌جدول جدولِ پایه را در table.base می‌آورد.")));
            return true;
        }

        private PropertyInfo? Property(string name) => _entity?.ClrType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);

        // the column or property a map names: a CLR property of the right type for an entity, a plain identifier for a table (its type is the field's)
        private bool Named(string? name, Func<Type, bool> fits) => _tableOnly ? AdoptedStore.IsIdentifier(name) : name is not null && Property(name) is { } pr && IsScalar(pr.PropertyType) && fits(pr.PropertyType);

        private void Column(string slug, string? type, JsonNode? map, IReadOnlyList<string> targets)
        {
            if (type == ModelReferences.Type && map is JsonObject twoColumns) { Reference(slug, twoColumns, targets); return; }
            if (map is JsonObject sideMap && sideMap["child"] is not null) { SideRow(slug, type, sideMap); return; }   // SCRUM-1250 (P3)
            if (map is JsonObject linkMap && linkMap["links"] is not null) { LinkList(slug, type, linkMap); return; }   // SCRUM-1250 (P4)
            if (map is JsonObject storedMap) { StoredValues(slug, type, storedMap); return; }
            if (EntityJson.Str(map) is not { } propertyName) { errors.Add(new($"{At}/columns/{slug}", "required", "Def_Err_Required", Both($"The field '{slug}' is mapped to a property of {Label}.", $"فیلد «{slug}» به ویژگی‌ای از {Label} نگاشت می‌شود."))); return; }
            if (!Named(propertyName, _ => true))
                errors.Add(new($"{At}/columns/{slug}", "unknown-property", "Def_Err_UnknownProperty", Both($"'{propertyName}' is not a mapped property of {Label}.", $"«{propertyName}» ویژگیِ نگاشت‌شده‌ی {Label} نیست.")));
            else if (!_tableOnly && !Fits(type, Property(propertyName)!.PropertyType))
                errors.Add(new($"{At}/columns/{slug}", "wrong-type", "Def_Err_Type", Both($"The field '{slug}' ({type}) does not fit {propertyName} ({Property(propertyName)!.PropertyType.Name}).", $"فیلد «{slug}» با نوعِ {propertyName} جور نیست.")));
        }

        // SCRUM-1250 (P3): a field stored in a side row: { child, key, where, column }; the entity and its properties are resolved from the EF model at start (Register)
        private void SideRow(string slug, string? type, JsonObject map)
        {
            var mapAt = $"{At}/columns/{slug}";
            foreach (var part in map)
                if (!CatalogInputs.Of("model.adopt.sideRow").Contains(part.Key)) errors.Add(new($"{mapAt}/{part.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{part.Key}' is not a property of a side-row column map (child, key, where, column, table, rowKey, new)."));
            if (!IsName(EntityJson.Str(map["child"])) || !IsName(EntityJson.Str(map["key"])) || !IsName(EntityJson.Str(map["column"])))
                errors.Add(new(mapAt, "wrong-type", "Def_Err_Type", Both("A side-row field is { child (a mapped entity), key (its property with the record's id), where (fixed values), column (the property read and written) }.", "فیلدِ ردیفِ جانبی به شکل { child, key, where, column } است.")));
            // SCRUM-1250 (wave 2): a side table that holds at most one row per record (a one-to-one extension) names no where; the key alone picks the row
            if (map["where"] is { } whereNode && (whereNode is not JsonObject { Count: >= 1 and <= 3 } fixedValues || fixedValues.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is not { Length: > 0 and <= 100 })))
                errors.Add(new(mapAt + "/where", "required", "Def_Err_Required", Both("where gives 1 to 3 fixed text values (property to value) that pick the one side row; leave it out when the side table holds one row per record.", "where یک تا سه مقدارِ ثابتِ متنی می‌دهد که همان یک ردیفِ جانبی را مشخص می‌کند؛ اگر جدولِ جانبی برای هر رکورد یک ردیف دارد، آن را ننویسید.")));
            // SCRUM-1250 (wave 2f): a plain table instead of a mapped entity: table, rowKey (its own key column) and new (fixed values of the other required columns of a new row, {now} = the time of the write)
            if (map["table"] is not null && !IsName(EntityJson.Str(map["table"]))) errors.Add(new(mapAt + "/table", "wrong-type", "Def_Err_Type", "table is the plain name of the side table."));
            if (map["rowKey"] is not null && (map["table"] is null || !IsName(EntityJson.Str(map["rowKey"])))) errors.Add(new(mapAt + "/rowKey", "wrong-type", "Def_Err_Type", "rowKey is the plain name of the side row's own key column (with table)."));
            if (map["new"] is { } newNode && (map["table"] is null || newNode is not JsonObject { Count: <= 10 } newValues || newValues.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is null)))
                errors.Add(new(mapAt + "/new", "wrong-type", "Def_Err_Type", "new gives the fixed values (column to text, {now} for the time) of the other required columns of a new side row (with table)."));
            if (type is not ("text" or "number" or "decimal" or "date" or "datetime" or "bool" or "choice"))
                errors.Add(new(mapAt, "not-allowed", "Def_Err_Type", Both($"A {type} field cannot be stored in a side row.", $"فیلدِ {type} در ردیفِ جانبی ذخیره نمی‌شود.")));
            SideUse(slug, mapAt);
        }

        // SCRUM-1250 (P4): a text field that lists the ids a join table links the record to: { links, key, value, exceptSelf, set }
        private void LinkList(string slug, string? type, JsonObject map)
        {
            var mapAt = $"{At}/columns/{slug}";
            foreach (var part in map)
                if (!CatalogInputs.Of("model.adopt.linkList").Contains(part.Key)) errors.Add(new($"{mapAt}/{part.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{part.Key}' is not a property of a link-list column map (links, key, value, exceptSelf, set, where, table, order, text, separator, always, target, targetLabel, max)."));
            // SCRUM-1069: lines "name = text" instead of ids
            if (map["text"] is { } textNode && (!IsName(EntityJson.Str(textNode)) || map["exceptSelf"] is not null)) errors.Add(new(mapAt + "/text", "wrong-type", "Def_Err_Type", "text is the property of the text beside the name in value; such a list takes no exceptSelf."));
            if (map["separator"] is { } separator && (map["text"] is null || EntityJson.Str(separator) is not { Length: <= 10 } sign || sign.Trim().Length == 0)) errors.Add(new(mapAt + "/separator", "wrong-type", "Def_Err_Type", "separator is the sign between the name and the text of a line (with text only)."));
            if (map["always"] is { } always && !(map["text"] is not null && always is JsonObject row && EntityJson.Str(row["name"]) is { Length: > 0 and <= 100 } && row.All(p => p.Key is "name" or "text" && EntityJson.Str(p.Value) is not null)))
                errors.Add(new(mapAt + "/always", "wrong-type", "Def_Err_Type", "always is { name, text }: the line a list always has and the text it takes when blank (with text only)."));
            if (map["order"] is { } orderNode && !IsName(EntityJson.Str(orderNode))) errors.Add(new(mapAt + "/order", "wrong-type", "Def_Err_Type", "order is the property that keeps the place of a linked id in the list (1 for the first)."));
            // SCRUM-1080: what the ids are and how one is named
            if ((map["target"] is not null || map["targetLabel"] is not null) && (!RecordEntityLookups.EntityTarget.IsMatch(EntityJson.Str(map["target"]) ?? "") || !RecordLookups.IsLabel(EntityJson.Str(map["targetLabel"]))))
                errors.Add(new(mapAt + "/target", "wrong-type", "Def_Err_Type", "target is a platform entity (entity:Name) and comes with its targetLabel, a readable property or a template of them."));
            if (map["max"] is { } most && (map["target"] is null || !(most is JsonValue mv && mv.TryGetValue<int>(out var limit) && limit > 0))) errors.Add(new(mapAt + "/max", "wrong-type", "Def_Err_Type", "max is a whole number above zero, on a link list with a target."));   // SCRUM-1080
            if (map["table"] is not null && !IsName(EntityJson.Str(map["table"]))) errors.Add(new(mapAt + "/table", "wrong-type", "Def_Err_Type", "table is the plain name of the join table (instead of a mapped entity)."));
            if (!IsName(EntityJson.Str(map["links"])) || !IsName(EntityJson.Str(map["key"])) || !IsName(EntityJson.Str(map["value"])) || EntityJson.Str(map["key"]) == EntityJson.Str(map["value"]))
                errors.Add(new(mapAt, "wrong-type", "Def_Err_Type", Both("A link-list field is { links (a mapped entity), key (its property with the record's id), value (its property with the linked id), exceptSelf, set }.", "فیلدِ فهرستِ پیوند به شکل { links, key, value, exceptSelf, set } است.")));
            if (map["exceptSelf"] is { } es && !(es is JsonValue ev && ev.TryGetValue<bool>(out _))) errors.Add(new(mapAt + "/exceptSelf", "wrong-type", "Def_Err_Type", "exceptSelf is true or false."));
            if (map["set"] is { } setNode && (setNode is not JsonObject { Count: <= 10 } fixedSet || fixedSet.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is null)))
                errors.Add(new(mapAt + "/set", "wrong-type", "Def_Err_Type", Both("set gives the fixed values (property to value) of the other columns of a new link row.", "set مقدارهای ثابتِ ستون‌های دیگرِ ردیفِ پیوندِ تازه را می‌دهد.")));
            if (map["where"] is { } onlyNode && (onlyNode is not JsonObject { Count: > 0 and <= 5 } only || only.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is null)))   // SCRUM-1080
                errors.Add(new(mapAt + "/where", "wrong-type", "Def_Err_Type", "where gives the fixed values (property to value) of the rows that belong to this list, when several lists share the join table."));
            if (type != "text") errors.Add(new(mapAt, "not-allowed", "Def_Err_Type", Both("A link list is a text field (the ids, separated by commas).", "فهرستِ پیوند یک فیلدِ متنی است (شناسه‌ها با ویرگول).")));
            SideUse(slug, mapAt);
        }

        // SCRUM-1250 (P3, P4): what a field stored outside the record's own row may not be: unique, numbered, computed, a rollup, a rank, the model's title of a tree, or a field with roles of its own
        private void SideUse(string slug, string mapAt)
        {
            var field = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => EntityJson.Str(f["slug"]) == slug);
            foreach (var use in new[] { "unique", "numbering", "rollup", "rank", "compute", "filter", "tree" })
                if (field?[use] is { } used && !(used is JsonValue uv && uv.TryGetValue<bool>(out var on) && !on))
                    errors.Add(new($"{mapAt}", "not-allowed", "Def_Err_Type", Both($"The field '{slug}' is stored outside the record's own row, so it takes no {use}.", $"فیلد «{slug}» بیرون از ردیفِ خودِ رکورد ذخیره می‌شود و {use} نمی‌گیرد.")));
            foreach (var unique in (root["unique"] as JsonArray ?? []).OfType<JsonObject>())
                if (EntityJson.Names(unique["fields"]).Contains(slug))
                    errors.Add(new($"{mapAt}", "not-allowed", "Def_Err_Type", Both($"The field '{slug}' is stored outside the record's own row, so no unique rule names it.", $"فیلد «{slug}» بیرون از ردیفِ خودِ رکورد ذخیره می‌شود و در قاعده‌ی یکتایی نمی‌آید.")));
        }

        // SCRUM-1302 (A8): a reference field on the entity's two columns: { id, type, types }
        private void Reference(string slug, JsonObject refMap, IReadOnlyList<string> targets)
        {
            var refAt = $"{At}/columns/{slug}";
            foreach (var refPart in refMap)
                if (!CatalogInputs.Of("model.adopt.reference").Contains(refPart.Key)) errors.Add(new($"{refAt}/{refPart.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{refPart.Key}' is not a property of a reference column map (id, type, types)."));
            if (!Named(EntityJson.Str(refMap["id"]), t => Fits("number", t)))
                errors.Add(new(refAt + "/id", "unknown-property", "Def_Err_UnknownProperty", Both($"id is a whole-number property of {Label}, the key of the row the reference points to.", $"id ویژگیِ عددیِ {Label} است، کلیدِ ردیفی که ارجاع به آن اشاره می‌کند.")));
            if (refMap["type"] is null)
            {
                if (targets.Count != 1) errors.Add(new(refAt + "/type", "required", "Def_Err_Required", Both("A reference with more than one target maps the type (or module) column too.", "ارجاعِ چندمقصدی ستونِ نوع (یا ماژول) را هم نگاشت می‌کند.")));
                return;
            }
            if (!Named(EntityJson.Str(refMap["type"]), t => Fits("text", t)))
                errors.Add(new(refAt + "/type", "unknown-property", "Def_Err_UnknownProperty", Both($"type is a text property of {Label}, the type or module of the row.", $"type ویژگیِ متنیِ {Label} است، نوع یا ماژولِ ردیف.")));
            var refTypes = refMap["types"] as JsonObject;
            var storedValues = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in targets)
                if (EntityJson.Str(refTypes?[target]) is not { Length: > 0 } stored || !storedValues.Add(stored))
                    errors.Add(new($"{refAt}/types/{target}", "required", "Def_Err_Required", Both($"The target '{target}' has its own value of the type column.", $"مقصدِ «{target}» مقدارِ خودش را در ستونِ نوع دارد.")));
            foreach (var (listed, _) in refTypes ?? [])
                if (!targets.Contains(listed, StringComparer.Ordinal)) errors.Add(new($"{refAt}/types/{listed}", "unknown-target", "Def_Err_Type", Both($"'{listed}' is not a target of the field.", $"«{listed}» مقصدِ این فیلد نیست.")));
        }

        // SCRUM-1323 (G-WA): a field that keeps the entity's stored values: { column, values }, a text property and a distinct stored value per slug
        private void StoredValues(string slug, string? type, JsonObject map)
        {
            var mapAt = $"{At}/columns/{slug}";
            foreach (var part in map)
                if (!CatalogInputs.Of("model.adopt.storedValues").Contains(part.Key)) errors.Add(new($"{mapAt}/{part.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{part.Key}' is not a property of a stored-values column map (column, values, empty)."));
            if (!Named(EntityJson.Str(map["column"]), t => Fits("text", t) && Fits(type, t)))
                errors.Add(new(mapAt + "/column", "unknown-property", "Def_Err_UnknownProperty", Both($"column is a text property of {Label} that holds the field '{slug}'.", $"column ویژگیِ متنیِ {Label} است که فیلدِ «{slug}» را نگه می‌دارد.")));
            if (map["empty"] is { } none && (none is not JsonValue noneValue || !noneValue.TryGetValue<string>(out _))) errors.Add(new(mapAt + "/empty", "wrong-type", "Def_Err_Type", "empty is the text the column stores for no value."));
            if (map["values"] is null && map["empty"] is not null) return;   // SCRUM-1350: only what an empty value is stored as
            if (map["values"] is not JsonObject listed || listed.Count == 0) { errors.Add(new(mapAt + "/values", "required", "Def_Err_Required", Both("values maps each slug of the field to the value the column stores.", "values هر مقدارِ فیلد را به مقداری که ستون نگه می‌دارد نگاشت می‌کند."))); return; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (value, stored) in listed)
                if (!Slug.IsValid(value) || EntityJson.Str(stored) is not { Length: > 0 } text || !seen.Add(text) && type != "status")   // SCRUM-1350: statuses of a flow may share one
                    errors.Add(new($"{mapAt}/values/{value}", "wrong-type", "Def_Err_Type", Both("Each slug maps to its own non-empty stored value.", "هر مقدار به مقدارِ ذخیره‌شده‌ی ناتهیِ خودش نگاشت می‌شود.")));
        }

        private void SystemColumns()
        {
            var system = adopt["system"] as JsonObject ?? [];
            foreach (var (slug, value) in system)
                if (value is null && SystemSlugs.Contains(slug, StringComparer.Ordinal)) continue;   // SCRUM-1323 (G-WA): the table has no such column; SCRUM-1250 (P2): is-active and created-at too
                else if (!(SystemSlugs.Contains(slug, StringComparer.Ordinal) || slug == VersionSlug) || !Named(EntityJson.Str(value), t => slug == VersionSlug ? t == typeof(byte[]) : true) && !(slug == VersionSlug && !_tableOnly && EntityJson.Str(value) is { } vn && Property(vn)?.PropertyType == typeof(byte[])))
                    errors.Add(new($"{At}/system/{slug}", "unknown-property", "Def_Err_UnknownProperty", Both($"system maps {string.Join(", ", SystemSlugs)} (and {VersionSlug}, a byte[] row version) to properties of {Label}.", "system ستون‌های سیستمی (و row-version، نسخه‌ی ردیف از نوع byte[]) را به ویژگی‌های موجودیت نگاشت می‌کند.")));
            var write = adopt["write"] is JsonValue wv && wv.TryGetValue<bool>(out var w) ? w : (bool?)null;
            if (adopt["write"] is not null && write is null) errors.Add(new($"{At}/write", "wrong-type", "Def_Err_Type", "write is true or false."));
            // SCRUM-1323 (G-WA): a writable one names every system column, null for one its table lacks (is-active and created-at are always properties)
            foreach (var slug in write == true ? SystemSlugs : Required)
                if (!system.ContainsKey(slug))   // SCRUM-1250 (P2): null says the table has no such column; a name left out is still refused
                    errors.Add(new($"{At}/system/{slug}", "required", "Def_Err_Required", Both($"An adopted model maps '{slug}'{(write == true ? " when it is writable (null when its table has no such column)" : "")}.", $"مدلِ پذیرفته‌شده «{slug}» را نگاشت می‌کند.")));
            if (write == true && _entity is not null && (_entity.Writable.Count > 0 || _entity.CreatePermission is not null || _entity.EditPermission is not null || _entity.DeletePermission is not null))
                errors.Add(new($"{At}/write", "not-allowed", "Def_Err_Type", Both($"The catalog writes {Label}; an adoption of it is read only (one writer per table).", $"کاتالوگ {Label} را می‌نویسد؛ پذیرش آن فقط‌خواندنی است.")));
        }
    }
}
