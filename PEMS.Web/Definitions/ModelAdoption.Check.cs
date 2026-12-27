using System.Reflection;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

public static partial class ModelAdoptions
{
    /// <summary>
    /// The definition check of <c>adopt</c> (<paramref name="fieldTypes"/>: slug to type of the model's fields): an entity of <paramref name="catalog"/>, each
    /// field mapped to a scalar property whose CLR type fits, the system columns among <see cref="SystemSlugs"/> (is-active and created-at always; all of them
    /// when writable), no <c>legacy</c> and no <c>indexes</c> (the table is not the model's), and no write of an entity the catalog writes.
    /// </summary>
    public static void Validate(JsonObject root, IReadOnlyDictionary<string, string?> fieldTypes, EntityCatalog catalog, List<DefinitionFieldError> errors,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? referenceTargets = null)
    {
        if (root["adopt"] is not { } node) return;
        if (node is not JsonObject adopt)
            { errors.WrongType(At, EngineBoth("model.adoptEntityColumnsSystemWrite")); return; }
        new AdoptionCheck(root, adopt, catalog, errors).Run(fieldTypes, referenceTargets);
    }

    private const string At = "/adopt";

    /// <summary>One run of the check: the place the adoption names (a catalog entity, or a table by its name), then each kind of column map held to
    /// it.</summary>
    private sealed class AdoptionCheck(JsonObject root, JsonObject adopt, EntityCatalog catalog, List<DefinitionFieldError> errors)
    {
        // a table named by the definition has no CLR entity: names are checked as identifiers, the field types are the model's own
        private readonly AdoptedStore? _store = AdoptedStore.Parse(adopt["table"]);
        private readonly bool _tableOnly = adopt["table"] is not null;
        private readonly EntityRegistration? _entity = adopt["table"] is null ? catalog.Get(Str(adopt["entity"])) : null;

        private string Label => _entity?.Name ?? Str(adopt["entity"]) ?? _store?.Name ?? "";

        public void Run(IReadOnlyDictionary<string, string?> fieldTypes, IReadOnlyDictionary<string, IReadOnlyList<string>>? referenceTargets)
        {
            errors.ExpectOnly(adopt, CatalogInputs.Of("model.adopt"), At, "a property of adopt");
            if (root["legacy"] is not null)
                errors.Add(new("/legacy", "not-applicable", "Def_Err_Type",
                    EngineBoth("model.adoptedModelTakesNoLegacy")));
            if (root["indexes"] is not null)
                errors.Add(new("/indexes", "not-applicable", "Def_Err_Type",
                    EngineBoth("model.adoptedModelDeclaresNoIndexes")));
            if (!IsPlace()) return;
            var columns = adopt["columns"] as JsonObject ?? [];
            // base names the catalog entity that is the mapped base type of the adopted one (its base table holds part of the columns)
            if (!_tableOnly && adopt["base"] is { } baseNode && !IsBaseOf(catalog.Get(Str(baseNode))?.ClrType, _entity!.ClrType))
                errors.Add(new($"{At}/base", "unknown-entity", "Def_Err_UnknownEntity",
                    EngineBoth("model.baseCatalogEntityInheritsFrom", Label)));
            foreach (var (slug, type) in fieldTypes.Where(f => columns.ContainsKey(f.Key)))   // a field without an entry has a column of its own
                Column(slug, type, columns[slug], referenceTargets?.GetValueOrDefault(slug) ?? []);
            foreach (var slug in columns.Select(c => c.Key).Where(slug => !fieldTypes.ContainsKey(slug)))
                errors.UnknownField($"{At}/columns/{slug}", EngineBoth("model.notFieldModel", slug));
            SystemColumns();
        }

        private static bool IsBaseOf(Type? parent, Type type) => parent is not null && parent != type && parent.IsAssignableFrom(type);

        private void NotAllowed(string at, string message) => errors.Add(new(at, "not-allowed", "Def_Err_Type", message));

