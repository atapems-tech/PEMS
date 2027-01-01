using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// values.compute (a step): works out named values by expressions, so a later step reads step:{as}.{name} (a date a number of days after a posted date, a text
// built from the row an earlier record.read loaded, a choice between two texts). A value that cannot be worked out refuses the action (never a silent empty
// value).

public sealed class ValuesComputeStep(IConfiguration? configuration = null, IServiceScopeFactory? scopes = null,
    IEmailSender? mail = null) : DefinitionHandler(HandlerKey), IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "values.compute";
    public const int MaxValues = 30, MaxRefusals = 30, MaxExpression = 2000;
    public static readonly IReadOnlyCollection<string> Roots = ["values", "user", "site"];
    public const string SiteSection = "Letterhead";

    /// <summary>The <c>site</c> root: the organisation that runs the installation, from the letterhead settings of the server; a setting that is not made is an
    /// empty text.</summary>
    public static Dictionary<string, object?> Site(IConfiguration? configuration, IEmailSender? mail = null)
    {
        var section = configuration?.GetSection(SiteSection);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["name"] = section?["CompanyName"] ?? "", ["address"] = section?["Address"] ?? "", ["phone"] = section?["Phone"]
                ?? "", ["website"] = section?["Website"] ?? "",
            // the settings of the AI service are made (not that it answers)
            ["ai"] = !string.IsNullOrWhiteSpace(configuration?["Ollama:Url"]) && !string.IsNullOrWhiteSpace(configuration?["Ollama:Model"]),
            ["mail"] = mail is { IsEnabled: true },   // whether the mail sender of the server is switched on (what mail.check asks)
        };
    }

    private static JsonObject Texts(JsonObject? parameters) => parameters?["texts"] as JsonObject ?? [];

    private static JsonObject Values(JsonObject? parameters) => parameters?["values"] as JsonObject ?? [];

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters)
        => Values(parameters).Select(v => v.Key).Concat(Texts(parameters).Select(t => t.Key)).ToList();

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        CheckTexts(parameters, errors);
        // texts, refusals or the message of the action alone are a step too
        var alone = parameters?["texts"] is JsonObject { Count: > 0 and <= MaxValues } || parameters?["refuse"] is JsonArray { Count: > 0 }
            || parameters?["message"] is not null;
        if (parameters?["values"] is not JsonObject { Count: > 0 and <= MaxValues } values)
        {
            if (!alone || parameters?["values"] is not null)
                errors.Required("/values", $"values is an object of 1 to {MaxValues} names, each with an expression over values.");
        }
        else
            foreach (var (name, node) in values)
            {
                if (!RecordSql.IsName(name)) errors.InvalidName($"/values/{name}", "A value has a name of letters and digits.");
                Expression(node, $"/values/{name}", errors);
            }
        if (parameters?["message"] is { } message) DataSourceDefinitionPart.CheckLabel(message, "/message", errors);
        if (parameters?["refuse"] is not { } refuseNode) return;
        if (refuseNode is not JsonArray { Count: > 0 } refuse || refuse.Count > MaxRefusals || refuse.Any(r => r is not JsonObject))
            { errors.WrongType("/refuse", $"refuse is a list of 1 to {MaxRefusals} objects with when and message."); return; }
        for (var i = 0; i < refuse.Count; i++)
        {
            var rule = (JsonObject)refuse[i]!;
            Expression(rule["when"], $"/refuse/{i}/when", errors);
            if (rule["model"] is { } model && (Str(model) is not { } named || !RecordSql.IsModelKey(named, out _, out _)))
                errors.WrongType($"/refuse/{i}/model", "model is a model (module.slug).");
            if (rule["message"] is null) errors.Required($"/refuse/{i}/message", "A refusal has a message.");
            else RefusalTexts.Check(rule["message"], $"/refuse/{i}/message", Roots, errors);
        }
    }

    // texts in two languages, returned in the language of the user; a step with texts needs no values
    private static void CheckTexts(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["texts"] is not { } node) return;
        if (node is not JsonObject { Count: > 0 } texts || texts.Count > MaxValues)
            { errors.WrongType("/texts", $"texts is an object of 1 to {MaxValues} names, each with a text {{ fa, en }}."); return; }
        foreach (var (name, text) in texts)
        {
            if (!RecordSql.IsName(name)) errors.InvalidName($"/texts/{name}", "A text has a name of letters and digits.");
            else if (parameters["values"] is JsonObject named && named.ContainsKey(name))
                errors.Duplicate($"/texts/{name}", $"'{name}' is a value and a text.");
            if (text is not JsonObject) errors.WrongType($"/texts/{name}", "A text is { fa, en }.");
            else DataSourceDefinitionPart.CheckLabel(text, $"/texts/{name}", errors);
        }
    }

    private static void Expression(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (Str(node) is not { Length: > 0 and <= MaxExpression } source) errors.WrongType(at, "An expression over values is expected.");
        else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots))
            errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var notWorkedOut = ActionOutcome.Refused(EngineText("engine.valueCouldNotWorkedOut2"));
        var expressions = Values(invocation.Parameters).Select(v => Str(v.Value))
            .Concat((invocation.Parameters?["refuse"] as JsonArray ?? []).OfType<JsonObject>().Select(r => Str(r["when"]))).OfType<string>().ToList();
        var (user, permissions) = await UserAsync(expressions, invocation, ct);
        var returned = Texts(invocation.Parameters).ToDictionary(t => t.Key, t => (string?)(TextIn(t.Value, invocation.Culture) ?? ""), StringComparer.Ordinal);
        var values = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        foreach (var (name, text) in returned) values[name] = text;   // the conditions and values of the step may choose one of its texts
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal)
            { ["values"] = values, ["user"] = user, ["site"] = Site(configuration, mail) };
        var context = new ExpressionContext(roots, Clock.Now) { Permissions = permissions };
        try
        {
            foreach (var rule in (invocation.Parameters?["refuse"] as JsonArray ?? []).OfType<JsonObject>())
                if (ExpressionCompiler.Compile(Str(rule["when"]) ?? "", Roots).EvaluateCondition(context))
                    // The message may show a value of the step (what a step read is what the user may read): {name}, {root.name} or {= expression}, see
                    // RefusalTexts
                    return ActionOutcome.Refused(RefusalTexts.Fill(rule["message"]?.Deserialize<TranslatableText>(PemsJson.Options)
                        ?? RefusalTexts.NotPermitted,
                        roots, "values", type: await TitledAsync(Str(rule["model"]), ct)));

            foreach (var (name, node) in Values(invocation.Parameters))
            {
                var result = ExpressionCompiler.Compile(Str(node) ?? "", Roots).Evaluate(context);
                if (result is System.Collections.IEnumerable and not string) return notWorkedOut;
                returned[name] = EntityJson.Show(result);
            }
            var shown = invocation.Parameters?["message"]?.Deserialize<TranslatableText>(PemsJson.Options) is { } message
                ? RefusalTexts.Fill(message, invocation.Values.Where(v => !returned.ContainsKey(v.Key)).Concat(returned)
                    .ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal)) : null;
            return ActionOutcome.Done(shown, null, returned);
        }
        catch (ExpressionException broken) { BrokenConditions.Told(broken); return notWorkedOut; }
    }

    /// <summary>The model whose choices and statuses a refusal shows by their titles; without one the message shows the stored values.</summary>
    private async Task<RecordModel?> TitledAsync(string? model, CancellationToken ct)
    {
        if (model is null || scopes is null) return null;
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        return await new RecordModelRegistry(services.GetRequiredService<IDefinitionStore>()).GetAsync(model, ct) is { } type
            ? await RefusalTexts.TitledAsync(services, type, ct) : null;
    }

    private async Task<(Dictionary<string, object?> User, IReadOnlyCollection<string> Permissions)> UserAsync(IReadOnlyList<string> expressions,
        ActionInvocation invocation, CancellationToken ct)
    {
        var asked = HeldPermissions.AskedBy(expressions, Roots).ToList();
        if (scopes is null || asked.Count == 0 && !expressions.Any(x => x.Contains("user.", StringComparison.Ordinal)))
            return (new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = invocation.UserName, ["roles"] = invocation.Roles.ToList() }, []);
        using var scope = ActionScope.Open(scopes);
        var held = await HeldPermissions.OfAsync(scope.ServiceProvider, asked, invocation.Roles, ct);
        return (await RecordReadColumns.UserAsync(scope.ServiceProvider.GetRequiredService<PEMS.Persistence.Context.PEMSDbContext>(), invocation.UserName,
            invocation.Roles, expressions, ct), held);
    }
}
