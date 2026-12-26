using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>The kinds that can be stored today (ADR-0011). More kinds are added by registering another <see cref="IDefinitionKind"/>.</summary>
public static class DefinitionKindExtensions
{
    public static IServiceCollection AddPemsDefinitionKinds(this IServiceCollection services)
    {
        services.AddSingleton<IDefinitionKind, FormDefinitionKind>();
        services.AddSingleton<IDefinitionKind, PageDefinitionKind>();
        services.AddSingleton<IDefinitionKind, LayoutDefinitionKind>();
        // SCRUM-1250 (X2): the list view and the theme kinds (SCRUM-451) are no longer offered: nothing read them; a stored row of them stays, is not served and is named at start
        // SCRUM-437: data sources and actions as definitions; the providers and handlers are registered code, named by the definitions
        services.AddSingleton<IDefinitionKind, DataSourceDefinitionKind>();
        services.AddSingleton<IDefinitionKind, ActionDefinitionKind>();
        // SCRUM-768: the route table (a URL pattern to a generic host), asked only when no controller answered
        services.AddSingleton<IDefinitionKind, RouteDefinitionKind>();
        // SCRUM-589: components as definitions (a parameterized fragment of registered components; a page template or an inline component)
        services.AddSingleton<IDefinitionKind, ComponentDefinitionKind>();
        // SCRUM-590: the menu as a definition (shipped by the migrator feed, synced into the sidebar table with its ownership rule)
        services.AddSingleton<IDefinitionKind, PEMS.Web.Navigation.MenuDefinitionKind>();
        // SCRUM-516: shipped reference data (lookups, templates, numbering) with an owner per list and per row
        services.AddSingleton<IDefinitionKind, PEMS.Application.Definitions.ReferenceDataKind>();
        // SCRUM-34/38 (ADR-0017): the records of a module as a definition (a real table in schema mod, created and extended at start)
        services.AddSingleton<IDefinitionKind, RecordTypeKind>();
        // SCRUM-1000 (ADR-0017): the permissions, roles and default grants of a module as a definition
        services.AddSingleton<IDefinitionKind, PermissionSetKind>();
        // SCRUM-999 (ADR-0017): the process of a module (the shipped workflow document as a definition)
        services.AddSingleton<IDefinitionKind, WorkflowDefinitionKind>();
        // SCRUM-1030: the on/off switch of a module (module/core/{module}.json)
        services.AddSingleton<IDefinitionKind, ModuleDefinitionKind>();
        // SCRUM-1252 (redesign SCRUM-1250): the model (its table [module].[model] made by ModelSchemaApplier) and the screen, two of the four kinds; module and workflow are above
        services.AddSingleton<IDefinitionKind, ModelDefinitionKind>();
        services.AddSingleton<IDefinitionKind, ScreenDefinitionKind>();
        services.AddScoped<RouteTable>();
        // SCRUM-1236: the standard actions of a record type come from the record type and its form
        services.AddScoped<ActionConventions>();
        // posted values of a stored form are cleaned before use: rich-text HTML sanitized, undeclared names dropped (SCRUM-59)
        services.AddScoped<FormValueSanitizer>();
        return services;
    }

    internal static string Pointer(string jsonPath)
    {
        // "$.fields[0].name" -> "/fields/0/name"
        var p = jsonPath.TrimStart('$').Replace("[", "/").Replace("]", "").Replace('.', '/');
        return p.Length == 0 ? "" : (p.StartsWith('/') ? p : "/" + p);
    }
}

/// <summary>A form is the <see cref="FormDefinition"/> record as JSON; unknown properties are rejected.</summary>
public sealed class FormDefinitionKind(OperationReader? reader = null) : IDefinitionKind
{
    private static readonly JsonSerializerOptions Strict = new(PemsJson.Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public string Key => "form";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        // SCRUM-1225: a form with modes is checked as the form of each mode (the modes themselves first, as a shape)
        if (ModesOf(payloadJson) is not { } node) return ValidateOne(payloadJson);
        var errors = FormModes.CheckShape(node).Select(e => new DefinitionFieldError(e.Pointer, "invalid-mode", "Def_Err_Form", e.Message)).ToList();
        if (errors.Count > 0) return errors;
        var seen = new HashSet<DefinitionFieldError>();
        foreach (var mode in FormModes.Offered(node))   // SCRUM-1270: a mode the form does not offer is not checked
            foreach (var e in ValidateOne(FormModes.Apply(node, mode).ToJsonString()))
                if (seen.Add(e)) errors.Add(e with { Message = $"({mode}) {e.Message}" });
        return errors;
    }

    /// <summary>SCRUM-1225: the parsed payload when it has modes; null for a plain form (or one that is not JSON, which the plain check reports).</summary>
    private static System.Text.Json.Nodes.JsonNode? ModesOf(string payloadJson)
    {
        try { var node = System.Text.Json.Nodes.JsonNode.Parse(payloadJson); return FormModes.HasModes(node) || node is System.Text.Json.Nodes.JsonObject o && o.ContainsKey(FormModes.Property) ? node : null; }
        catch (JsonException) { return null; }
    }