        // whether the adoption names a table or an entity the columns can be held to
        private bool IsPlace()
        {
            if (!_tableOnly)
            {
                if (_entity is null)
                    errors.Add(new($"{At}/entity", "unknown-entity", "Def_Err_UnknownEntity",
                        Both($"entity is one of the catalog: {string.Join(", ", catalog.Names)}.", "entity یکی از موجودیت‌های کاتالوگ است.")));
                return _entity is not null;
            }
            if (!AreIdentifiers(_store?.Name, _store?.Key, _store?.Schema) || _store!.Base is { } parent
                && !AreIdentifiers([parent.Name, parent.Key, parent.Schema, .. parent.Columns]))
            {
                errors.WrongType($"{At}/table",
                    EngineBoth("model.tableNameKeySchemaOptional"));
                return false;
            }
            if (adopt["base"] is not null)
                NotAllowed($"{At}/base", EngineBoth("model.tableOnlyAdoptionNamesIts"));
            return true;
        }

        private static bool AreIdentifiers(params string?[] names) => names.All(AdoptedStore.IsIdentifier);

        private PropertyInfo? Property(string name) => _entity?.ClrType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);

        // the column or property a map names: a CLR property of the right type for an entity, a plain identifier for a table (its type is the field's)
        private bool Named(string? name, Func<Type, bool> fits)
            => _tableOnly ? AdoptedStore.IsIdentifier(name) : name is not null && Property(name)?.PropertyType is { } type && IsScalar(type) && fits(type);

        /// <summary>One entry of <c>columns</c>: the name of a column, or an object that says where the values are.</summary>
        private void Column(string slug, string? type, JsonNode? map, IReadOnlyList<string> targets)
        {
            var at = $"{At}/columns/{slug}";
            if (map is JsonObject parts)
            {
                if (type == ModelReferences.Type) Reference(at, parts, targets);
                else if (parts["child"] is not null) SideRow(slug, type, parts, at);
                else if (parts["links"] is not null) LinkList(slug, type, parts, at);
                else StoredValues(slug, type, parts, at);
            }
            else if (Str(map) is not { } name)
                errors.Required(at, EngineBoth("model.fieldMappedProperty", slug, Label));
            else if (!Named(name, _ => true))
                errors.Unknown(at, EngineBoth("model.notMappedProperty", name, Label));
            else if (!_tableOnly && Property(name)!.PropertyType is var clr && !Fits(type, clr))
                errors.WrongType(at, Both($"The field '{slug}' ({type}) does not fit {name} ({clr.Name}).", $"فیلد «{slug}» با نوعِ {name} جور نیست."));
        }

        private static bool IsColumn(JsonNode? node) => RecordSql.IsProperty(Str(node));

        /// <summary>Fixed values: an object of <paramref name="least"/> to <paramref name="most"/> properties, each with a text (of 1 to
        /// <paramref name="longest"/> characters, when that is given).</summary>
        private static bool AreFixed(JsonNode? node, int least, int most, int? longest = null)
            => node is JsonObject values && values.Count >= least && values.Count <= most
                && values.All(v => RecordSql.IsProperty(v.Key) && Str(v.Value) is { } text && (longest is null || text.Length > 0 && text.Length <= longest));

        // a field stored in a side row: { child, key, where, column }; the entity and its properties are resolved from the EF model at start (Register)
        private void SideRow(string slug, string? type, JsonObject map, string at)
        {
            errors.ExpectOnly(map, CatalogInputs.Of("model.adopt.sideRow"), at,
                "a property of a side-row column map (child, key, where, column, table, rowKey, new)");
            if (!IsColumn(map["child"]) || !IsColumn(map["key"]) || !IsColumn(map["column"]))
                errors.WrongType(at, EngineBoth("model.sideRowFieldChildMapped"));
            // a side table that holds at most one row per record (a one-to-one extension) names no where; the key alone picks the row
            if (map["where"] is { } where && !AreFixed(where, 1, 3, 100))
                errors.Required(at + "/where", EngineBoth("model.whereGivesFixedTextValues"));
            // a plain table instead of a mapped entity: table, rowKey (its own key column) and new (fixed values of the other required columns of a new row,
            // {now} = the time of the write)
            var hasTable = map["table"] is not null;
            errors.Expect(map["table"], IsColumn, at + "/table", "table is the plain name of the side table.");
            errors.Expect(map["rowKey"], key => hasTable
                && IsColumn(key), at + "/rowKey", "rowKey is the plain name of the side row's own key column (with table).");
            errors.Expect(map["new"], values => hasTable
                && AreFixed(values, 0, 10), at + "/new",
                "new gives the fixed values (column to text, {now} for the time) of the other required columns of a new side row (with table).");
            if (type is not ("text" or "number" or "decimal" or "date" or "datetime" or "bool" or "choice"))
                NotAllowed(at, EngineBoth("model.fieldCannotStoredSideRow", type));
            SideUse(slug, at);
        }

