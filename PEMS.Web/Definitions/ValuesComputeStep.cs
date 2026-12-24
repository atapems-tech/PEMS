using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): values.compute (a step): works out named values by expressions, so a later step reads step:{as}.{name} (a date a number of days after a posted date, a text
// built from the row an earlier record.read loaded, a choice between two texts). It reads and writes nothing.
//   { "as": "v", "handler": "values.compute",
//     "values": { "interval": "step:parent.interval-days", "actor": "context:employeeId" },
//     "parameters": {
//       "refuse": [ { "when": "isEmpty(values.actor)", "message": { "fa": "...", "en": "..." } } ],
//       "values": { "due": "isEmpty(values.interval) ? '' : addDays(values.date, number(values.interval))", "title": "'Check - ' + values.tag" } } }
// The first root is values: the posted values and the step's own values (so the result of an earlier step is read through the step's values). refuse (at most 30) is asked first: the first
// rule that holds refuses the action with its message ({name} in the message shows a value of the step). A value that cannot be worked out refuses the action (never a silent empty value). Every result is returned as text (a date as ISO
// text, a number without grouping, an empty result as an empty text). The step has no right of its own: the rights are those of the write steps of the action.
// The second root is user, the signed-in user as in a computed column (name, roles, id, employee ...; hasRole('X') and hasPermission('M.A') read it), so a refusal or a value may depend on who runs the action (the one who made the record may not approve it):
//   "refuse": [ { "when": "lower(values.maker) == lower(user.name) and !hasRole('Supervisor')", "message": { ... } } ]
// SCRUM-1350: texts (at most 20) are texts in two languages: each is returned in the language of the user who runs the action, as step:{as}.{name} (the wording of a message a later
// step fills and stores; a refusal text kept on a row):
//   "texts": { "subject": { "fa": "دعوت به {Number}", "en": "Invitation to {Number}" } }
// With texts or refuse, values may be left out. The third root is site: the organisation that runs this installation (name, address, phone, website; the letterhead settings of the server), so a
// text may carry its name: "values": { "company": "site.name" }. A setting that is not made reads as an empty text. site.ai is true when the settings of the AI service are made (SCRUM-1087). SCRUM-1364: site.mail is true while the mail sender of the server is on.
// SCRUM-1350: message, { fa, en } with {name} for a value of the step or one it worked out: when this is the last step of the action, the message is shown in place of the success text of the
// action (how many rows were written and how many were left out):
//   "message": { "fa": "{made} ردیف ساخته شد", "en": "{made} rows were made" }

public sealed class ValuesComputeStep(IConfiguration? configuration = null, IServiceScopeFactory? scopes = null, IEmailSender? mail = null) : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "values.compute";
    public const int MaxValues = 30, MaxRefusals = 30, MaxExpression = 2000;
    public static readonly IReadOnlyCollection<string> Roots = ["values", "user", "site"];
    public const string SiteSection = "Letterhead";

    /// <summary>SCRUM-1350: the <c>site</c> root: the organisation that runs the installation, from the letterhead settings of the server; a setting that is not made is an empty text.</summary>
    public static Dictionary<string, object?> Site(IConfiguration? configuration, IEmailSender? mail = null)
    {
        var section = configuration?.GetSection(SiteSection);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["name"] = section?["CompanyName"] ?? "", ["address"] = section?["Address"] ?? "", ["phone"] = section?["Phone"] ?? "", ["website"] = section?["Website"] ?? "",
            ["ai"] = !string.IsNullOrWhiteSpace(configuration?["Ollama:Url"]) && !string.IsNullOrWhiteSpace(configuration?["Ollama:Model"]),   // SCRUM-1087: the settings of the AI service are made (not that it answers)
            ["mail"] = mail is { IsEnabled: true },   // SCRUM-1364: whether the mail sender of the server is switched on (what mail.check asks)
        };
    }

    private static JsonObject Texts(JsonObject? parameters) => parameters?["texts"] as JsonObject ?? [];

    /// <summary>SCRUM-1350: the text of a <c>texts</c> entry in the language of the user (Persian for a Persian page, else English; the other one when it has none).</summary>
    public static string TextIn(JsonNode? text, string? culture)
        => ModuleSettings.Text(text, culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? "fa" : "en");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static JsonObject Values(JsonObject? parameters) => parameters?["values"] as JsonObject ?? [];

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => Values(parameters).Select(v => v.Key).Concat(Texts(parameters).Select(t => t.Key)).ToList();

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? [])
            if (!CatalogInputs.Of("action:values.compute").Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of values.compute."));
        // SCRUM-1350: texts in two languages, returned in the language of the user; a step with texts needs no values
        var hasTexts = false;
        if (parameters?["texts"] is { } textsNode)
        {
            if (textsNode is not JsonObject { Count: > 0 } texts || texts.Count > MaxValues) errors.Add(new("/texts", "wrong-type", "Def_Err_Type", $"texts is an object of 1 to {MaxValues} names, each with a text {{ fa, en }}."));
            else
            {
                hasTexts = true;
                foreach (var (name, text) in texts)
                {
                    if (!RecordSql.IsName(name)) errors.Add(new($"/texts/{name}", "invalid-name", "Def_Err_Key", "A text has a name of letters and digits."));
                    else if (parameters["values"] is JsonObject named && named.ContainsKey(name)) errors.Add(new($"/texts/{name}", "duplicate", "Def_Err_Duplicate", $"'{name}' is a value and a text."));
                    if (text is not JsonObject) errors.Add(new($"/texts/{name}", "wrong-type", "Def_Err_Type", "A text is { fa, en }."));
                    else DataSourceDefinitionKind.CheckLabel(text, $"/texts/{name}", errors);
                }
            }
        }
        // SCRUM-1350: a step that only refuses (a check of what the earlier steps returned) needs no values either
        if ((hasTexts || parameters?["refuse"] is JsonArray { Count: > 0 }) && parameters?["values"] is null) { }
        else if (parameters?["values"] is not JsonObject { Count: > 0 } values || values.Count > MaxValues)
            errors.Add(new("/values", "required", "Def_Err_Required", $"values is an object of 1 to {MaxValues} names, each with an expression over values."));
        else
            foreach (var (name, node) in values)
            {
                if (!RecordSql.IsName(name)) errors.Add(new($"/values/{name}", "invalid-name", "Def_Err_Key", "A value has a name of letters and digits."));
                Expression(node, $"/values/{name}", errors);
            }
        if (parameters?["message"] is { } message) DataSourceDefinitionKind.CheckLabel(message, "/message", errors);
        if (parameters?["refuse"] is { } refuseNode)
        {
            if (refuseNode is not JsonArray { Count: > 0 } refuse || refuse.Count > MaxRefusals || refuse.Any(r => r is not JsonObject))
                errors.Add(new("/refuse", "wrong-type", "Def_Err_Type", $"refuse is a list of 1 to {MaxRefusals} objects with when and message."));
            else
                for (var i = 0; i < refuse.Count; i++)
                {
                    var rule = (JsonObject)refuse[i]!;
                    Expression(rule["when"], $"/refuse/{i}/when", errors);
                    if (rule["message"] is null) errors.Add(new($"/refuse/{i}/message", "required", "Def_Err_Required", "A refusal has a message."));
                    else DataSourceDefinitionKind.CheckLabel(rule["message"], $"/refuse/{i}/message", errors);
                }
        }
        return errors;
    }

    private static void Expression(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(node) is not { Length: > 0 and <= MaxExpression } source) errors.Add(new(at, "wrong-type", "Def_Err_Type", "An expression over values is expected."));
        else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var notWorkedOut = ActionOutcome.Refused(TranslatableText.Of(("en", "The value could not be worked out."), ("fa", "مقدار محاسبه نشد.")));
        var expressions = Values(invocation.Parameters).Select(v => EntityJson.Str(v.Value)).Concat((invocation.Parameters?["refuse"] as JsonArray ?? []).OfType<JsonObject>().Select(r => EntityJson.Str(r["when"]))).OfType<string>().ToList();
        var (user, permissions) = await UserAsync(expressions, invocation, ct);
        var context = new ExpressionContext(new Dictionary<string, object?>
            { ["values"] = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal), ["user"] = user, ["site"] = Site(configuration, mail) }, DateTime.Now) { Permissions = permissions };
        try
        {
            foreach (var rule in (invocation.Parameters?["refuse"] as JsonArray ?? []).OfType<JsonObject>())
                if (ExpressionCompiler.Compile(EntityJson.Str(rule["when"]) ?? "", Roots).EvaluateCondition(context))
                    // the message may show a value of the step: {name} (a name of small letters and digits), as the refusal of a save rule shows a field (RecordWrites.Fill)
                    return ActionOutcome.Refused(RecordWrites.Fill(rule["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید.")),
                        invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal)));

            var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (name, node) in Values(invocation.Parameters))
            {
                var result = ExpressionCompiler.Compile(EntityJson.Str(node) ?? "", Roots).Evaluate(context);
                if (result is System.Collections.IEnumerable and not string) return notWorkedOut;
                returned[name] = EntityJson.Show(result);
            }
            foreach (var (name, text) in Texts(invocation.Parameters)) returned[name] = TextIn(text, invocation.Culture);   // SCRUM-1350
            var shown = invocation.Parameters?["message"]?.Deserialize<TranslatableText>(PemsJson.Options) is { } message
                ? RecordWrites.Fill(message, invocation.Values.Where(v => !returned.ContainsKey(v.Key)).Concat(returned).ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal)) : null;
            return ActionOutcome.Done(shown, null, returned);
        }
        catch (ExpressionException) { return notWorkedOut; }
    }

    private async Task<(Dictionary<string, object?> User, IReadOnlyCollection<string> Permissions)> UserAsync(IReadOnlyList<string> expressions, ActionInvocation invocation, CancellationToken ct)
    {
        var asked = expressions.SelectMany(x => ExpressionCompiler.TryCompile(x, out var e, out _, Roots) ? e!.Permissions : []).Distinct(StringComparer.Ordinal).ToList();
        if (scopes is null || asked.Count == 0 && !expressions.Any(x => x.Contains("user.", StringComparison.Ordinal)))
            return (new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = invocation.UserName, ["roles"] = invocation.Roles.ToList() }, []);
        using var scope = ActionScope.Open(scopes);
        var held = new List<string>();
        foreach (var permission in asked) if (await scope.ServiceProvider.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, invocation.Roles, ct)) held.Add(permission);
        return (await RecordReadColumns.UserAsync(scope.ServiceProvider.GetRequiredService<PEMS.Persistence.Context.PEMSDbContext>(), invocation.UserName, invocation.Roles, expressions, ct), held);
    }
}