    private IReadOnlyList<DefinitionFieldError> ValidateOne(string payloadJson)
    {
        FormDefinition? form;
        try { form = JsonSerializer.Deserialize<FormDefinition>(payloadJson, Strict); }
        catch (JsonException ex)
        {
            return new[] { new DefinitionFieldError(DefinitionKindExtensions.Pointer(ex.Path ?? "$"), "invalid-form", "Def_Err_Form", ex.Message) };
        }
        if (form is null) return new[] { new DefinitionFieldError("", "invalid-form", "Def_Err_Form", "The form is empty.") };

        var errors = new List<DefinitionFieldError>();
        if (form.Fields.Count == 0 && string.IsNullOrWhiteSpace(form.ActionKey)) errors.Add(new("/fields", "required", "Def_Err_FormFields", "A form needs at least one field."));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < form.Fields.Count; i++)
            if (!seen.Add(form.Fields[i].Name))
                errors.Add(new($"/fields/{i}/name", "duplicate", "Def_Err_FormFieldDuplicate", $"The field name '{form.Fields[i].Name}' is used twice."));
        if (form.Variant is not null && !ComponentLook.IsValid(form.Variant)) errors.Add(new("/variant", "pattern", "Def_Err_Pattern", ComponentLook.NameRule));   // SCRUM-936, Typed Baseline: the same name check as a component's variant (SCRUM-1024)
        if (form.Size is not null && !ComponentLook.IsValid(form.Size)) errors.Add(new("/size", "pattern", "Def_Err_Pattern", ComponentLook.NameRule));
        errors.AddRange(FormEngine.CheckDefinition(form));   // SCRUM-578: conditions, rules, messages and options are checked when the definition is loaded
        if (form.Load is { } load)
        {
            if (load.Source is not null)
            {
                // SCRUM-1250 (wave 2): a grid data source; an unknown one loads nothing and answers not found when the form is read
                if (!System.Text.RegularExpressions.Regex.IsMatch(load.Source, "^[a-z0-9][a-z0-9._-]{0,80}$") || load.Model is not null || load.Action is not null)
                    errors.Add(new("/load/source", "wrong-type", "Def_Err_Type", "load.source is the key of a grid data source, given without model and action."));
            }
            else if (string.IsNullOrWhiteSpace(load.Model) || string.IsNullOrWhiteSpace(load.Action)) errors.Add(new("/load", "required", "Def_Err_Required", "load names the model and the action of a read operation."));
            else if (reader is not null)
            {
                // the same check a data source gets: the operation exists, its arguments are its parameters, their sources are param:, literal: or context:
                var parameters = new System.Text.Json.Nodes.JsonObject { ["model"] = load.Model, ["action"] = load.Action, ["args"] = new System.Text.Json.Nodes.JsonObject() };
                foreach (var (name, source) in load.Args ?? new Dictionary<string, string> { ["id"] = "param:id" }) ((System.Text.Json.Nodes.JsonObject)parameters["args"]!)[name] = source;
                errors.AddRange(reader.Validate(parameters).Select(e => e with { Pointer = "/load" + e.Pointer }));
            }
        }
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        // SCRUM-1225: a form with modes refers to what either mode refers to
        if (ModesOf(payloadJson) is { } node && FormModes.HasModes(node))
            return FormModes.Offered(node).SelectMany(m => ReferencesOne(FormModes.Apply(node, m).ToJsonString())).Distinct().ToList();   // SCRUM-1270: the modes it offers
        return ReferencesOne(payloadJson);
    }

    private static IReadOnlyList<DefinitionRef> ReferencesOne(string payloadJson)
    {
        try
        {
            var form = JsonSerializer.Deserialize<FormDefinition>(payloadJson, Strict);
            if (form is null) return Array.Empty<DefinitionRef>();
            var refs = form.Fields.Where(f => !string.IsNullOrEmpty(f.OptionsFrom)).Select(f => new DefinitionRef("data-source", f.OptionsFrom!, "options")).ToList();
            if (!string.IsNullOrEmpty(form.ActionKey)) refs.Add(new DefinitionRef("action", form.ActionKey, "submits"));
            foreach (var other in form.SubmitActions ?? []) refs.Add(new DefinitionRef("action", other.ActionKey, "submits"));
            foreach (var source in form.FieldsFrom?.Names?.Values ?? []) refs.Add(new DefinitionRef("data-source", source, "options"));   // SCRUM-1268
            return refs;
        }
        catch (JsonException) { return Array.Empty<DefinitionRef>(); }
    }
}

