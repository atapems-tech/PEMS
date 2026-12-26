using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Validation;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-578 (#578, ADR-0014): the form engine. A form is a definition; this class is everything that is decided about it at run time and nothing else: which fields are visible, required or read
// only (conditions in the expression language, ADR-0015), whether the posted values are valid (built-in checks, the field rules and the form rules, every message in both languages from the
// definition), and the cleaned values the action receives. The server is the authority; the browser (pems-form-rules.js) only repeats the same conditions so the form reacts while typing.

/// <summary>What the form needs to know about the request to evaluate its conditions.</summary>
public sealed record FormRequestContext(string Culture, string Key, IReadOnlyCollection<string> Roles, string? UserName);

/// <summary>The state of one field after the conditions were evaluated for the current values.</summary>
public sealed record FieldCondition(bool Visible, bool Required, bool ReadOnly, bool SlugFrozen = false);

/// <summary>The outcome of validating a post: errors by field, errors of the form as a whole, and the cleaned values (visible, writable fields only).</summary>
public sealed record FormValidation(IReadOnlyDictionary<string, TranslatableText> Errors, IReadOnlyList<TranslatableText> FormErrors, IReadOnlyDictionary<string, string?> Values)
{
    public bool IsValid => Errors.Count == 0 && FormErrors.Count == 0;
}

public static class FormEngine
{
    /// <summary>The variables an expression of a form may read.</summary>
    public static readonly string[] ExpressionRoots = ["values", "user", "request"];

    private static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(250);

    // ---- values as the expression language sees them -------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Persian and Arabic-Indic digits become ASCII digits, so a number typed in either way is the same number.</summary>
    public static string NormalizeDigits(string s) => FieldValidator.NormalizeDigits(s);

    public static bool TryNumber(string? raw, out decimal number) => FieldValidator.TryNumber(raw, out number);

    private static object? Typed(FieldDescriptor f, string? raw)
    {
        switch (f.Kind)
        {
            case FieldKind.Checkbox or FieldKind.Switch: return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
            case FieldKind.Number or FieldKind.Money: return TryNumber(raw, out var n) ? (double)n : null;
            default: return string.IsNullOrWhiteSpace(raw) ? null : raw;
        }
    }

    public static ExpressionContext Context(FormDefinition form, IReadOnlyDictionary<string, string?> raw, FormRequestContext request)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in form.Fields) values[f.Name] = Typed(f, raw.TryGetValue(f.Name, out var v) ? v : null);
        return new ExpressionContext(new Dictionary<string, object?>
        {
            ["values"] = values,
            ["user"] = new Dictionary<string, object?> { ["name"] = request.UserName, ["roles"] = request.Roles.ToList() },
            ["request"] = new Dictionary<string, object?> { ["culture"] = request.Culture, ["key"] = request.Key }
        }, DateTime.Today);
    }

    private static bool Holds(string? expression, ExpressionContext ctx, bool whenBroken = false)
    {
        if (string.IsNullOrWhiteSpace(expression)) return whenBroken;
        try { return ExpressionCompiler.Compile(expression, ExpressionRoots).EvaluateCondition(ctx); }
        catch (ExpressionException) { return whenBroken; }
    }

    // ---- conditions ----------------------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Visible, required and read only of every field for these values. A field without a condition keeps what its descriptor says.</summary>
    public static IReadOnlyDictionary<string, FieldCondition> Evaluate(FormDefinition form, IReadOnlyDictionary<string, string?> raw, FormRequestContext request)
    {
        var ctx = Context(form, raw, request);
        var result = new Dictionary<string, FieldCondition>(StringComparer.Ordinal);
        foreach (var f in form.Fields)
            result[f.Name] = new FieldCondition(
                Visible: string.IsNullOrWhiteSpace(f.Visible) || Holds(f.Visible, ctx),
                Required: f.Required || Holds(f.RequiredWhen, ctx),
                ReadOnly: f.ReadOnly || Holds(f.ReadOnlyWhen, ctx),
                SlugFrozen: f.SlugFrozen || Holds(f.SlugFrozenWhen, ctx));   // SCRUM-1265
        return result;
    }

    private static readonly Regex LocalHref = new(@"^/(?![/\\])[A-Za-z0-9\-._~/?&=%{}]*$", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9]*)\}", RegexOptions.Compiled);
    /// <summary>SCRUM-995: the rows of a form panel come from a data source of this host (<c>/d/{key}</c>, its grid query with <c>{value}</c>).</summary>
    private static readonly Regex PanelSource = new(@"^/d/[a-z0-9][a-z0-9._-]{0,80}(\?[A-Za-z0-9\-._~=&%:,{}]*)?$", RegexOptions.Compiled);
    private static readonly Regex ItemColumnKey = new("^[a-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled);
    private static readonly Regex PanelKey = new("^[a-z][a-z0-9-]{0,40}$", RegexOptions.Compiled);
    private static readonly Regex ItemName = new("^[A-Za-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled);

    /// <summary>SCRUM-845: the links of the form for these values: a link whose condition is false, or whose address names a field without a value, is left out; the others get the values (encoded) in their address.</summary>
    public static FormDefinition WithLinks(FormDefinition form, IReadOnlyDictionary<string, string?> raw, FormRequestContext request)
    {
        if (form.Links is not { Count: > 0 }) return form;
        var ctx = Context(form, raw, request);
        var shown = new List<FormLink>();
        foreach (var link in form.Links)
        {
            if (!string.IsNullOrWhiteSpace(link.Visible) && !Holds(link.Visible, ctx)) continue;
            var missing = false;
            var href = Placeholder.Replace(link.Href, m =>
            {
                var v = raw.TryGetValue(m.Groups[1].Value, out var x) ? x : null;
                if (string.IsNullOrWhiteSpace(v)) { missing = true; return ""; }
                return Uri.EscapeDataString(v.Trim());
            });
            if (!missing) shown.Add(link with { Href = href });
        }
        return form with { Links = shown };
    }

    /// <summary>The form as it is shown for these values: the required and read only flags the conditions gave, and the options the data sources resolved for this request.</summary>
    public static FormDefinition Effective(FormDefinition form, IReadOnlyDictionary<string, FieldCondition> conditions, IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> options)
        => form with
        {
            Fields = form.Fields.Select(f =>
            {
                var c = conditions.TryGetValue(f.Name, out var s) ? s : new FieldCondition(true, f.Required, f.ReadOnly, f.SlugFrozen);
                return f with { Required = c.Required, ReadOnly = c.ReadOnly, SlugFrozen = f.SlugFrozen || c.SlugFrozen, Options = options.TryGetValue(f.Name, out var o) ? o : f.Options };
            }).ToList()
        };

    // ---- messages -------------------------------------------------------------------------------------------------------------------------------------------------------------------

    private static TranslatableText Pick(TranslatableText? custom, TranslatableText builtIn) => custom is { IsEmpty: false } ? custom : builtIn;

    // ---- validation -----------------------------------------------------------------------------------------------------------------------------------------------------------------

    /// <param name="raw">The posted values by field name.</param>
    /// <param name="current">The stored values of the record (edit forms): a read-only field keeps its current value, a posted one is ignored.</param>
    public static FormValidation Validate(FormDefinition form, IReadOnlyDictionary<string, string?> raw, FormRequestContext request, IReadOnlyDictionary<string, string?>? current = null)
    {
        var conditions = Evaluate(form, raw, request);
        var ctx = Context(form, raw, request);
        var errors = new Dictionary<string, TranslatableText>(StringComparer.Ordinal);
        var cleaned = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var f in form.Fields)
        {
            var c = conditions[f.Name];
            if (!c.Visible) continue;   // a hidden field is not part of the post
            if (c.ReadOnly) { if (current is not null && current.TryGetValue(f.Name, out var kept)) cleaned[f.Name] = kept; continue; }

            raw.TryGetValue(f.Name, out var posted);
            var value = f.Kind is FieldKind.Password or FieldKind.RichText ? posted : posted?.Trim();
            if (f.Kind is FieldKind.Checkbox or FieldKind.Switch) value = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
            var empty = string.IsNullOrWhiteSpace(value) || (f.Kind is FieldKind.Checkbox or FieldKind.Switch && value == "false");
            cleaned[f.Name] = value;

            var m = f.Messages;
            TranslatableText? error = null;
            if (empty)
            {
                if (c.Required) error = Pick(m?.Required, ValidationMessages.Text(ConstraintCodes.Required));
            }
            else error = CheckValue(f, value!, m);

            if (error is null && !empty && f.Rules is { Count: > 0 })
                foreach (var rule in f.Rules)
                    if (!Holds(rule.Expression, ctx, whenBroken: false)) { error = rule.Message; break; }
            if (error is not null) errors[f.Name] = error;
        }

        var formErrors = new List<TranslatableText>();
        foreach (var rule in form.Rules ?? [])
        {
            if (Holds(rule.Expression, ctx, whenBroken: false)) continue;
            if (!string.IsNullOrEmpty(rule.Field) && form.Fields.Any(x => x.Name == rule.Field)) errors.TryAdd(rule.Field, rule.Message);
            else formErrors.Add(rule.Message);
        }
        return new FormValidation(errors, formErrors, cleaned);
    }

    // SCRUM-373: the built-in checks are the one validator of PEMS.Application (stable constraint codes); the form shows the first violation of the field, in the definition's own text when it has one.
    private static TranslatableText? CheckValue(FieldDescriptor f, string value, FieldMessages? m)
    {
        var first = FieldValidator.CheckValue(ToConstraints(f), value).FirstOrDefault();
        if (first is null) return null;
        var custom = first.Code switch
        {
            ConstraintCodes.MaxLength => m?.MaxLength,
            ConstraintCodes.MinLength => m?.MinLength,
            ConstraintCodes.NotANumber or ConstraintCodes.NotADate or ConstraintCodes.NotADateTime or ConstraintCodes.NotATime => m?.Invalid,
            ConstraintCodes.Min => m?.Min,
            ConstraintCodes.Max => m?.Max,
            ConstraintCodes.NotAllowed => m?.NotAllowed,
            ConstraintCodes.Pattern => m?.Pattern,
            _ => null,
        };
        return Pick(custom, ValidationMessages.Text(first.Code, first.Params));
    }

    /// <summary>What a form field accepts, as the validator sees it (the same constraints an entity column or an import column is checked with).</summary>
    public static FieldConstraints ToConstraints(FieldDescriptor f) => new()
    {
        Name = f.Name,
        Type = f.Kind switch
        {
            FieldKind.TextArea => FieldType.TextArea, FieldKind.Number => FieldType.Number, FieldKind.Date => FieldType.Date, FieldKind.DateTime => FieldType.DateTime, FieldKind.Select => FieldType.Select, FieldKind.Checkbox => FieldType.Checkbox,
            FieldKind.File => FieldType.File, FieldKind.RichText => FieldType.RichText, FieldKind.Password => FieldType.Password, FieldKind.Money => FieldType.Money, FieldKind.Time => FieldType.Time,
            FieldKind.Radio => FieldType.Radio, FieldKind.Switch => FieldType.Switch, FieldKind.Tags => FieldType.Tags, FieldKind.MultiSelect => FieldType.MultiSelect, _ => FieldType.Text,
        },
        Required = f.Required, MinLength = f.MinLength, MaxLength = f.MaxLength, Min = f.Min, Max = f.Max, Pattern = f.Pattern,
        Options = f.Options?.Select(o => o.Value).ToList(),
    };

    /// <summary>
    /// SCRUM-995 (baseline "register and next"): the address of the empty form for the next record after a submit action with <see cref="FormSubmitAction.Next"/>:
    /// the query the form was opened with, the kept fields' posted values in place of their own (a value of the query pre-fills the field of the same name),
    /// and never the record id.
    /// </summary>
    public static string NextAddress(string key, IEnumerable<KeyValuePair<string, string?>> query, FormSubmitAction action, IReadOnlyDictionary<string, string?> values)
    {
        var keep = new HashSet<string>(action.Keep ?? [], StringComparer.Ordinal);
        var next = query.Where(q => !keep.Contains(q.Key)).ToList();
        foreach (var name in action.Keep ?? [])
            if (values.TryGetValue(name, out var v) && !string.IsNullOrEmpty(v)) next.Add(new(name, v));
        return "/f/" + Uri.EscapeDataString(key) + Microsoft.AspNetCore.Http.QueryString.Create(next).ToUriComponent();
    }

    /// <summary>SCRUM-845 (F-g): the values the action gets: the valid values without the fields that only reopen the form (<see cref="FieldDescriptor.Reload"/>, a template picker).</summary>
    public static IReadOnlyDictionary<string, string?> ActionValues(FormDefinition form, IReadOnlyDictionary<string, string?> values)
    {
        var screenOnly = form.Fields.Where(f => f.Reload).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        return screenOnly.Count == 0 ? values : values.Where(v => !screenOnly.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
    }

    // ---- checks at load -------------------------------------------------------------------------------------------------------------------------------------------------------------

    // optionsArgs and searched say how a source of options is asked
    private static void CheckOptionsAsked(FieldDescriptor f, string at, List<DefinitionFieldError> errors)
    {
        var sourced = !string.IsNullOrEmpty(f.OptionsFrom) || f.OptionsSource is not null;
        if (f.Searched && (f.Kind is not (FieldKind.Select or FieldKind.MultiSelect) || !sourced || !string.IsNullOrEmpty(f.SearchSource) || !string.IsNullOrEmpty(f.DependsOn) || f.Ordered || f.Tree is not null))
            errors.Add(new(at + "/searched", "field-not-allowed", "Def_Err_Type", "searched belongs to a select or multiSelect field with optionsFrom or optionsSource, without searchSource, dependsOn, ordered and tree."));
        if (f.OptionsArgs is not { Count: > 0 } optionsArgs) return;
        if (!sourced) errors.Add(new(at + "/optionsArgs", "overlap", "Def_Err_Overlap", "optionsArgs needs optionsFrom or optionsSource."));
        foreach (var (argument, requestName) in optionsArgs)
            if (!Regex.IsMatch(argument, "^[A-Za-z][A-Za-z0-9]{0,40}$") || !Regex.IsMatch(requestName ?? "", "^[A-Za-z][A-Za-z0-9]{0,40}$")) errors.Add(new($"{at}/optionsArgs/{argument}", "pattern", "Def_Err_Pattern", "An argument and a request value are names of letters and digits."));
    }

    /// <summary>What is wrong with a form definition as a definition (not with a post): unknown kinds of rule, expressions that do not compile or read another variable, a missing translation, an unknown field in a rule, a pattern that is not a regular expression.</summary>
    public static IReadOnlyList<DefinitionFieldError> CheckDefinition(FormDefinition form)
    {
        var errors = new List<DefinitionFieldError>();
        var names = form.Fields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        if (form.Columns is < 1 or > 2) errors.Add(new("/columns", "range", "Def_Err_Range", "columns is 1 or 2."));
        var regions = new HashSet<string>(StringComparer.Ordinal);
        if (form.Layout is { } layout)
        {
            if (layout.Gap is < 0 or > 5) errors.Add(new("/layout/gap", "range", "Def_Err_Range", "gap is between 0 and 5."));
            if (layout.Breakpoint is not ("sm" or "md" or "lg" or "xl" or "xxl")) errors.Add(new("/layout/breakpoint", "pattern", "Def_Err_Pattern", "breakpoint is sm, md, lg, xl or xxl."));
            var spanTotal = 0;
            foreach (var (region, i) in layout.Regions.Select((x, i) => (x, i)))
            {
                var key = region.Key ?? "";
                if (!Regex.IsMatch(key, "^[a-z][a-z0-9-]{0,40}$")) errors.Add(new($"/layout/regions/{i}/key", "pattern", "Def_Err_Pattern", "A region key uses lowercase letters, digits and hyphens."));
                else if (!regions.Add(key)) errors.Add(new($"/layout/regions/{i}/key", "duplicate", "Def_Err_Duplicate", $"The region '{key}' is used twice."));
                if (region.Span is < 1 or > 12) errors.Add(new($"/layout/regions/{i}/span", "range", "Def_Err_Range", "span is between 1 and 12."));
                else spanTotal += region.Span;
            }
            if (layout.Regions.Count == 0) errors.Add(new("/layout/regions", "required", "Def_Err_Required", "A form layout needs at least one region."));
            if (spanTotal > 12) errors.Add(new("/layout/regions", "range", "Def_Err_Range", "The region spans of one row total at most 12."));
        }

        void Expr(string? source, string at)
        {
            if (string.IsNullOrWhiteSpace(source)) return;
            if (!ExpressionCompiler.TryCompile(source, out var compiled, out var ex, ExpressionRoots)) { errors.Add(new(at, ex!.Code, "Def_Err_Expression", ex.Message)); return; }
        }
        void Text(TranslatableText? text, string at)
        {
            if (text is null) return;
            if (text.MissingLanguages(["fa", "en"]).Count > 0) errors.Add(new(at, "missing-translation", "Def_Err_Translation", "A text needs both fa and en."));
        }
        void Rules(IReadOnlyList<FieldRule>? rules, string at)
        {
            for (var i = 0; i < (rules?.Count ?? 0); i++)
            {
                Expr(rules![i].Expression, $"{at}/{i}/expression");
                Text(rules[i].Message, $"{at}/{i}/message");
                if (rules[i].Field is { } rf && !names.Contains(rf)) errors.Add(new($"{at}/{i}/field", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{rf}'."));
            }
        }

        Text(form.SubmitConfirm, "/submitConfirm");
        if (form.AutoSave is { } auto)
        {
            Text(auto.Saved, "/autoSave/saved"); Text(auto.Failed, "/autoSave/failed");
            if (form.SubmitActions?.Any(a => a.Key == auto.Submit) != true) errors.Add(new("/autoSave/submit", "unknown-field", "Def_Err_UnknownField", $"autoSave.submit names a submit action of the form; '{auto.Submit}' is not one."));
            if (auto.Seconds is < 10 or > 600) errors.Add(new("/autoSave/seconds", "range", "Def_Err_Range", "autoSave.seconds is between 10 and 600."));
            if (auto.Flag is { } flagName && !names.Contains(flagName)) errors.Add(new("/autoSave/flag", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{flagName}'."));
        }
        for (var i = 0; i < (form.Links?.Count ?? 0); i++)
        {
            var link = form.Links![i];
            Text(link.Label, $"/links/{i}/label");
            Expr(link.Visible, $"/links/{i}/visible");
            if (!LocalHref.IsMatch(link.Href ?? "")) errors.Add(new($"/links/{i}/href", "pattern", "Def_Err_Pattern", "A form link is a local address (/...) and its placeholders are {field}."));
            else foreach (Match m in Placeholder.Matches(link.Href!))
                if (!names.Contains(m.Groups[1].Value)) errors.Add(new($"/links/{i}/href", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{m.Groups[1].Value}'."));
        }

        for (var i = 0; i < form.Fields.Count; i++)
        {
            var f = form.Fields[i];
            var at = $"/fields/{i}";
            Text(f.Label, at + "/label");
            Text(f.HelpText, at + "/helpText");
            Text(f.Placeholder, at + "/placeholder");
            Expr(f.Visible, at + "/visible"); Expr(f.RequiredWhen, at + "/requiredWhen"); Expr(f.ReadOnlyWhen, at + "/readOnlyWhen"); Expr(f.SlugFrozenWhen, at + "/slugFrozenWhen");
            Rules(f.Rules, at + "/rules");
            if (f.Rules?.Any(r => !string.IsNullOrEmpty(r.Field)) == true) errors.Add(new(at + "/rules", "field-not-allowed", "Def_Err_Type", "A field rule shows its message on the field itself; 'field' belongs to form rules."));
            foreach (var (k, t) in new (string, TranslatableText?)[] { ("required", f.Messages?.Required), ("maxLength", f.Messages?.MaxLength), ("minLength", f.Messages?.MinLength), ("pattern", f.Messages?.Pattern), ("min", f.Messages?.Min), ("max", f.Messages?.Max), ("invalid", f.Messages?.Invalid), ("notAllowed", f.Messages?.NotAllowed) })
                Text(t, $"{at}/messages/{k}");
            foreach (var (o, j) in (f.Options ?? []).Select((o, j) => (o, j))) Text(o.Label, $"{at}/options/{j}/label");
            if (f.Kind is FieldKind.Select or FieldKind.Radio or FieldKind.MultiSelect && (f.Options is null || f.Options.Count == 0) && string.IsNullOrEmpty(f.OptionsFrom) && f.OptionsSource is null && string.IsNullOrEmpty(f.SearchSource))
                errors.Add(new(at + "/options", "required", "Def_Err_Required", "A Select or Radio field needs options, optionsFrom, optionsSource or searchSource."));
            CheckOptionsAsked(f, at, errors);
            // SCRUM-845: a searched multiSelect may name optionsFrom: the known choices that label the chosen values (a prefilled recipient shows its name) and check the post
            if (!string.IsNullOrEmpty(f.SearchSource) && (f.Kind is not (FieldKind.Select or FieldKind.MultiSelect) || (f.Kind == FieldKind.Select && !string.IsNullOrEmpty(f.OptionsFrom)) || f.Options is { Count: > 0 }))
                errors.Add(new(at + "/searchSource", "overlap", "Def_Err_Overlap", "searchSource belongs to a select or multiSelect field and replaces options (a multiSelect may name optionsFrom for the labels of its chosen values)."));
            if (!string.IsNullOrEmpty(f.DependsOn) || !string.IsNullOrEmpty(f.DependsSource) || !string.IsNullOrEmpty(f.DependsArg))
            {
                if (f.Kind != FieldKind.Select || string.IsNullOrEmpty(f.DependsOn) || string.IsNullOrEmpty(f.DependsSource) || string.IsNullOrEmpty(f.DependsArg)) errors.Add(new(at + "/dependsOn", "field-not-allowed", "Def_Err_Type", "dependsOn, dependsSource and dependsArg belong together on a select field."));
                else if (!names.Contains(f.DependsOn) || f.DependsOn == f.Name) errors.Add(new(at + "/dependsOn", "unknown-field", "Def_Err_UnknownField", $"The form has no other field '{f.DependsOn}'."));
            }
            if (f.Ordered && (f.Kind != FieldKind.MultiSelect || !string.IsNullOrEmpty(f.SearchSource)))
                errors.Add(new(at + "/ordered", "field-not-allowed", "Def_Err_Type", "ordered belongs to a multiSelect field with options or optionsFrom."));
            if (!string.IsNullOrEmpty(f.SearchSource) && !Regex.IsMatch(f.SearchSource, "^[A-Za-z][A-Za-z0-9]{0,40}$"))
                errors.Add(new(at + "/searchSource", "pattern", "Def_Err_Pattern", "searchSource is the name of a search type (letters and digits)."));
            if (!string.IsNullOrEmpty(f.UploadUrl) && (f.Kind != FieldKind.RichText || !Regex.IsMatch(f.UploadUrl, "^/a/[a-z0-9][a-z0-9._-]{0,80}$")))
                errors.Add(new(at + "/uploadUrl", "pattern", "Def_Err_Pattern", "uploadUrl belongs to a richText field and is the address of an action: /a/{key}."));
            if (!string.IsNullOrEmpty(f.OptionsFrom) && f.Options is { Count: > 0 }) errors.Add(new(at + "/optionsFrom", "overlap", "Def_Err_Overlap", "A field takes its options from one place: options or optionsFrom, not both."));
            if (f.OptionsSource is not null)
            {
                if (f.Kind is not (FieldKind.Select or FieldKind.Radio or FieldKind.MultiSelect) || !string.IsNullOrEmpty(f.OptionsFrom) || f.Options is { Count: > 0 } || !string.IsNullOrEmpty(f.SearchSource))
                    errors.Add(new(at + "/optionsSource", "overlap", "Def_Err_Overlap", "optionsSource belongs to a select, radio or multiSelect field and replaces options and optionsFrom."));
                else if (f.OptionsSource["kind"]?.ToString() is not ("provider" or "static"))
                    errors.Add(new(at + "/optionsSource/kind", "pattern", "Def_Err_Pattern", "optionsSource is the payload of a data source: kind provider or static."));
            }
            if (f.MergeFields is { Count: > 0 })
            {
                if (f.Kind != FieldKind.RichText) errors.Add(new(at + "/mergeFields", "field-not-allowed", "Def_Err_Type", "mergeFields belong to a richText field."));
                foreach (var (m, j) in f.MergeFields.Select((m, j) => (m, j))) { Text(m.Label, $"{at}/mergeFields/{j}/label"); if (!Regex.IsMatch(m.Value ?? "", "^[A-Za-z][A-Za-z0-9_.]*$")) errors.Add(new($"{at}/mergeFields/{j}/value", "pattern", "Def_Err_Pattern", "A merge field name is a letter followed by letters, digits, dots or underscores.")); }
            }
            if (f.Span is { } span && (span < 1 || span > Math.Max(form.Columns, 1))) errors.Add(new(at + "/span", "range", "Def_Err_Range", "span is between 1 and the form's columns."));
            if (!string.IsNullOrEmpty(f.Pattern))
            {
                try { _ = new Regex(f.Pattern, RegexOptions.CultureInvariant, PatternTimeout); }
                catch (ArgumentException) { errors.Add(new(at + "/pattern", "invalid-pattern", "Def_Err_Pattern", "The pattern is not a regular expression.")); }
            }
            if (f.Min is { } lo && f.Max is { } hi && lo > hi) errors.Add(new(at + "/min", "range", "Def_Err_Range", "min is larger than max."));
            if (f.ItemRows is { } itemRows) ItemRows(f, itemRows, at + "/itemRows");
            if (f.Suggest is { } suggest) Suggest(f, suggest, at + "/suggest");
            if (f.Check is { } check) Check(f, check, at + "/check");
            if (f.Reload && (f.Kind != FieldKind.Select || !string.IsNullOrEmpty(f.DependsOn) || f.Hidden)) errors.Add(new(at + "/reload", "field-not-allowed", "Def_Err_Type", "reload belongs to a shown select field without dependsOn."));
        }
        // SCRUM-947: the source of a suggestion or a check is a data source of this host whose placeholders are {value} and fields of the form
        void WatchSource(string? source, string at)
        {
            if (!PanelSource.IsMatch(source ?? "")) { errors.Add(new(at, "pattern", "Def_Err_Pattern", "A suggestion or check reads a data source of this host: /d/{key} with its query; {value} takes the field's value, {name} another field.")); return; }
            foreach (Match m in Placeholder.Matches(source!))
                if (m.Groups[1].Value != "value" && !names.Contains(m.Groups[1].Value)) errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", $"The source names '{{{m.Groups[1].Value}}}', which is not a field of the form."));
        }
        void Suggest(FieldDescriptor f, FieldSuggest suggest, string at)
        {
            var onFirstLine = f.Kind == FieldKind.TextArea && suggest.FirstLine && f.ItemRows is null;   // R4: the first line of a plain text area
            if ((f.Kind != FieldKind.Text && !onFirstLine) || f.Hidden) errors.Add(new(at, "field-not-allowed", "Def_Err_Type", "suggest belongs to a shown text field, or to a text area (without item rows) with firstLine."));
            WatchSource(suggest.Source, at + "/source");
            if (suggest.Fill is not { Count: > 0 }) errors.Add(new(at + "/fill", "required", "Def_Err_Required", "suggest fills at least one field."));
            foreach (var (target, itemValue) in suggest.Fill ?? new Dictionary<string, string>())
                if (!names.Contains(target) || target == f.Name || !ItemName.IsMatch(itemValue ?? "")) errors.Add(new(at + "/fill", "unknown-field", "Def_Err_UnknownField", $"fill maps another field of the form ('{target}') to a value of the item."));
            if (suggest.LabelField is not null && !ItemName.IsMatch(suggest.LabelField)) errors.Add(new(at + "/labelField", "pattern", "Def_Err_Pattern", "labelField names a value of an item (letters and digits)."));
            Text(suggest.Ambiguous, at + "/ambiguous");
        }
        void Check(FieldDescriptor f, FieldCheck check, string at)
        {
            if (f.Hidden || f.Kind is not (FieldKind.Text or FieldKind.Number or FieldKind.Money or FieldKind.Date or FieldKind.Time or FieldKind.DateTime or FieldKind.Select)) errors.Add(new(at, "field-not-allowed", "Def_Err_Type", "check belongs to a shown text, number, date or select field."));
            WatchSource(check.Source, at + "/source");
            foreach (var (column, j) in (check.Columns ?? []).Select((x, j) => (x, j)))
                if (!ItemName.IsMatch(column ?? "")) errors.Add(new($"{at}/columns/{j}", "pattern", "Def_Err_Pattern", "A column names a value of an item (letters and digits)."));
            if (check.ToneField is not null && !ItemName.IsMatch(check.ToneField)) errors.Add(new(at + "/toneField", "pattern", "Def_Err_Pattern", "toneField names a value of an item (letters and digits)."));
            if (check.Tones is not null && (check.ToneField is null || check.Tones.Values.Any(t => t is not ("success" or "danger" or "warning" or "info"))))
                errors.Add(new(at + "/tones", "pattern", "Def_Err_Pattern", "tones map values of toneField to success, danger, warning or info."));
            Text(check.Found, at + "/found"); Text(check.Empty, at + "/empty");
        }
        // SCRUM-996: the columns of an item-rows textarea
        void ItemRows(FieldDescriptor f, FieldItemRows rows, string at)
        {
            if (f.Kind != FieldKind.TextArea) errors.Add(new(at, "field-not-allowed", "Def_Err_Type", "itemRows belongs to a textArea field."));
            if (rows.Columns is not { Count: > 0 and <= 8 }) errors.Add(new(at + "/columns", "range", "Def_Err_Range", "itemRows has 1 to 8 columns."));
            Text(rows.Add, at + "/add"); Text(rows.Remove, at + "/remove"); Text(rows.NotCatalogued, at + "/notCatalogued");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (column, j) in (rows.Columns ?? []).Select((x, j) => (x, j)))
            {
                var c = $"{at}/columns/{j}";
                Text(column.Label, c + "/label");
                if (!ItemColumnKey.IsMatch(column.Key ?? "")) errors.Add(new(c + "/key", "pattern", "Def_Err_Pattern", "A column key is a lowercase letter followed by letters and digits."));
                else if (!keys.Add(column.Key)) errors.Add(new(c + "/key", "duplicate", "Def_Err_FormFieldDuplicate", $"The column key '{column.Key}' is used twice."));
                if (column.Kind is not ("text" or "number" or "lookup" or "select")) errors.Add(new(c + "/kind", "pattern", "Def_Err_Pattern", "A column kind is text, number, lookup or select."));
                var lookup = column.Kind == "lookup";
                if (lookup && column.Source?.Contains("{q}", StringComparison.Ordinal) != true) errors.Add(new(c + "/source", "pattern", "Def_Err_Pattern", "A lookup column reads a data source of this host: /d/{key} with its query; {q} takes the typed text."));
                var read = lookup || column.Kind == "select" && column.Source is not null;   // SCRUM-1419: a select column has its options, or reads them from a source
                if (column.Kind == "select" && (column.Source is null) == (column.Options is not { Count: > 0 })) errors.Add(new(c + "/options", "required", "Def_Err_Required", "A select column has either options or a source."));
                if (column.Kind != "select" && column.Options is not null) errors.Add(new(c + "/options", "field-not-allowed", "Def_Err_Type", "options belong to a select column."));
                foreach (var (option, k) in (column.Options ?? []).Select((x, k) => (x, k))) Text(option.Label, $"{c}/options/{k}/label");
                if (read && !PanelSource.IsMatch(column.Source ?? "")) errors.Add(new(c + "/source", "pattern", "Def_Err_Pattern", "A column reads a data source of this host: /d/{key} with its query."));
                if (read && !ItemName.IsMatch(column.ValueField ?? "")) errors.Add(new(c + "/valueField", "pattern", "Def_Err_Pattern", "valueField names a value of an item (letters and digits)."));
                if (read && column.LabelField is not null && !ItemName.IsMatch(column.LabelField)) errors.Add(new(c + "/labelField", "pattern", "Def_Err_Pattern", "labelField names a value of an item (letters and digits)."));
                if (!read && (column.Source is not null || column.ValueField is not null || column.LabelField is not null) || !lookup && column.Fill is not null) errors.Add(new(c + "/source", "field-not-allowed", "Def_Err_Type", "source, valueField and labelField belong to a lookup or select column, fill to a lookup column."));
            }
            foreach (var (column, j) in (rows.Columns ?? []).Select((x, j) => (x, j)))
                foreach (var (target, itemValue) in column.Fill ?? new Dictionary<string, string>())
                    if (!keys.Contains(target) || target == column.Key || !ItemName.IsMatch(itemValue ?? "")) errors.Add(new($"{at}/columns/{j}/fill", "unknown-field", "Def_Err_UnknownField", $"fill maps another column of the field ('{target}') to a value of the item."));
        }

        Rules(form.Rules, "/rules");
        Text(form.Title, "/title");
        Text(form.PageTitle, "/pageTitle");
        Text(form.SubmitLabel, "/submitLabel");
        Text(form.CancelLabel, "/cancelLabel");
        if (form.CancelUrl is { } cancel && (!cancel.StartsWith('/') || cancel.StartsWith("//", StringComparison.Ordinal))) errors.Add(new("/cancelUrl", "pattern", "Def_Err_Pattern", "cancelUrl is a local path."));
        var sectioned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (section, i) in (form.Sections ?? []).Select((x, i) => (x, i)))
        {
            Text(section.Title, $"/sections/{i}/title"); Text(section.Description, $"/sections/{i}/description");
            if (!Regex.IsMatch(section.Key ?? "", "^[a-z][a-z0-9-]{0,40}$")) errors.Add(new($"/sections/{i}/key", "pattern", "Def_Err_Pattern", "A section key uses lowercase letters, digits and hyphens."));
            if (section.Columns is < 1 or > 2) errors.Add(new($"/sections/{i}/columns", "range", "Def_Err_Range", "columns is 1 or 2."));
            if (form.Layout is null && section.Region is not null) errors.Add(new($"/sections/{i}/region", "overlap", "Def_Err_Overlap", "region needs a form layout."));
            if (form.Layout is not null && (string.IsNullOrWhiteSpace(section.Region) || !regions.Contains(section.Region))) errors.Add(new($"/sections/{i}/region", "unknown-region", "Def_Err_UnknownField", $"The form layout has no region '{section.Region}'."));
            foreach (var field in section.Fields)
                if (!names.Contains(field)) errors.Add(new($"/sections/{i}/fields", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{field}'."));
                else if (!sectioned.Add(field)) errors.Add(new($"/sections/{i}/fields", "duplicate", "Def_Err_FormFieldDuplicate", $"The field '{field}' occurs in more than one section."));
        }
        // SCRUM-995: the side panel and save-and-next
        var panelKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (panel, i) in (form.Panels ?? []).Select((x, i) => (x, i)))
        {
            var at = $"/panels/{i}";
            Text(panel.Title, at + "/title"); Text(panel.Empty, at + "/empty");
            if (!PanelKey.IsMatch(panel.Key ?? "")) errors.Add(new(at + "/key", "pattern", "Def_Err_Pattern", "A panel key uses lowercase letters, digits and hyphens."));
            else if (!panelKeys.Add(panel.Key)) errors.Add(new(at + "/key", "duplicate", "Def_Err_FormFieldDuplicate", $"The panel key '{panel.Key}' is used twice."));
            var bound = form.Fields.FirstOrDefault(f => f.Name == panel.Field);
            if (bound is null) errors.Add(new(at + "/field", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{panel.Field}'."));
            if (panel.Kind == "files")
            {
                if (bound is not null && bound.Kind != FieldKind.File) errors.Add(new(at + "/field", "field-not-allowed", "Def_Err_Type", "A files panel shows the files of a file field."));
                if (panel.Source is not null || panel.LabelField is not null || panel.SubField is not null || panel.Href is not null) errors.Add(new(at + "/source", "field-not-allowed", "Def_Err_Type", "source, labelField, subField and href belong to a rows panel."));
            }
            else if (panel.Kind == "rows")
            {
                if (!PanelSource.IsMatch(panel.Source ?? "")) errors.Add(new(at + "/source", "pattern", "Def_Err_Pattern", "A rows panel reads a data source of this host: /d/{key} with its query; {value} takes the field's value."));
                if (!ItemName.IsMatch(panel.LabelField ?? "")) errors.Add(new(at + "/labelField", "pattern", "Def_Err_Pattern", "labelField names a value of a row (letters and digits)."));
                if (panel.SubField is not null && !ItemName.IsMatch(panel.SubField)) errors.Add(new(at + "/subField", "pattern", "Def_Err_Pattern", "subField names a value of a row (letters and digits)."));
                if (panel.Href is not null && !LocalHref.IsMatch(panel.Href)) errors.Add(new(at + "/href", "pattern", "Def_Err_Pattern", "A row link is a local address (/...) and its placeholders are {name} of a value of the row."));
            }
            else errors.Add(new(at + "/kind", "pattern", "Def_Err_Pattern", "A panel kind is files or rows."));
        }
        if (form.PanelsRegion is { } panelsRegion && (form.Layout is null || !regions.Contains(panelsRegion))) errors.Add(new("/panelsRegion", "unknown-region", "Def_Err_UnknownField", $"The form layout has no region '{panelsRegion}'."));
        if (form.PanelsRegion is not null && form.Panels is not { Count: > 0 }) errors.Add(new("/panelsRegion", "overlap", "Def_Err_Overlap", "panelsRegion needs panels."));
        foreach (var (submit, i) in (form.SubmitActions ?? []).Select((x, i) => (x, i)))
        {
            if (submit.Keep is { Count: > 0 } && !submit.Next) errors.Add(new($"/submitActions/{i}/keep", "overlap", "Def_Err_Overlap", "keep belongs to a submit action with next."));
            foreach (var kept in submit.Keep ?? [])
                if (!names.Contains(kept)) errors.Add(new($"/submitActions/{i}/keep", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{kept}'."));
                else if (form.Fields.First(f => f.Name == kept).Kind == FieldKind.File) errors.Add(new($"/submitActions/{i}/keep", "field-not-allowed", "Def_Err_Type", "A chosen file cannot be kept for the next form."));
        }
        return errors;
    }
}