        // a text field that lists the ids a join table links the record to: { links, key, value, exceptSelf, set }
        private void LinkList(string slug, string? type, JsonObject map, string at)
        {
            errors.ExpectOnly(map, CatalogInputs.Of("model.adopt.linkList"), at,
                "a property of a link-list column map (links, key, value, exceptSelf, set, where, table, order, text, separator, always, target, targetLabel, "
                + "max)");
            // lines "name = text" instead of ids
            var hasText = map["text"] is not null;
            errors.Expect(map["text"], text => IsColumn(text)
                && map["exceptSelf"] is null, at + "/text", "text is the property of the text beside the name in value; such a list takes no exceptSelf.");
            errors.Expect(map["separator"], sign => hasText && Str(sign) is { Length: <= 10 } text
                && text.Trim().Length > 0, at + "/separator", "separator is the sign between the name and the text of a line (with text only).");
            errors.Expect(map["always"], line => hasText
                && IsLine(line), at + "/always", "always is { name, text }: the line a list always has and the text it takes when blank (with text only).");
            errors.Expect(map["order"], IsColumn, at + "/order", "order is the property that keeps the place of a linked id in the list (1 for the first).");
            // what the ids are and how one is named
            var (target, label) = (map["target"], map["targetLabel"]);
            if ((target is not null || label is not null) && (!IsModelName(target) || !RecordLookups.IsLabel(Str(label))))
                errors.WrongType(at + "/target", "target is a model (module.model) and comes with its targetLabel, a field of it or a template of its fields.");
            errors.Expect(map["max"], most => target is not null
                && WholeNumber(most) is > 0, at + "/max", "max is a whole number above zero, on a link list with a target.");
            errors.Expect(map["table"], IsColumn, at + "/table", "table is the plain name of the join table (instead of a mapped entity).");
            if (!IsColumn(map["links"]) || !IsColumn(map["key"]) || !IsColumn(map["value"]) || Str(map["key"]) == Str(map["value"]))
                errors.WrongType(at, EngineBoth("model.linkListFieldLinksMapped"));
            errors.Expect(map["exceptSelf"], IsYesNo, at + "/exceptSelf", "exceptSelf is true or false.");
            errors.Expect(map["set"], values => AreFixed(values, 0, 10), at + "/set",
                EngineBoth("model.setGivesFixedValuesProperty"));
            errors.Expect(map["where"], values => AreFixed(values, 1, 5), at + "/where",
                "where gives the fixed values (property to value) of the rows that belong to this list, when several lists share the join table.");
            if (type != "text")
                NotAllowed(at, EngineBoth("model.linkListTextFieldIds"));
            SideUse(slug, at);
        }

        private static bool IsLine(JsonNode node)
            => node is JsonObject line && Str(line["name"]) is { Length: > 0 and <= 100 }
                && line.All(p => p.Key is "name" or "text" && Str(p.Value) is not null);

        // what a field stored outside the record's own row may not be: unique, numbered, computed, a rollup, a rank, the model's title of a tree, or a field
        // with roles of its own
        private void SideUse(string slug, string at)
        {
            var field = Objects(root["fields"]).FirstOrDefault(f => Str(f["slug"]) == slug);
            foreach (var use in new[] { "unique", "numbering", "rollup", "rank", "compute", "filter", "tree" })
                if (field?[use] is { } used && (On(used) || !IsYesNo(used)))
                    NotAllowed(at, EngineBoth("model.fieldStoredOutsideRecordS", slug, use));
            foreach (var _ in Objects(root["unique"]).Where(rule => EntityJson.Names(rule["fields"]).Contains(slug)))
                NotAllowed(at, EngineBoth("model.fieldStoredOutsideRecordSOwn", slug));
        }