/// <summary>
/// A page is a layout of regions holding component instances (ADR-0011 point 1 and 2): every instance names a registered component and its options
/// are checked against that component's manifest (#433).
/// </summary>
public sealed class PageDefinitionKind : IDefinitionKind
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("page");
    /// <summary>The variables an expression of a page can read: the signed-in user, the request (culture, route values), the hydrated values of the page and the current item.</summary>
    internal static readonly string[] PageExpressionRoots = ["user", "request", "values", "item", "params"];

    /// <summary>SCRUM-1270: <c>permission</c> shows the instance only to a user who has that permission (as a page's own <c>permission</c>).</summary>
    private static readonly CatalogInputs AllowedInstance = CatalogInputs.Of("page.instance");

    /// <summary>SCRUM-1217: the group (settings or inputs) an error pointer into the merged options of a component belongs to, by its first segment.</summary>
    private static string GroupOf(string component, string pointer)
    {
        var first = pointer.TrimStart('/').Split('/')[0];
        return first.Length > 0 && PEMS.UI.Abstractions.ComponentSettings.IsSetting(component, first) ? PEMS.UI.Abstractions.ComponentSettings.SettingsKey : PEMS.UI.Abstractions.ComponentSettings.InputsKey;
    }

    private readonly IPemsComponentRegistry _registry;
    private readonly ComponentManifestCatalog _catalog;

    public PageDefinitionKind(IPemsComponentRegistry registry, ComponentManifestCatalog catalog)
    {
        _registry = registry;
        _catalog = catalog;
    }

    public string Key => "page";

    /// <summary>What a page says about itself besides its parts: address, access and frame.</summary>
    private static void ValidateHead(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root["route"] is { } route && !(route is JsonValue rv && rv.GetValueKind() == JsonValueKind.String)) errors.Add(new("/route", "wrong-type", "Def_Err_Type", "The route must be text."));
        if (root["permission"] is { } perm && !(perm is JsonValue pv && pv.GetValueKind() == JsonValueKind.String)) errors.Add(new("/permission", "wrong-type", "Def_Err_Type", "The permission must be text."));
        if (root[RowGrantOpenGate.Property] is { } grant && !(grant is JsonValue gv && gv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)gv)))
            errors.Add(new("/" + RowGrantOpenGate.Property, "wrong-type", "Def_Err_Type", "grant is the name of a row grant source: the page opens only for a user it grants a value (SCRUM-1312)."));
        if (root["context"] is { } contextNode && !(contextNode is JsonValue cxv && cxv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)cxv) && ((string)cxv!).Length <= 100))
            errors.Add(new("/context", "wrong-type", "Def_Err_Type", "context is a key of up to 100 characters: the topbar context button of the page asks the context drawer for it."));
        if (root["public"] is { } pub && pub.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) errors.Add(new("/public", "wrong-type", "Def_Err_Type", "public is true or false: a public page opens without signing in (the status page)."));
        if (root["frame"] is { } frame && !(frame is JsonValue fv && fv.GetValueKind() == JsonValueKind.String && (string?)fv is "card" or "showcase"))
            errors.Add(new("/frame", "invalid", "Def_Err_Type", "frame is card (a small card alone on the screen) or showcase (the card beside the product's name and features); left out, the page stands in the main frame."));
    }

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        var root = (JsonObject)JsonNode.Parse(payloadJson)!;
        foreach (var p in root) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a page."));
        if (root[PEMS.Application.Definitions.PageDetails.Property] is { } detailsNode) ValidateDetails(detailsNode, limits, errors);   // SCRUM-1241: the details page this list page holds
        if (root["layout"] is not JsonValue lv || lv.GetValueKind() != JsonValueKind.String || string.IsNullOrWhiteSpace((string?)lv))
            errors.Add(new("/layout", "required", "Def_Err_Required", "A page needs a layout key."));
        ValidateHead(root, errors);

        // SCRUM-589: a page may be a template (a component definition that supplies the regions) with its arguments; its own regions are added after the template's
        var template = root["template"] is JsonValue tv && tv.GetValueKind() == JsonValueKind.String ? (string?)tv : null;
        if (root["template"] is not null && string.IsNullOrWhiteSpace(template)) errors.Add(new("/template", "wrong-type", "Def_Err_Type", "template is the key of a component definition."));
        if (root["args"] is { } args && args is not JsonObject) errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args is an object."));
        if (root["args"] is not null && template is null) errors.Add(new("/args", "overlap", "Def_Err_Overlap", "args needs a template."));
        if (root["regions"] is null && template is not null) return errors;
        if (root["regions"] is not JsonObject regions) { errors.Add(new("/regions", "required", "Def_Err_Required", "A page needs regions (an object of instance lists) or a template.")); return errors; }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var (region, list) in regions)
        {
            if (list is not JsonArray items) { errors.Add(new($"/regions/{region}", "wrong-type", "Def_Err_Type", "A region is a list of component instances.")); continue; }
            for (var i = 0; i < items.Count; i++)
            {
                var at = $"/regions/{region}/{i}";
                if (++count > limits.MaxInstancesPerPage) { errors.Add(new("/regions", "too-many-instances", "Def_Err_TooMany", $"A page may hold at most {limits.MaxInstancesPerPage} component instances.")); return errors; }
                if (items[i] is not JsonObject inst) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A component instance is an object.")); continue; }
                foreach (var p in inst) if (!AllowedInstance.Contains(p.Key)) errors.Add(new(at + "/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a component instance."));

                var id = inst["id"] is JsonValue idv && idv.GetValueKind() == JsonValueKind.String ? (string?)idv : null;
                if (string.IsNullOrWhiteSpace(id)) errors.Add(new(at + "/id", "required", "Def_Err_Required", "An instance needs an id."));
                else if (!ids.Add(id)) errors.Add(new(at + "/id", "duplicate", "Def_Err_Duplicate", $"The instance id '{id}' is used twice on this page."));

                if (inst["permission"] is { } instPermission && !(instPermission is JsonValue ipv && ipv.GetValueKind() == JsonValueKind.String))
                    errors.Add(new(at + "/permission", "wrong-type", "Def_Err_Type", "The permission of an instance must be text."));   // SCRUM-1270

                var component = inst["component"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.String ? (string?)cv : null;
                if (string.IsNullOrWhiteSpace(component)) { errors.Add(new(at + "/component", "required", "Def_Err_Required", "An instance needs a component key.")); continue; }
                if (ComponentTemplate.IsDefinitionRef(component)) continue;   // a component definition (SCRUM-589): its arguments are checked when it is expanded
                if (!_registry.Keys.Contains(component, StringComparer.OrdinalIgnoreCase)) { errors.Add(new(at + "/component", "unknown-component", "Def_Err_UnknownComponent", $"'{component}' is not a registered component.")); continue; }

                // visible is an expression (ADR-0015): it must parse and read only the variables a page offers; checked at load, not at run time
                if (inst["visible"] is { } visible)
                {
                    if (visible is JsonValue vv && vv.GetValueKind() == JsonValueKind.String)
                    {
                        if (!PEMS.Application.Expressions.ExpressionCompiler.TryCompile((string)vv!, out _, out var ex, PageExpressionRoots))
                            errors.Add(new(at + "/visible", ex!.Code, "Def_Err_Expression", ex.Message));
                    }
                    else errors.Add(new(at + "/visible", "wrong-type", "Def_Err_Type", "visible is an expression (text)."));
                }
                PageBlocks.Check(inst["inputs"], at + "/inputs/blocks", errors);   // SCRUM-1385

                // SCRUM-944: the layout grid (col, row) and the card frame of a part
                if (inst["col"] is { } col)
                {
                    if (col is not JsonObject co || co.Count == 0) errors.Add(new(at + "/col", "wrong-type", "Def_Err_Type", "col is an object of widths: xs, sm, md, lg, xl, xxl."));
                    else
                        foreach (var (bp, width) in co)
                            if (!PageRenderer.ColWidths.Contains(bp)) errors.Add(new(at + "/col/" + bp, "unknown-property", "Def_Err_UnknownProperty", $"'{bp}' is not a breakpoint (xs, sm, md, lg, xl, xxl)."));
                            else if (!(width is JsonValue wv && (wv.TryGetValue<int>(out var w) && w is >= 1 and <= 12 || wv.GetValueKind() == JsonValueKind.String && (string?)wv is "auto" or "")))
                                errors.Add(new(at + "/col/" + bp, "invalid", "Def_Err_Type", "A width is 1 to 12, \"auto\" or \"\" (equal)."));
                }
                if (inst["row"] is { } rowStart && !(rowStart is JsonValue rsv && rsv.GetValueKind() == JsonValueKind.String && (string?)rsv == "new"))
                    errors.Add(new(at + "/row", "invalid", "Def_Err_Type", "row is \"new\": the part starts a new row."));
                if (inst["row"] is not null && inst["col"] is null) errors.Add(new(at + "/row", "overlap", "Def_Err_Overlap", "row needs col."));
                if (inst["card"] is { } cardNode)
                {
                    if (cardNode is not JsonObject cardObj) errors.Add(new(at + "/card", "wrong-type", "Def_Err_Type", "card is an object: { title }."));
                    else
                    {
                        foreach (var extra in cardObj.Select(x => x.Key).Where(k => k != "title")) errors.Add(new(at + "/card/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a card."));
                        if (cardObj["title"] is { } cardTitle && !(cardTitle is JsonValue ctv && ctv.GetValueKind() == JsonValueKind.String || cardTitle is JsonObject cto && cto.All(x => x.Value is JsonValue xv && xv.GetValueKind() == JsonValueKind.String)))
                            errors.Add(new(at + "/card/title", "wrong-type", "Def_Err_Type", "title is a text: { \"en\": ..., \"fa\": ... }."));
                    }
                }

                // SCRUM-600: bindings.record reads one row of a grid data source for a details part
                if (inst["bindings"] is { } bindings)
                {
                    if (bindings is not JsonObject bo) errors.Add(new(at + "/bindings", "wrong-type", "Def_Err_Type", "bindings is an object."));
                    else
                        foreach (var (bname, bnode) in bo)
                        {
                            if (bname == "matrix")
                            {
                                if (bnode is not JsonObject mx) { errors.Add(new(at + "/bindings/matrix", "wrong-type", "Def_Err_Type", "matrix is an object (source, rowField, columnField, valueField).")); continue; }
                                var msrc = mx["source"] is JsonValue ms && ms.GetValueKind() == JsonValueKind.String ? (string?)ms : null;
                                if (msrc is null || !System.Text.RegularExpressions.Regex.IsMatch(msrc, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/matrix/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                foreach (var need in new[] { "rowField", "columnField", "valueField" })
                                    if (!(mx[need] is JsonValue nv && nv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)nv))) errors.Add(new(at + "/bindings/matrix/" + need, "required", "Def_Err_Required", need + " names a row property."));
                                continue;
                            }
                            if (bname == "steps")
                            {
                                if (bnode is not JsonObject st) { errors.Add(new(at + "/bindings/steps", "wrong-type", "Def_Err_Type", "steps is an object (source, labelField, stateField).")); continue; }
                                var ssrc = st["source"] is JsonValue ss && ss.GetValueKind() == JsonValueKind.String ? (string?)ss : null;
                                if (ssrc is null || !System.Text.RegularExpressions.Regex.IsMatch(ssrc, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/steps/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                foreach (var need in new[] { "labelField", "stateField" })
                                    if (!(st[need] is JsonValue nv && nv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)nv))) errors.Add(new(at + "/bindings/steps/" + need, "required", "Def_Err_Required", need + " names a row property."));
                                continue;
                            }
                            if (bname == "navItems")
                            {
                                // SCRUM-845: the items of a nav rail from the rows of a grid data source (the tag rail with counts beside the folders)
                                if (bnode is not JsonObject ni) { errors.Add(new(at + "/bindings/navItems", "wrong-type", "Def_Err_Type", "navItems is an object (source, labelField, href, countField, keyField).")); continue; }
                                var nsrc = ni["source"] is JsonValue ns && ns.GetValueKind() == JsonValueKind.String ? (string?)ns : null;
                                if (nsrc is null || !System.Text.RegularExpressions.Regex.IsMatch(nsrc, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/navItems/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                if (!(ni["labelField"] is JsonValue nl && nl.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)nl))) errors.Add(new(at + "/bindings/navItems/labelField", "required", "Def_Err_Required", "labelField names the row property of the labels."));
                                if (!(ni["href"] is JsonValue nh && nh.GetValueKind() == JsonValueKind.String && ((string?)nh)!.StartsWith('/') && !((string?)nh)!.StartsWith("//", StringComparison.Ordinal))) errors.Add(new(at + "/bindings/navItems/href", "invalid", "Def_Err_Binding", "href is a path of this site; {field} is replaced by the value of the row."));
                                foreach (var extra in ni.Select(x => x.Key).Where(k => k is not ("source" or "labelField" or "href" or "countField" or "keyField" or "dotField" or "depthField" or "flagField" or "flagIcon"))) errors.Add(new(at + "/bindings/navItems/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a navItems binding."));
                                continue;
                            }
                            if (bname == "threadItems")
                            {
                                // SCRUM-845: the comments of a comments-thread from the rows of a grid data source (the conversation of a letter)
                                if (bnode is not JsonObject ti) { errors.Add(new(at + "/bindings/threadItems", "wrong-type", "Def_Err_Type", "threadItems is an object (source, authorField, textField, whenField, statusField, toneField, href, actionLabel).")); continue; }
                                var tsrc = ti["source"] is JsonValue ts && ts.GetValueKind() == JsonValueKind.String ? (string?)ts : null;
                                if (tsrc is null || !System.Text.RegularExpressions.Regex.IsMatch(tsrc, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/threadItems/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                foreach (var need in new[] { "authorField", "textField", "whenField" })
                                    if (!(ti[need] is JsonValue tnv && tnv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)tnv))) errors.Add(new(at + "/bindings/threadItems/" + need, "required", "Def_Err_Required", need + " names a row property."));
                                if (ti["href"] is { } th && !(th is JsonValue thv && thv.GetValueKind() == JsonValueKind.String && ((string?)thv)!.StartsWith('/') && !((string?)thv)!.StartsWith("//", StringComparison.Ordinal))) errors.Add(new(at + "/bindings/threadItems/href", "invalid", "Def_Err_Binding", "href is a path of this site; {field} is replaced by the value of the row."));
                                foreach (var extra in ti.Select(x => x.Key).Where(k => k is not ("source" or "authorField" or "textField" or "whenField" or "statusField" or "toneField" or "href" or "actionLabel"))) errors.Add(new(at + "/bindings/threadItems/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a threadItems binding."));
                                continue;
                            }
                            if (bname == "workflowHistory")
                            {
                                // SCRUM-1012 / SCRUM-1249: entries of a workflow-history timeline from a /d/ data source
                                if (bnode is not JsonObject wh) { errors.Add(new(at + "/bindings/workflowHistory", "wrong-type", "Def_Err_Type", "workflowHistory is an object (source).")); continue; }
                                var whsrc = wh["source"] is JsonValue whs && whs.GetValueKind() == JsonValueKind.String ? (string?)whs : null;
                                if (whsrc is null || !System.Text.RegularExpressions.Regex.IsMatch(whsrc, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/workflowHistory/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                foreach (var extra in wh.Select(x => x.Key).Where(k => k is not "source")) errors.Add(new(at + "/bindings/workflowHistory/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a workflowHistory binding."));
                                continue;
                            }
                            if (bname == "filterOptions")
                            {
                                if (bnode is not JsonArray fltList || fltList.Count == 0 || fltList.Count > 10) { errors.Add(new(at + "/bindings/filterOptions", "wrong-type", "Def_Err_Type", "filterOptions is a list of 1 to 10 { field, source, valueField, labelField, searched }.")); continue; }
                                for (var fltIndex = 0; fltIndex < fltList.Count; fltIndex++)
                                {
                                    var fltAt = at + "/bindings/filterOptions/" + fltIndex;
                                    if (fltList[fltIndex] is not JsonObject fltItem) { errors.Add(new(fltAt, "wrong-type", "Def_Err_Type", "A filter choice binding is an object.")); continue; }
                                    var fltSrc = fltItem["source"] is JsonValue fltSv && fltSv.GetValueKind() == JsonValueKind.String ? (string?)fltSv : null;
                                    if (fltSrc is null || !System.Text.RegularExpressions.Regex.IsMatch(fltSrc, "^/d/[a-z0-9][a-z0-9._-]*$")) errors.Add(new(fltAt + "/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                    if (fltItem["searched"] is { } fltSearched && !(fltSearched is JsonValue fltFlag && fltFlag.TryGetValue<bool>(out _))) errors.Add(new(fltAt + "/searched", "wrong-type", "Def_Err_Type", "searched is true or false."));
                                    foreach (var fltNeed in new[] { "field", "valueField" }.Where(n => string.IsNullOrWhiteSpace(KindChecks.Str(fltItem[n])))) errors.Add(new(fltAt + "/" + fltNeed, "required", "Def_Err_Required", fltNeed + " is required."));
                                }
                                continue;
                            }
                            if (bname == "fill") { FillBinding(bnode, at + "/bindings/fill", errors); continue; }
                            if (bname == "each")
                            {
                                // SCRUM-944: the part once per row of a grid data source; map feeds its options
                                if (bnode is not JsonObject ea) { errors.Add(new(at + "/bindings/each", "wrong-type", "Def_Err_Type", "each is an object (source, map, top, sort).")); continue; }
                                var esrc = ea["source"] is JsonValue es && es.GetValueKind() == JsonValueKind.String ? (string?)es : null;
                                if (esrc is null || !System.Text.RegularExpressions.Regex.IsMatch(esrc, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/each/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                if (!(ea["map"] is JsonObject em && em.Count > 0 && em.All(x => x.Value is JsonValue xv && xv.GetValueKind() == JsonValueKind.String))) errors.Add(new(at + "/bindings/each/map", "required", "Def_Err_Required", "map is an object: option name to row property or template."));
                                if (ea["top"] is { } etop && !(etop is JsonValue etv && etv.TryGetValue<int>(out var en) && en is >= 1 and <= 200)) errors.Add(new(at + "/bindings/each/top", "invalid", "Def_Err_Type", "top is 1 to 200."));
                                foreach (var extra in ea.Select(x => x.Key).Where(k => k is not ("source" or "map" or "top" or "sort"))) errors.Add(new(at + "/bindings/each/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of an each binding."));
                                continue;
                            }
                            if (bname == "chart")
                            {
                                if (bnode is not JsonObject ch) { errors.Add(new(at + "/bindings/chart", "wrong-type", "Def_Err_Type", "chart is an object (source, labelField, series).")); continue; }
                                var csrc = ch["source"] is JsonValue cs && cs.GetValueKind() == JsonValueKind.String ? (string?)cs : null;
                                if (csrc is null || !System.Text.RegularExpressions.Regex.IsMatch(csrc, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/chart/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                                if (ch["kind"] is JsonValue gk && gk.GetValueKind() == JsonValueKind.String && (string?)gk == "gauge")
                                {
                                    // SCRUM-944: a gauge reads one number of the first row
                                    if (!(ch["valueField"] is JsonValue gvf && gvf.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)gvf))) errors.Add(new(at + "/bindings/chart/valueField", "required", "Def_Err_Required", "A gauge needs valueField, the row property of its number."));
                                    continue;
                                }
                                if (ch["colors"] is { } cmap && !(cmap is JsonObject cmo && cmo.All(x => x.Value is JsonValue xv && xv.GetValueKind() == JsonValueKind.String && PageRenderer.ChartColor((string)xv!) is not null)))
                                    errors.Add(new(at + "/bindings/chart/colors", "invalid", "Def_Err_Type", "colors maps a label to primary, secondary, tertiary, positive, negative, warning, neutral or accent."));
                                if (!(ch["labelField"] is JsonValue lf && lf.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)lf))) errors.Add(new(at + "/bindings/chart/labelField", "required", "Def_Err_Required", "labelField names the row property of the labels."));
                                if (ch["series"] is not JsonArray sa || sa.Count == 0 || sa.Any(x => !(x is JsonObject xo && xo["field"] is JsonValue xf && xf.GetValueKind() == JsonValueKind.String))) errors.Add(new(at + "/bindings/chart/series", "required", "Def_Err_Required", "series is a list of { field, name, color }."));
                                continue;
                            }
                            if (bname != "record") { errors.Add(new(at + "/bindings/" + bname, "unknown-property", "Def_Err_UnknownProperty", $"'{bname}' is not a binding (record, chart, each, matrix, steps, filterOptions, navItems, threadItems, workflowHistory, fill)." )); continue; }
                            if (bnode is not JsonObject rec) { errors.Add(new(at + "/bindings/record", "wrong-type", "Def_Err_Type", "record is an object (source, idField, id).")); continue; }
                            var src = rec["source"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.String ? (string?)sv : null;
                            if (src is null || !System.Text.RegularExpressions.Regex.IsMatch(src, "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/bindings/record/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
                            var firstRow = rec["first"] is JsonValue fv0 && fv0.GetValueKind() == JsonValueKind.True;   // batch 5: the first row of the source needs no id
                            if (!firstRow && !(rec["idField"] is JsonValue iv && iv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)iv))) errors.Add(new(at + "/bindings/record/idField", "required", "Def_Err_Required", "idField names the row property of the id."));
                            if (!firstRow && !(rec["id"] is JsonValue idv2 && idv2.GetValueKind() == JsonValueKind.String)) errors.Add(new(at + "/bindings/record/id", "required", "Def_Err_Required", "id is text, usually {{params.id}}."));
                            if (rec["map"] is { } map && !(map is JsonObject mo && mo.All(m => m.Value is JsonValue mv && mv.GetValueKind() == JsonValueKind.String))) errors.Add(new(at + "/bindings/record/map", "wrong-type", "Def_Err_Type", "map is an object: option name to row property."));
                            RecordNumberText.Check(rec[RecordNumberText.Key], rec["map"], at + "/bindings/record", errors);   // SCRUM-1087
                            if (rec["showWhen"] is { } showWhen)
                            {
                                if (showWhen is JsonValue swv && swv.GetValueKind() == JsonValueKind.String)
                                {
                                    if (!PEMS.Application.Expressions.ExpressionCompiler.TryCompile((string)swv!, out _, out var swEx, PageRenderer.RecordExpressionRoots))
                                        errors.Add(new(at + "/bindings/record/showWhen", swEx!.Code, "Def_Err_Expression", swEx.Message));
                                }
                                else errors.Add(new(at + "/bindings/record/showWhen", "wrong-type", "Def_Err_Type", "showWhen is an expression (text) over record."));
                            }
                            // SCRUM-1185: "empty" sets inputs when the source has no row (a fa/en text, or a plain value), e.g. { "value": { "en": "No employee is linked.", "fa": ... } }
                            if (rec["empty"] is { } emptyNode)
                            {
                                if (emptyNode is not JsonObject emptyInputs || emptyInputs.Count == 0) errors.Add(new(at + "/bindings/record/empty", "wrong-type", "Def_Err_Type", "empty is an object: input name -> a fa/en text or a value, used when there is no row."));
                                else foreach (var (inputName, inputValue) in emptyInputs)
                                    if (inputValue is JsonObject) DataSourceDefinitionKind.CheckLabel(inputValue, at + "/bindings/record/empty/" + inputName, errors);
                                    else if (inputValue is not JsonValue) errors.Add(new(at + "/bindings/record/empty/" + inputName, "wrong-type", "Def_Err_Type", "An empty input is a fa/en text or a value."));
                            }
                            foreach (var extra in rec.Select(x => x.Key).Where(k => k is not ("source" or "idField" or "id" or "map" or "first" or "showWhen" or "empty" or RecordNumberText.Key))) errors.Add(new(at + "/bindings/record/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a record binding."));
                        }
                }

                // SCRUM-1217 (guideline 10 section 0.4a): a rendered component is name + settings + inputs; each option sits in its own group
                var wrongGroup = false;
                foreach (var group in new[] { PEMS.UI.Abstractions.ComponentSettings.SettingsKey, PEMS.UI.Abstractions.ComponentSettings.InputsKey })
                {
                    if (inst[group] is null) continue;
                    if (inst[group] is not JsonObject groupValues) { errors.Add(new(at + "/" + group, "wrong-type", "Def_Err_Type", $"The {group} are an object.")); wrongGroup = true; continue; }
                    foreach (var name in groupValues.Select(x => x.Key))
                        if (PEMS.UI.Abstractions.ComponentSettings.IsSetting(component, name) != (group == PEMS.UI.Abstractions.ComponentSettings.SettingsKey))
                            errors.Add(new(at + "/" + group + "/" + name, "wrong-group", "Def_Err_WrongGroup", $"'{name}' is {(group == PEMS.UI.Abstractions.ComponentSettings.SettingsKey ? "an input" : "a setting")} of {component}: write it under {(group == PEMS.UI.Abstractions.ComponentSettings.SettingsKey ? PEMS.UI.Abstractions.ComponentSettings.InputsKey : PEMS.UI.Abstractions.ComponentSettings.SettingsKey)}."));
                }
                if (wrongGroup) continue;
                var options = PEMS.UI.Abstractions.ComponentSettings.Options(inst);
                var supplied = new List<string>(); if (inst["bindings"] is JsonObject bnds) { if (bnds.ContainsKey("steps")) supplied.Add("steps"); if (bnds.ContainsKey("navItems")) supplied.Add("items"); if (bnds.ContainsKey("threadItems")) supplied.Add("comments"); if (bnds.ContainsKey("workflowHistory")) supplied.Add("entries"); if (bnds.ContainsKey("matrix")) { supplied.Add("rows"); supplied.Add("columns"); } if (bnds["each"]?["map"] is JsonObject eachMap) supplied.AddRange(eachMap.Select(x => x.Key.Split('.')[0])); if (bnds["fill"] is JsonObject fill) supplied.AddRange(KindChecks.Str(fill["into"]) is { } into ? [into] : _catalog.Get(component).Options.AsObject()["properties"] is JsonObject all ? all.Select(x => x.Key) : []); }
                foreach (var e in _catalog.Validate(component, options.ToJsonString(), supplied).Errors)
                    errors.Add(new(at + "/" + GroupOf(component, e.Pointer) + e.Pointer, e.Code, e.MessageKey, e.Message));
            }
        }
        return errors;
    }

    /// <summary>SCRUM-1419: <c>fill</c> names its source, and the list option its rows go into.</summary>
    private static void FillBinding(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject fill) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "fill is an object (source, into, top).")); return; }
        if (!System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(fill["source"]) ?? "", "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$")) errors.Add(new(at + "/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
        if (fill["into"] is { } into && string.IsNullOrWhiteSpace(KindChecks.Str(into))) errors.Add(new(at + "/into", "wrong-type", "Def_Err_Type", "into names a list option of the component."));
        foreach (var extra in fill.Select(x => x.Key).Where(k => k is not ("source" or "into" or "top"))) errors.Add(new(at + "/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a fill binding."));
    }

    /// <summary>SCRUM-1241: <c>details</c> is <c>{ title, description, payload }</c>; the payload is checked as a page of its own (it may not hold details again).</summary>
    private void ValidateDetails(JsonNode node, DefinitionLimits limits, List<DefinitionFieldError> errors)
    {
        const string at = "/details";
        if (node is not JsonObject block) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "details is an object: { title, description, payload }.")); return; }
        foreach (var p in block) if (!CatalogInputs.Of("page.details").Contains(p.Key)) errors.Add(new(at + "/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of details."));
        foreach (var name in new[] { "title", "description" })
            if (block[name] is { } text && !(text is JsonObject to && to.Count > 0 && to.All(x => x.Value is JsonValue xv && xv.GetValueKind() == JsonValueKind.String)))
                errors.Add(new(at + "/" + name, "wrong-type", "Def_Err_Type", name + " is a text: { \"en\": ..., \"fa\": ... }."));
        if (block["payload"] is not JsonObject payload) { errors.Add(new(at + "/payload", "required", "Def_Err_Required", "details needs the payload of the details page.")); return; }
        if (payload.ContainsKey(PEMS.Application.Definitions.PageDetails.Property)) { errors.Add(new(at + "/payload/details", "overlap", "Def_Err_Overlap", "A details page cannot hold details again.")); return; }
        foreach (var e in Validate(payload.ToJsonString(), limits)) errors.Add(e with { Pointer = at + "/payload" + e.Pointer });
    }

    private static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonValue v when v.GetValueKind() == JsonValueKind.String => [(string)v!],
        JsonObject o => o.SelectMany(p => Strings(p.Value)),
        JsonArray a => a.SelectMany(Strings),
        _ => []
    };

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => ReferencesOf(payloadJson);

    /// <summary>SCRUM-451: the references of a page payload (its layout, its template, the data sources and actions its parts use); static so the harness can read them without the component registry.</summary>
    public static IReadOnlyList<DefinitionRef> ReferencesOf(string payloadJson)
    {
        var refs = new List<DefinitionRef>();
        var root = (JsonObject)JsonNode.Parse(payloadJson)!;
        if (root[PEMS.Application.Definitions.PageDetails.Property] is JsonObject details && details["payload"] is JsonObject detailsPayload && !detailsPayload.ContainsKey(PEMS.Application.Definitions.PageDetails.Property))
            refs.AddRange(ReferencesOf(detailsPayload.ToJsonString()));   // SCRUM-1241: what the held details page uses
        if (root["layout"] is JsonValue layoutKey && layoutKey.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)layoutKey)) refs.Add(new DefinitionRef("layout", (string)layoutKey!, "frames"));
        if (root["template"] is JsonValue tpl && tpl.GetValueKind() == JsonValueKind.String) refs.Add(new DefinitionRef("component-definition", (string)tpl!, "templates"));
        // the /d/{key} urls in the arguments of a template are bindings too (the template puts them into a grid)
        if (root["args"] is JsonObject templateArgs)
            foreach (var text in Strings(templateArgs))
                if (System.Text.RegularExpressions.Regex.Match(text, "^/d/([a-z0-9][a-z0-9._-]*)(?:[?].*)?$") is { Success: true } am) refs.Add(new DefinitionRef("data-source", am.Groups[1].Value, "binds"));
        if (root["regions"] is JsonObject regions)
            foreach (var (_, list) in regions)
                if (list is JsonArray items)
                    foreach (var inst in items.OfType<JsonObject>())
                    {
                        if (inst["component"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.String)
                            refs.Add(ComponentTemplate.IsDefinitionRef((string)cv!) ? new DefinitionRef("component-definition", ComponentTemplate.KeyOf((string)cv!), "renders") : new DefinitionRef("component", (string)cv!, "renders"));
                        // SCRUM-437: the bindings of a component to stored definitions: an url "/d/{key}" reads a data source, an action-button runs an action
                        if (inst["bindings"] is JsonObject mbnd && mbnd["matrix"] is JsonObject mbrec && mbrec["source"] is JsonValue mbsv && mbsv.GetValueKind() == JsonValueKind.String
                            && System.Text.RegularExpressions.Regex.Match((string)mbsv!, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } mbm) refs.Add(new DefinitionRef("data-source", mbm.Groups[1].Value, "binds"));
                        if (inst["bindings"] is JsonObject cbnd && cbnd["chart"] is JsonObject cbrec && cbrec["source"] is JsonValue cbsv && cbsv.GetValueKind() == JsonValueKind.String
                            && System.Text.RegularExpressions.Regex.Match((string)cbsv!, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } cbm) refs.Add(new DefinitionRef("data-source", cbm.Groups[1].Value, "binds"));
                        if (inst["bindings"] is JsonObject bnd && bnd["record"] is JsonObject brec && brec["source"] is JsonValue bsv && bsv.GetValueKind() == JsonValueKind.String
                            && System.Text.RegularExpressions.Regex.Match((string)bsv!, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } bm) refs.Add(new DefinitionRef("data-source", bm.Groups[1].Value, "binds"));
                        if (PEMS.UI.Abstractions.ComponentSettings.Options(inst) is { Count: > 0 } options)
                        {
                            foreach (var text in Strings(options))
                                if (System.Text.RegularExpressions.Regex.Match(text, "^/d/([a-z0-9][a-z0-9._-]*)(?:[?].*)?$") is { Success: true } m) refs.Add(new DefinitionRef("data-source", m.Groups[1].Value, "reads"));
                            if ((string?)inst["component"] == "action-button" && options["action"] is JsonValue av && av.GetValueKind() == JsonValueKind.String) refs.Add(new DefinitionRef("action", (string)av!, "runs"));
                        }
                    }
        return refs;
    }
}
