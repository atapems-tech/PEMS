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

public static partial class FormEngine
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
    public static IReadOnlyList<DefinitionFieldError> CheckDefinition(FormDefinition form) => new DefinitionCheck(form).Run();
}