        // a reference field on the entity's two columns: { id, type, types }
        private void Reference(string at, JsonObject map, IReadOnlyList<string> targets)
        {
            errors.ExpectOnly(map, CatalogInputs.Of("model.adopt.reference"), at, "a property of a reference column map (id, type, types)");
            if (!Named(Str(map["id"]), t => Fits("number", t)))
                errors.Unknown(at + "/id", EngineBoth("model.idWholeNumberPropertyKey", Label));
            if (map["type"] is null)
            {
                if (targets.Count != 1)
                    errors.Required(at + "/type", EngineBoth("model.referenceMoreThanOneTarget"));
                return;
            }
            if (!Named(Str(map["type"]), t => Fits("text", t)))
                errors.Unknown(at + "/type", EngineBoth("model.typeTextPropertyTypeOr", Label));
            var types = map["types"] as JsonObject ?? [];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in targets)
                if (Str(types[target]) is not { Length: > 0 } stored || !seen.Add(stored))
                    errors.Required($"{at}/types/{target}",
                        EngineBoth("model.targetItsOwnValueType", target));
            foreach (var listed in types.Select(t => t.Key).Where(t => !targets.Contains(t, StringComparer.Ordinal)))
                errors.Add(new($"{at}/types/{listed}", "unknown-target", "Def_Err_Type",
                    EngineBoth("model.notTargetField", listed)));
        }

        // a field that keeps the entity's stored values: { column, values }, a text property and a distinct stored value per slug
        private void StoredValues(string slug, string? type, JsonObject map, string at)
        {
            errors.ExpectOnly(map, CatalogInputs.Of("model.adopt.storedValues"), at, "a property of a stored-values column map (column, values, empty)");
            if (!Named(Str(map["column"]), t => Fits("text", t) && Fits(type, t)))
                errors.Unknown(at + "/column", EngineBoth("model.columnTextPropertyHoldsField", Label, slug));
            errors.Expect(map["empty"], none => none is JsonValue text
                && text.TryGetValue<string>(out _), at + "/empty", "empty is the text the column stores for no value.");
            if (map["values"] is null && map["empty"] is not null) return;   // only what an empty value is stored as
            if (map["values"] is not JsonObject { Count: > 0 } listed)
            {
                errors.Required(at + "/values",
                    EngineBoth("model.valuesMapsEachSlugField"));
                return;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (value, stored) in listed)
                // statuses of a flow may share one
                if (!Slug.IsValid(value) || Str(stored) is not { Length: > 0 } text || !seen.Add(text) && type != "status")
                    errors.WrongType($"{at}/values/{value}",
                        EngineBoth("model.eachSlugMapsItsOwn"));
        }

        private void SystemColumns()
        {
            var system = adopt["system"] as JsonObject ?? [];
            foreach (var (slug, value) in system)
            {
                var known = SystemSlugs.Contains(slug, StringComparer.Ordinal);
                if (value is null && known) continue;   // the table has no such column; Is-active and created-at too
                if (slug == VersionSlug ? !IsVersion(Str(value)) : !known || !Named(Str(value), _ => true))
                    errors.Unknown($"{At}/system/{slug}",
                        Both($"system maps {string.Join(", ", SystemSlugs)} (and {VersionSlug}, a byte[] row version) to "
                        + "properties of {Label}.", "system ستون‌های سیستمی (و row-version، نسخه‌ی ردیف از نوع byte[]) را به ویژگی‌های موجودیت نگاشت می‌کند."));
            }
            var write = errors.ExpectFlag(adopt["write"], $"{At}/write", "write is true or false.");
            // a writable one names every system column, null for one its table lacks (is-active and created-at are always properties)
            var hint = write ? " when it is writable (null when its table has no such column)" : "";
            // null says the table has no such column; a name left out is still refused
            foreach (var slug in (write ? SystemSlugs : Required).Where(slug => !system.ContainsKey(slug)))
                errors.Required($"{At}/system/{slug}", Both($"An adopted model maps '{slug}'{hint}.", $"مدلِ پذیرفته‌شده «{slug}» را نگاشت می‌کند."));
            if (write && _entity is { } entity
                && (entity.Writable.Count > 0 || entity.CreatePermission is not null || entity.EditPermission is not null
                || entity.DeletePermission is not null))
                NotAllowed($"{At}/write", EngineBoth("model.catalogWritesAdoptionReadOnly", Label));
        }

        /// <summary>The row version: a byte[] property of an entity, a plain identifier of a table.</summary>
        private bool IsVersion(string? name) => _tableOnly ? AdoptedStore.IsIdentifier(name) : name is not null
            && Property(name)?.PropertyType == typeof(byte[]);
    }
}
