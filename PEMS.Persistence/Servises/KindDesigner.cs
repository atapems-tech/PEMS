using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-1259 (W2-B of SCRUM-1250): the designers of the redesign kinds; see <see cref="IKindDesigner"/>. Edits go to the open draft through the definition service (opened when there is none);
/// nothing is published here. The slug rule is <see cref="Slug"/>; the kind validators check the whole draft again when it is validated and published.
/// </summary>
public sealed class KindDesigner(IDefinitionService definitions) : IKindDesigner
{
    /// <summary>The model field types (<c>ModelDefinitionKind.Types</c>, the same list).</summary>
    public static readonly IReadOnlyList<string> FieldTypes = ["text", "number", "decimal", "date", "datetime", "bool", "user", "file", "choice", "status", "lookup"];

    private const int MaxFormula = 2000;
    private const int MaxRoles = 50;

    // ------------------------------------------------------------------ reading

    public async Task<List<SlugItemRow>> SlugItemsAsync(string reference, string list, string? item = null)
    {
        var (found, current, published) = await ReadAsync(reference);
        if (found is null || current is null) return [];
        var (pointer, items, _) = ListOf(current, list, item);
        if (items is null) return [];
        var (_, publishedItems, _) = published is null ? default : ListOf(published, list, item);
        var publishedSlugs = Slug.SlugsIn(publishedItems).ToHashSet(StringComparer.Ordinal);
        var rows = new List<SlugItemRow>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not JsonObject o) continue;
            var effect = (list ?? "").Trim() == "effects";
            var slug = (effect ? Str(o["kind"]) : Str(o["slug"])) ?? "";
            var (en, fa) = Texts(effect ? o["text"] : o["title"]);
            rows.Add(new SlugItemRow(reference + "|" + pointer + "|" + i.ToString(CultureInfo.InvariantCulture), i, slug, en, fa, Str(o["type"]) ?? "", Size(o), Bool(o["required"]),
                Show(o["default"]), Str(o["target"]) ?? "", Str(o["formula"]) ?? "", Join(o["read"]), Join(o["write"]), (o["choices"] as JsonArray)?.Count ?? 0,
                Bool(o["retired"]), !effect && slug.Length > 0 && publishedSlugs.Contains(slug), effect ? Describe(o) : Str(o["help"]?["en"]) ?? "",
                Join(o["from"]), Str(o["to"]) ?? "", Join(o["roles"]), Str(o["condition"]) ?? "", (o["effects"] as JsonArray)?.Count ?? 0, Bool(o["initial"]), Bool(o["final"])));
        }
        return rows;
    }

    public async Task<List<SlugItemValues>> SlugItemAsync(string reference, string list, string? slug = null, string? item = null)
    {
        var (found, current, publishedRoot) = await ReadAsync(reference);
        if (found is null || current is null) return [];
        Slug.TryParseKey(found.Kind, found.Key, out var module, out var model, out var own);
        var modelSlug = found.Kind == SlugKinds.Model ? own : model ?? "";
        var (_, items, _) = ListOf(current, list, item);
        var (_, publishedItems, _) = publishedRoot is null ? default : ListOf(publishedRoot, list, item);
        var self = (slug ?? "").Trim();
        var siblings = Slug.SlugsIn(items).Where(s => s != self).ToList();
        var o = self.Length == 0 ? null : (items ?? []).OfType<JsonObject>().FirstOrDefault(x => Str(x["slug"]) == self);
        var (en, fa) = Texts(o?["title"]);
        var (helpEn, helpFa) = Texts(o?["help"]);
        return
        [
            new SlugItemValues(reference, module ?? "", modelSlug, (item ?? "").Trim(), o is null ? "" : self, o is null ? "" : self, en, fa, string.Join(",", siblings),
                Str(o?["type"]) ?? "", Show(o?["maxLength"]), Show(o?["precision"]), Show(o?["scale"]), Bool(o?["required"]) ? "true" : "", Show(o?["default"]), Str(o?["target"]) ?? "",
                Str(o?["formula"]) ?? "", Join(o?["read"]), Join(o?["write"]), helpEn, helpFa,
                o?["from"] is JsonArray from ? string.Join(",", from.Select(Str).OfType<string>()) : "", Str(o?["to"]) ?? "", Join(o?["roles"]), Str(o?["condition"]) ?? "",
                Bool(o?["initial"]) ? "true" : "", Bool(o?["final"]) ? "true" : "",
                Published: o is not null && Slug.SlugsIn(publishedItems).Contains(self, StringComparer.Ordinal) ? "true" : "")   // SCRUM-1265: the edit form freezes the slug only then
        ];
    }

    public async Task<List<SlugOption>> SlugOptionsAsync(string reference, string list, string? culture = null)
    {
        if ((list ?? "").Trim() == "fields") reference = ModelOf(reference);   // the fields a workflow names are its model's
        var (_, current, _) = await ReadAsync(reference);
        var (_, items, _) = current is null ? default : ListOf(current, list, null);
        return (items ?? []).OfType<JsonObject>().Where(o => Slug.IsValid(Str(o["slug"])))
            .Select(o => new SlugOption(Str(o["slug"])!, Label(Str(o["slug"])!, o["title"], culture))).ToList();
    }

    public async Task<List<SlugOption>> ModelOptionsAsync(string? culture = null)
    {
        var page = await definitions.ListAsync(new DefinitionListQuery(SlugKinds.Model, "core", null, null, [], 1, 2000));
        return page.Items.Where(d => Slug.TryParseKey(SlugKinds.Model, d.Key, out _, out _, out _)).OrderBy(d => d.Key, StringComparer.Ordinal)
            .Select(d => new SlugOption(d.Key, Label(d.Key, ParseOrNull(d.TitleJson), culture))).ToList();
    }

    // ------------------------------------------------------------------ the model designer

    public async Task<(bool Success, string? Error)> SaveModelFieldAsync(string reference, string? self, string? slug, string titleEn, string titleFa, string type, string? maxLength, string? precision,
        string? scale, string? required, string? defaultValue, string? target, string? formula, string? readRoles, string? writeRoles, string? helpEn, string? helpFa, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A field has its name in English and in Persian.");
        var kind = Clean(type);
        if (kind is null || !FieldTypes.Contains(kind)) return (false, "The type is one of " + string.Join(", ", FieldTypes) + ".");
        if (Clean(helpEn) is null != (Clean(helpFa) is null)) return (false, "The help is given in English and in Persian, or not at all.");
        var (found, _, published) = await ReadAsync(reference);
        if (found is null) return (false, $"The definition {reference} does not exist.");
        if (found.Kind != SlugKinds.Model) return (false, "Fields belong to a model.");
        var publishedFields = (published?["fields"] as JsonArray ?? []).OfType<JsonObject>().ToList();

        return await EditAsync(reference, actor, "Designer: field " + (Clean(self) ?? Clean(slug) ?? Slug.FromName(titleEn)), root =>
        {
            if (root["fields"] is not JsonArray fields) root["fields"] = fields = [];
            var own = Clean(self);
            JsonObject field;
            if (own is null)
            {
                var s = Clean(slug) ?? Slug.FromName(titleEn);
                var check = Slug.Check(SlugKinds.Field, s, Slug.SlugsIn(fields).ToList());
                if (!check.Available) return Refusal("field", check, "the fields of the model");
                field = new JsonObject { ["slug"] = s };
                fields.Add(field);
            }
            else
            {
                field = fields.OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == own)!;
                if (field is null) return $"The model has no field '{own}'.";
                var was = publishedFields.FirstOrDefault(f => Str(f["slug"]) == own);
                if (was is not null && Str(was["type"]) is { } before && before != kind) return $"The field '{own}' is published as {before}; a published field keeps its type (add a new field instead).";
                // SCRUM-1265: a field that is not published yet takes the slug that followed its English name; the model's own references to it follow
                var (old, refused) = Rename(fields, field, SlugKinds.Field, "the fields of the model", slug, publishedFields.Select(f => Str(f["slug"])).OfType<string>().ToList());
                if (refused is not null) return refused;
                if (old is not null) FollowFieldRename(root, old, Str(field["slug"])!);
            }

            field["title"] = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
            field["type"] = kind;
            if (Clean(helpEn) is { } he) field["help"] = new JsonObject { ["en"] = he, ["fa"] = Clean(helpFa) }; else field.Remove("help");

            var problem = SetInt(field, "maxLength", kind == "text" ? maxLength : null, 1, 4000)
                ?? SetInt(field, "precision", kind == "decimal" ? precision : null, 1, 38)
                ?? SetInt(field, "scale", kind == "decimal" ? scale : null, 0, 38);
            if (problem is not null) return problem;
            if (kind == "lookup")
            {
                var to = Clean(target);
                if (!Slug.TryParseKey(SlugKinds.Model, to, out _, out _, out _)) return "A lookup names the model it points to as module.model (slugs).";
                field["target"] = to;
            }
            else field.Remove("target");

            if (IsOn(required)) field["required"] = true; else field.Remove("required");
            problem = SetDefault(field, kind, defaultValue);
            if (problem is not null) return problem;
            var formulaText = Clean(formula);
            if (formulaText is { Length: > MaxFormula }) return $"A formula is at most {MaxFormula} characters.";
            if (formulaText is null) field.Remove("formula"); else field["formula"] = formulaText;
            return SetRoles(field, "read", readRoles) ?? SetRoles(field, "write", writeRoles);
        });
    }

    public async Task<(bool Success, string? Error)> SaveModelChoiceAsync(string reference, string item, string? self, string? slug, string titleEn, string titleFa, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A choice has its name in English and in Persian.");
        var parent = Clean(item);
        if (parent is null) return (false, "A choice belongs to a field.");
        return await EditAsync(reference, actor, $"Designer: choice of {parent}", (root, published) =>
        {
            var field = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == parent);
            if (field is null) return $"The model has no field '{parent}'.";
            if (field["choices"] is not JsonArray choices) field["choices"] = choices = [];
            var publishedChoices = Slug.SlugsIn((published?["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == parent)?["choices"]);
            return SaveNamed(choices, SlugKinds.Choice, "the choices of the field", self, slug, titleEn, titleFa, _ => null, publishedChoices);
        });
    }

    public Task<(bool Success, string? Error)> RetireRowAsync(string rowId, string actor)
    {
        var parts = (rowId ?? "").Split('|', 3);
        if (parts.Length != 3 || !parts[1].StartsWith('/') || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return Task.FromResult((false, (string?)"The row is not one of a designer list."));
        return EditAsync(parts[0], actor, "Designer: retire " + parts[1] + "/" + parts[2], root =>
        {
            if (JsonPointer.Resolve(root, parts[1]) is not JsonArray list || index >= list.Count || list[index] is not JsonObject o) return "The row is no longer in the draft.";
            if (Bool(o["retired"])) o.Remove("retired"); else o["retired"] = true;
            return null;
        });
    }

    // ------------------------------------------------------------------ the workflow designer (SCRUM-1255)

    public async Task<(bool Success, string? Error)> CreateWorkflowAsync(string reference, string? slug, string titleEn, string titleFa, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A workflow has its name in English and in Persian.");
        var model = await FindAsync(reference);
        if (model is null || model.Kind != SlugKinds.Model || !Slug.TryParseKey(SlugKinds.Model, model.Key, out _, out _, out var modelSlug)) return (false, $"The model {reference} does not exist.");
        if ((await FindStoredAsync($"{model.AppKey}:{SlugKinds.Workflow}:{model.Key}")).Found is not null) return (false, "The model already has its workflow (one workflow per model).");
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Workflow, s, []);
        if (!check.Available) return (false, Refusal("workflow", check, "the workflows"));
        var payload = new JsonObject { ["slug"] = s, ["model"] = modelSlug, ["statuses"] = new JsonArray(), ["transitions"] = new JsonArray() };
        var title = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        var created = Answer(await definitions.CreateAsync(new CreateDefinition(SlugKinds.Workflow, model.Key, model.AppKey, title.ToJsonString(), null, payload.ToJsonString(), "Designer: workflow " + s), actor));
        if (!created.Success) return created;
        return await EditAsync(reference, actor, "Designer: the model's workflow is " + s, root => { root["workflow"] = s; return null; });
    }

    public Task<(bool Success, string? Error)> SaveWorkflowStatusAsync(string reference, string? self, string? slug, string titleEn, string titleFa, string? initial, string? final, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return Refuse("A status has its name in English and in Persian.");
        if (!IsKind(reference, SlugKinds.Workflow)) return Refuse("Statuses belong to a workflow.");
        return EditAsync(reference, actor, "Designer: status " + (Clean(self) ?? Clean(slug) ?? Slug.FromName(titleEn)), (root, published) =>
        {
            if (root["statuses"] is not JsonArray statuses) root["statuses"] = statuses = [];
            return SaveNamed(statuses, SlugKinds.Status, "the statuses of the workflow", self, slug, titleEn, titleFa, status =>
            {
                // SCRUM-1265: a status that is not published yet was renamed: the transitions that leave or reach it follow
                if (Clean(self) is { } old && Str(status["slug"]) is { } now && now != old)
                    foreach (var t in (root["transitions"] as JsonArray ?? []).OfType<JsonObject>())
                    {
                        if (t["from"] is JsonArray sources)
                            for (var i = 0; i < sources.Count; i++)
                                if (Str(sources[i]) == old) sources[i] = now;
                        if (Str(t["to"]) == old) t["to"] = now;
                    }
                if (IsOn(initial))
                {
                    foreach (var other in statuses.OfType<JsonObject>()) other.Remove("initial");
                    status["initial"] = true;
                }
                else status.Remove("initial");
                if (IsOn(final)) status["final"] = true; else status.Remove("final");
                return null;
            }, Slug.SlugsIn(published?["statuses"]));
        });
    }

    public Task<(bool Success, string? Error)> SaveWorkflowTransitionAsync(string reference, string? self, string? slug, string titleEn, string titleFa, string fromStatuses, string toStatus, string? roles,
        string? condition, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return Refuse("A transition has its name in English and in Persian.");
        if (!IsKind(reference, SlugKinds.Workflow)) return Refuse("Transitions belong to a workflow.");
        var leaves = (fromStatuses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        var reaches = Clean(toStatus);
        if (leaves.Count == 0 || reaches is null) return Refuse("A transition leaves one status or more and reaches one status.");
        var expression = Clean(condition);
        if (expression is { Length: > MaxFormula }) return Refuse($"A condition is at most {MaxFormula} characters.");
        if (expression is not null)
        {
            try { PEMS.Application.Expressions.ExpressionCompiler.Compile(expression, ConditionRoots); }
            catch (PEMS.Application.Expressions.ExpressionException e) { return Refuse("The condition is not a valid expression over record and user: " + e.Message); }
        }
        return EditAsync(reference, actor, "Designer: transition " + (Clean(self) ?? Clean(slug) ?? Slug.FromName(titleEn)), (root, published) =>
        {
            var known = Slug.SlugsIn(root["statuses"]).ToHashSet(StringComparer.Ordinal);
            if (leaves.Concat([reaches]).FirstOrDefault(x => !known.Contains(x)) is { } unknown) return $"'{unknown}' is not a status of the workflow.";
            if (root["transitions"] is not JsonArray transitions) root["transitions"] = transitions = [];
            return SaveNamed(transitions, SlugKinds.Transition, "the transitions of the workflow", self, slug, titleEn, titleFa, transition =>
            {
                transition["from"] = new JsonArray(leaves.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                transition["to"] = reaches;
                if (expression is null) transition.Remove("condition"); else transition["condition"] = expression;
                return SetRoles(transition, "roles", roles);
            }, Slug.SlugsIn(published?["transitions"]));
        });
    }

    public Task<(bool Success, string? Error)> AddWorkflowEffectAsync(string reference, string item, string kind, string? field, string? value, string? model, string? roles, string? function,
        string? textEn, string? textFa, string actor)
    {
        if (!IsKind(reference, SlugKinds.Workflow)) return Refuse("Effects belong to a transition of a workflow.");
        var effect = new JsonObject { ["kind"] = Clean(kind) };
        switch (Clean(kind))
        {
            case "set-field":
                if (!Slug.IsValid(Clean(field))) return Refuse("A set-field effect names the field of the model.");
                effect["field"] = Clean(field);
                if (Clean(value) is { } v) effect["value"] = v.Length <= MaxFormula ? v : v[..MaxFormula];
                break;
            case "create-record":
                if (!Slug.TryParseKey(SlugKinds.Model, Clean(model), out _, out _, out _)) return Refuse("A create-record effect names the model as module.model.");
                effect["model"] = Clean(model);
                break;
            case "notify":
                if (SetRoles(effect, "roles", roles) is { } bad) return Refuse(bad);
                if (!effect.ContainsKey("roles")) return Refuse("A notify effect names the roles it tells.");
                if (Clean(textEn) is null != (Clean(textFa) is null)) return Refuse("The text is given in English and in Persian, or not at all.");
                if (Clean(textEn) is { } en) effect["text"] = new JsonObject { ["en"] = en, ["fa"] = Clean(textFa) };
                break;
            case "call":
                var name = Clean(function);
                var parts = (name ?? "").Split('.');
                if (name is null || parts.Length > 4 || !parts.All(Slug.IsValid)) return Refuse("A call effect names the function (lowercase slugs joined by dots, for example shop.close-order).");
                effect["function"] = name;
                break;
            default:
                return Refuse("The kind of an effect is set-field, create-record, notify or call.");
        }
        var transitionSlug = Clean(item);
        return EditAsync(reference, actor, $"Designer: effect of {transitionSlug}", root =>
        {
            var transition = (root["transitions"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(t => Str(t["slug"]) == transitionSlug);
            if (transition is null) return $"The workflow has no transition '{transitionSlug}'.";
            if (transition["effects"] is not JsonArray effects) transition["effects"] = effects = [];
            effects.Add(effect);
            return null;
        });
    }

    /// <summary>What an effect does, in a few words, for its row.</summary>
    private static string Describe(JsonObject effect) => Str(effect["kind"]) switch
    {
        "set-field" => $"{Str(effect["field"])} = {Str(effect["value"]) ?? ""}".Trim(),
        "create-record" => "→ " + Str(effect["model"]),
        "notify" => "→ " + Join(effect["roles"]),
        "call" => Str(effect["function"]) + "()",
        _ => "",
    };

    // ------------------------------------------------------------------ the module page

    private static readonly string[] PartKinds = [SlugKinds.Model, SlugKinds.Workflow, SlugKinds.Screen];

    public async Task<List<ModuleRow>> ModulesAsync(string? module = null, string? culture = null)
    {
        var only = Clean(module);
        var modules = (await AllAsync(SlugKinds.Module)).Where(d => only is null || d.Key == only).ToList();
        var parts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var kind in PartKinds)
            parts[kind] = (await AllAsync(kind)).Select(d => Slug.TryParseKey(kind, d.Key, out var m, out _, out _) ? m : null).OfType<string>().ToList();
        var rows = new List<ModuleRow>();
        foreach (var d in modules)
        {
            var payload = await SettingsOfAsync(d);
            var (en, fa) = Texts(ParseOrNull(d.TitleJson));
            rows.Add(new ModuleRow(d.Key, en, fa, payload is null || Bool(payload["enabled"]), payload?["order"] is JsonValue o && o.TryGetValue<int>(out var n) ? n.ToString(CultureInfo.InvariantCulture) : "",
                Str(payload?["license"]) ?? "", parts[SlugKinds.Model].Count(m => m == d.Key), parts[SlugKinds.Workflow].Count(m => m == d.Key), parts[SlugKinds.Screen].Count(m => m == d.Key),
                d.PublishedVersion is not null, d.HasDraft));
        }
        return rows.OrderBy(r => r.Order.Length == 0 ? int.MaxValue : int.Parse(r.Order, CultureInfo.InvariantCulture)).ThenBy(r => r.Module, StringComparer.Ordinal).ToList();
    }

    public async Task<List<ModulePartRow>> ModulePartsAsync(string module, string kind, string? culture = null)
    {
        var only = Clean(module);
        var k = Clean(kind);
        if (only is null || k is null || !PartKinds.Contains(k)) return [];
        return (await AllAsync(k))
            .Select(d => (d, ok: Slug.TryParseKey(k, d.Key, out var m, out var model, out var slug) && m == only, model, slug))
            .Where(x => x.ok)
            .Select(x =>
            {
                var (en, fa) = Texts(ParseOrNull(x.d.TitleJson));
                return new ModulePartRow(k, x.d.Key, x.model ?? "", x.slug, en, fa, x.d.PublishedVersion is not null, x.d.HasDraft);
            })
            .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
    }

    public async Task<List<ModuleValues>> ModuleValuesAsync(string? module = null)
    {
        var only = Clean(module);
        var modules = await AllAsync(SlugKinds.Module);
        var taken = string.Join(",", modules.Select(d => d.Key).Where(x => x != only));
        var models = only is null ? "" : string.Join(",", await ModelSlugsAsync(only));
        var found = only is null ? null : modules.FirstOrDefault(d => d.Key == only);
        if (found is null) return [new ModuleValues(only ?? "", "", "", "true", "", "", taken, models)];
        var payload = await SettingsOfAsync(found);
        var (en, fa) = Texts(ParseOrNull(found.TitleJson));
        return [new ModuleValues(found.Key, en, fa, payload is null || Bool(payload["enabled"]) ? "true" : "",
            payload?["order"] is JsonValue o && o.TryGetValue<int>(out var n) ? n.ToString(CultureInfo.InvariantCulture) : "", Str(payload?["license"]) ?? "", taken, models)];
    }

    public async Task<(bool Success, string? Error)> CreateModuleAsync(string? slug, string titleEn, string titleFa, string? order, string? license, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A module has its name in English and in Persian.");
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Module, s, (await AllAsync(SlugKinds.Module)).Select(d => d.Key).ToList());
        if (!check.Available) return (false, Refusal("module", check, "the modules"));
        var payload = new JsonObject { ["enabled"] = true };
        if (SetModuleSettings(payload, order, license) is { } bad) return (false, bad);
        var title = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        return Answer(await definitions.CreateAsync(new CreateDefinition(SlugKinds.Module, s, "core", title.ToJsonString(), null, payload.ToJsonString(), "Designer: module " + s), actor));
    }

    public async Task<(bool Success, string? Error)> SaveModuleAsync(string module, string titleEn, string titleFa, string? enabled, string? order, string? license, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A module has its name in English and in Persian.");
        var reference = $"core:{SlugKinds.Module}:{Clean(module)}";
        var saved = await EditAsync(reference, actor, "Designer: module settings", root => SetSettings(Clean(module)!, root, enabled, order, license));
        if (!saved.Success) return saved;
        var found = await FindAsync(reference);
        if (found is null) return (false, $"The module {module} does not exist.");
        var title = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        if (ParseOrNull(found.TitleJson) is JsonObject old && Str(old["en"]) == titleEn.Trim() && Str(old["fa"]) == titleFa.Trim()) return saved;
        return Answer(await definitions.UpdateEnvelopeAsync(found.Id, title.ToJsonString(), found.DescriptionJson, found.Revision, actor));
    }

    public async Task<(bool Success, string? Error)> CreateModelAsync(string module, string? slug, string titleEn, string titleFa, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A model has its name in English and in Persian.");
        var m = Clean(module);
        if (m is null || await FindAsync($"core:{SlugKinds.Module}:{m}") is null) return (false, $"The module {module} does not exist.");
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Model, s, await ModelSlugsAsync(m));
        if (!check.Available) return (false, Refusal("model", check, "the models of the module"));
        var payload = new JsonObject { ["fields"] = new JsonArray() };
        var title = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        return Answer(await definitions.CreateAsync(new CreateDefinition(SlugKinds.Model, Slug.Address(m, s), "core", title.ToJsonString(), null, payload.ToJsonString(), "Designer: model " + s), actor));
    }

    /// <summary>
    /// SCRUM-767: the settings of a module in its document. A module container without settings of its own (its <c>module</c> section is the slug alone) is enabled; it gets a head only when a
    /// setting says something (off, an order or a licence), so saving the settings as they are changes nothing. They never go to the root of a container, where nothing reads them.
    /// </summary>
    private static string? SetSettings(string module, JsonObject root, string? enabled, string? order, string? license)
    {
        if (!DefinitionSections.IsSectioned(SlugKinds.Module, root))
        {
            root["enabled"] = IsOn(enabled);
            return SetModuleSettings(root, order, license);
        }
        var head = DefinitionSections.Head(SlugKinds.Module, module, root);
        var settings = head is null ? new JsonObject() : ParseOrNull(head.PayloadJson) as JsonObject ?? new JsonObject();
        if (SetModuleSettings(settings, order, license) is { } bad) return bad;
        if (head is null && settings.Count == 0 && IsOn(enabled)) return null;
        settings["enabled"] = IsOn(enabled);
        if (root[SlugKinds.Module] is not JsonObject) root[SlugKinds.Module] = new JsonObject { ["slug"] = module };
        return DefinitionSections.Replace(SlugKinds.Module, root, head ?? new SectionedDefinition(SlugKinds.Module, module, "{}", null, null, null, ""), settings);
    }

    /// <summary>The menu order (0 or more) and the licence key (at most 100 characters) of a module; empty removes them.</summary>
    private static string? SetModuleSettings(JsonObject payload, string? order, string? license)
    {
        if (SetInt(payload, "order", order, 0, 100_000) is { } bad) return bad;
        var key = Clean(license);
        if (key is { Length: > 100 }) return "The licence key is at most 100 characters.";
        if (key is null) payload.Remove("license"); else payload["license"] = key;
        return null;
    }

    private async Task<List<string>> ModelSlugsAsync(string module)
        => (await AllAsync(SlugKinds.Model)).Select(d => Slug.TryParseKey(SlugKinds.Model, d.Key, out var m, out _, out var slug) && m == module ? slug : null).OfType<string>().ToList();

    /// <summary>Every definition of a kind in the core app.</summary>
    private async Task<IReadOnlyList<DefinitionSummary>> AllAsync(string kind)
        => (await definitions.ListAsync(new DefinitionListQuery(kind, "core", null, null, [], 1, 5000))).Items.Where(d => d.Kind == kind).ToList();

    /// <summary>The settings of a module: its draft, else its published version, as the flat document (SCRUM-767: of a container its head; null when it has none, which means enabled).</summary>
    private async Task<JsonObject?> SettingsOfAsync(DefinitionSummary d)
    {
        var payload = d.HasDraft && await definitions.GetDraftAsync(d.Id) is { Success: true } draft ? draft.Value!.PayloadJson
            : d.PublishedVersion is { } v && await definitions.GetVersionAsync(d.Id, v) is { Success: true } p ? p.Value!.PayloadJson : null;
        return payload is null ? null : ParseOrNull(DefinitionSections.FlatOf(d.Kind, d.Key, payload)) as JsonObject;
    }

    // ------------------------------------------------------------------ shared parts

    /// <summary>The roots a transition condition reads (the same as the workflow kind's).</summary>
    private static readonly string[] ConditionRoots = ["record", "user"];

    private static Task<(bool Success, string? Error)> Refuse(string error) => Task.FromResult((false, (string?)error));

    private static bool IsKind(string reference, string kind) => (reference ?? "").Split(':', 3) is [_, var k, _] && k == kind;

    /// <summary>The model of a workflow reference (a workflow has its model's key); any other reference as it is.</summary>
    internal static string ModelOf(string reference)
        => (reference ?? "").Split(':', 3) is [var app, SlugKinds.Workflow, var key] ? $"{app}:{SlugKinds.Model}:{key}" : reference ?? "";

    /// <summary>
    /// Adds (<paramref name="self"/> empty) or renames an item of a slug list: the slug is made from the English name when it is not given, it must be free among the siblings (and not reserved
    /// for its kind), and an existing item keeps its slug. <paramref name="more"/> sets the item's own properties (an error stops the edit). SCRUM-1265: with <paramref name="published"/> (the
    /// slugs of the published version), an existing item that is not published takes <paramref name="slug"/> (see <see cref="Rename"/>).
    /// </summary>
    internal static string? SaveNamed(JsonArray items, string kind, string siblings, string? self, string? slug, string titleEn, string titleFa, Func<JsonObject, string?> more,
        IReadOnlyCollection<string>? published = null)
    {
        var own = Clean(self);
        JsonObject target;
        if (own is null)
        {
            var s = Clean(slug) ?? Slug.FromName(titleEn);
            var check = Slug.Check(kind, s, Slug.SlugsIn(items).ToList());
            if (!check.Available) return Refusal(kind, check, siblings);
            target = new JsonObject { ["slug"] = s };
            items.Add(target);
        }
        else
        {
            target = items.OfType<JsonObject>().FirstOrDefault(o => Str(o["slug"]) == own)!;
            if (target is null) return $"There is no {kind} '{own}'.";
            if (published is not null && Rename(items, target, kind, siblings, slug, published).Problem is { } refused) return refused;
        }
        target["title"] = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        return more(target);
    }

    /// <summary>
    /// SCRUM-1265 (design §3.4d rule 4): an item that is not published yet takes <paramref name="slug"/>, which followed its English name in the edit form, when it is free among the siblings;
    /// a published item keeps its slug (the schema, addresses and permissions hang on it), so only its title changes. Answers the old slug when the item was renamed, or the refusal.
    /// </summary>
    internal static (string? Old, string? Problem) Rename(JsonArray items, JsonObject target, string kind, string siblings, string? slug, IReadOnlyCollection<string> published)
    {
        var own = Str(target["slug"]);
        var wanted = Clean(slug);
        if (own is null || wanted is null || wanted == own || published.Contains(own)) return (null, null);
        var check = Slug.Check(kind, wanted, Slug.SlugsIn(items).Where(x => x != own).ToList());
        if (!check.Available) return (null, Refusal(kind, check, siblings));
        target["slug"] = wanted;
        return (own, null);
    }

    /// <summary>SCRUM-1265: a field of a model was renamed before it was published: the model's title field and its indexes follow.</summary>
    internal static void FollowFieldRename(JsonObject model, string old, string now)
    {
        if (Str(model["titleField"]) == old) model["titleField"] = now;
        foreach (var index in (model["indexes"] as JsonArray ?? []).OfType<JsonObject>())
            if (index["fields"] is JsonArray fields)
                for (var i = 0; i < fields.Count; i++)
                    if (Str(fields[i]) == old) fields[i] = now;
    }

    internal static string Refusal(string kind, SlugCheck check, string siblings) => check.Problem switch
    {
        SlugProblem.Empty => $"The {kind} needs an English name that gives a slug (Latin letters or digits).",
        SlugProblem.Format => $"'{check.Slug}' is not a slug: lowercase letters, digits and single dashes, a letter first, at most {Slug.MaxLength} characters.",
        SlugProblem.Reserved => $"'{check.Slug}' is reserved for a {kind}" + (check.Suggestion is { } r ? $"; '{r}' is free." : "."),
        SlugProblem.Taken => $"'{check.Slug}' is already used among {siblings}" + (check.Suggestion is { } t ? $"; '{t}' is free." : "."),
        _ => $"The slug '{check.Slug}' cannot be used.",
    };

    /// <summary>The list a <c>list</c> name points to in a payload, its pointer, and an error: fields and choices (of the field <paramref name="item"/>) of a model; statuses, transitions and
    /// effects (of the transition <paramref name="item"/>) of a workflow.</summary>
    internal static (string Pointer, JsonArray? Items, string? Error) ListOf(JsonObject root, string? list, string? item)
    {
        var name = (list ?? "").Trim();
        var owner = (item ?? "").Trim();
        switch (name)
        {
            case "fields":
                return ("/fields", root["fields"] as JsonArray, null);
            case "choices":
                var fields = root["fields"] as JsonArray ?? [];
                for (var i = 0; i < fields.Count; i++)
                    if (fields[i] is JsonObject f && Str(f["slug"]) == owner) return ($"/fields/{i}/choices", f["choices"] as JsonArray ?? [], null);
                return ("", null, $"There is no field '{owner}'.");
            case "statuses" or "transitions":
                return ("/" + name, root[name] as JsonArray, null);
            case "effects":
                var transitions = root["transitions"] as JsonArray ?? [];
                for (var i = 0; i < transitions.Count; i++)
                    if (transitions[i] is JsonObject t && Str(t["slug"]) == owner) return ($"/transitions/{i}/effects", t["effects"] as JsonArray ?? [], null);
                return ("", null, $"There is no transition '{owner}'.");
            default:
                return ("", null, $"'{name}' is not a designer list.");
        }
    }

    /// <summary>The definition of a reference with its draft (otherwise its published version) and its published version, parsed.</summary>
    internal async Task<(DefinitionSummary? Found, JsonObject? Current, JsonObject? Published)> ReadAsync(string reference)
    {
        var (found, held) = await FindStoredAsync(reference);
        if (found is null) return (null, null, null);
        var draft = await definitions.GetDraftAsync(found.Id);
        var published = found.PublishedVersion is { } v && await definitions.GetVersionAsync(found.Id, v) is { Success: true } p ? ParseOrNull(p.Value!.PayloadJson) as JsonObject : null;
        var current = draft.Success ? ParseOrNull(draft.Value!.PayloadJson) as JsonObject : published;
        if (held is null) return (found, current, published);
        // SCRUM-1315: an old key held by a container reads as its old document; the summary is the container's row (its id and revision), under the old kind and key
        return (found with { Kind = held.Definition.Kind, Key = held.Definition.Key }, HeldOf(held, found.Kind, current), HeldOf(held, found.Kind, published));
    }

    /// <summary>SCRUM-1315: where a reference is stored: the container row that holds its (kind, key) and what it holds, else its own row.</summary>
    private async Task<(DefinitionSummary? Found, HeldDefinition? Held)> FindStoredAsync(string reference)
    {
        var parts = (reference ?? "").Split(':', 3);
        if (parts.Length == 3 && parts[2].Length > 0 && await definitions.HolderAsync(parts[0], parts[1], parts[2]) is { } held
            && await FindAsync($"{held.ContainerAppKey}:{held.ContainerKind}:{held.ContainerKey}") is { } container)
            return (container, held);
        return (await FindAsync(reference), null);
    }

    /// <summary>SCRUM-1315: the old document a container payload holds for <paramref name="held"/>; the payload itself when it is not sectioned (a row of today's flat shape).</summary>
    private static JsonObject? HeldOf(HeldDefinition held, string rowKind, JsonObject? root)
        => root is null || !DefinitionSections.IsSectioned(rowKind, root) ? root
            : DefinitionSections.Locate(held.ContainerKind, held.ContainerKey, root, held.Definition.Kind, held.Definition.Key) is { } d ? ParseOrNull(d.PayloadJson) as JsonObject : null;

    private async Task<DefinitionSummary?> FindAsync(string reference)
    {
        var parts = (reference ?? "").Split(':', 3);
        if (parts.Length != 3 || parts[2].Length == 0) return null;
        var page = await definitions.ListAsync(new DefinitionListQuery(parts[1], parts[0], parts[2], null, [], 1, 50));
        return page.Items.FirstOrDefault(d => d.Kind == parts[1] && d.Key == parts[2] && d.AppKey == parts[0]);
    }

    /// <summary>Changes the open draft of a definition (opened from the published version when there is none) and saves it; the change answers the first problem or null.</summary>
    internal Task<(bool Success, string? Error)> EditAsync(string reference, string actor, string summary, Func<JsonObject, string?> change)
        => EditAsync(reference, actor, summary, (root, _) => change(root), withPublished: false);

    /// <summary>SCRUM-1265: as above; <paramref name="change"/> also gets the published version (null when there is none), so an item that is not published yet may be renamed.</summary>
    internal async Task<(bool Success, string? Error)> EditAsync(string reference, string actor, string summary, Func<JsonObject, JsonObject?, string?> change, bool withPublished = true)
    {
        var (found, held) = await FindStoredAsync(reference);   // SCRUM-1315: an old key held by a container is edited in its container
        if (found is null) return (false, $"The definition {reference} does not exist.");
        var draft = await definitions.GetDraftAsync(found.Id);
        if (!draft.Success)
        {
            var detail = await definitions.GetAsync(found.Id);
            if (!detail.Success) return Answer(detail);
            var opened = await definitions.CreateDraftAsync(found.Id, null, detail.Value!.Summary.Revision, actor);
            if (!opened.Success) return Answer(opened);
            draft = opened;
        }
        if (ParseOrNull(draft.Value!.PayloadJson) is not JsonObject root) return (false, "The draft is not a JSON object.");
        JsonObject? published = null;
        if (withPublished && found.PublishedVersion is { } version && await definitions.GetVersionAsync(found.Id, version) is { Success: true } shown)
            published = ParseOrNull(shown.Value!.PayloadJson) as JsonObject;
        string? problem;
        if (held is not null && DefinitionSections.IsSectioned(found.Kind, root))
        {
            var shownHeld = HeldOf(held, found.Kind, published);
            problem = DefinitionSections.Edit(held.ContainerKind, held.ContainerKey, root, held.Definition.Kind, held.Definition.Key, flat => change(flat, shownHeld));
        }
        else problem = change(root, published);
        if (problem != null) return (false, problem);
        return Answer(await definitions.SaveDraftAsync(found.Id, root.ToJsonString(), summary, draft.Value.Info.Revision, actor));
    }

    internal static (bool Success, string? Error) Answer<T>(DefinitionOutcome<T> outcome)
    {
        if (outcome.Success) return (true, null);
        var first = outcome.Errors?.FirstOrDefault();
        return (false, first is null ? outcome.Code ?? "The definition could not be saved." : $"{first.Pointer} {first.Message}".Trim());
    }

    // ------------------------------------------------------------------ values

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string? Str(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    internal static bool Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>A switch or a yes/no text of a form: true, on, yes or 1.</summary>
    internal static bool IsOn(string? value) => Clean(value)?.ToLowerInvariant() is "true" or "on" or "yes" or "1";

    internal static JsonNode? ParseOrNull(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }

    internal static (string En, string Fa) Texts(JsonNode? node) => node is JsonObject o ? (Str(o["en"]) ?? "", Str(o["fa"]) ?? "") : (Str(node) ?? "", Str(node) ?? "");

    /// <summary>A label: the title in the language asked (fa or en; the other one when it is missing) and the slug.</summary>
    internal static string Label(string slug, JsonNode? title, string? culture)
    {
        var (en, fa) = Texts(title);
        var text = (culture ?? "").StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? (fa.Length > 0 ? fa : en) : (en.Length > 0 ? en : fa);
        return text.Length == 0 ? slug : $"{text} ({slug})";
    }

    /// <summary>A value as the text of a form field or a grid cell: a text as it is, anything else as JSON; nothing as the empty text.</summary>
    internal static string Show(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => node.ToJsonString(),
    };

    internal static string Join(JsonNode? node) => node is JsonArray a ? string.Join(", ", a.Select(Str).OfType<string>()) : Str(node) ?? "";

    private static string Size(JsonObject o)
    {
        if (o["maxLength"] is JsonValue m) return m.ToJsonString();
        if (o["precision"] is JsonValue p) return p.ToJsonString() + (o["scale"] is JsonValue s ? "," + s.ToJsonString() : "");
        return "";
    }

    private static string? SetInt(JsonObject target, string name, string? text, int min, int max)
    {
        var value = Clean(text);
        if (value is null) { target.Remove(name); return null; }
        if (!int.TryParse(FormDigits(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < min || n > max) return $"{name} is a whole number from {min} to {max}.";
        target[name] = n;
        return null;
    }

    /// <summary>The default of a field in its type: a number for number and decimal, true or false for bool, a text otherwise; empty removes it.</summary>
    private static string? SetDefault(JsonObject field, string type, string? text)
    {
        var value = Clean(text);
        if (value is null) { field.Remove("default"); return null; }
        switch (type)
        {
            case "number" or "decimal":
                if (!decimal.TryParse(FormDigits(value), NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return $"The default '{value}' is not a number (digits and a dot).";
                field["default"] = n == decimal.Truncate(n) && n >= long.MinValue && n <= long.MaxValue ? JsonValue.Create((long)n) : JsonValue.Create(n);
                return null;
            case "bool":
                var b = value.ToLowerInvariant() switch { "true" or "yes" or "1" => (bool?)true, "false" or "no" or "0" => false, _ => null };
                if (b is null) return $"The default '{value}' is not yes or no (true or false).";
                field["default"] = b.Value;
                return null;
            default:
                field["default"] = value;
                return null;
        }
    }

    /// <summary>A list of role names from a comma separated text (empty removes it).</summary>
    internal static string? SetRoles(JsonObject target, string name, string? text)
    {
        var roles = (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if (roles.Count == 0) { target.Remove(name); return null; }
        if (roles.Count > MaxRoles || roles.Any(r => r.Length > 256)) return $"{name} names at most {MaxRoles} roles.";
        target[name] = new JsonArray(roles.Select(r => (JsonNode?)JsonValue.Create(r)).ToArray());
        return null;
    }

    /// <summary>Persian and Arabic-Indic digits as ASCII digits.</summary>
    private static string FormDigits(string s)
    {
        var chars = s.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (chars[i] is >= '۰' and <= '۹') chars[i] = (char)('0' + chars[i] - '۰');
            else if (chars[i] is >= '٠' and <= '٩') chars[i] = (char)('0' + chars[i] - '٠');
        return new string(chars);
    }
}
