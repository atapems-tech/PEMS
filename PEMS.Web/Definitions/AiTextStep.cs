using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.AI.Services;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1090 (batch B5): text.generate, a step that asks a named part of the AI engine (IAiPart, as answer.ask) for a text over the values of the step; what is done with the text is said by
// the steps after it.
//   { "as": "ai", "handler": "text.generate", "values": { "facts": "step:top.summary" }, "parameters": {
//       "part": "grounded-answer", "prompt": "Suggest up to 3 ... \n\n{facts}", "temperature": 0.7, "maxTokens": 400,
//       "noAnswer": { fa, en }, "failure": { fa, en } } }                 the refusal when the part gives no text, or cannot reach the engine ({detail})
// "optional": true (SCRUM-1374) does not refuse: text is then the text of noAnswer or failure, and answered is false (true when the part gave a text).
// It returns text, answered and model (the name of the model that answered). Name it before the steps that write: the wait for the engine is not a wait of a database transaction then.
public sealed class AiTextStep(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "text.generate";
    public const int MaxPrompt = 8000;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:text.generate");
    private static readonly Regex Slot = new(@"\{([a-z][A-Za-z0-9]*)\}", RegexOptions.Compiled);
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["text", "answered", "model"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("/prompt", "required", "Def_Err_Required", "text.generate needs part and prompt.")];
        foreach (var name in Properties.Unknown(parameters)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of text.generate."));
        if (EntityJson.Str(parameters["part"]) is not { Length: > 0 and <= 60 }) errors.Add(new("/part", "required", "Def_Err_Required", "part is the key of a named part of the AI engine (for example grounded-answer)."));
        if (EntityJson.Str(parameters["prompt"]) is not { Length: > 0 and <= MaxPrompt }) errors.Add(new("/prompt", "required", "Def_Err_Required", $"prompt is the wording (at most {MaxPrompt} characters), with {{value}} for a value of the step."));
        if (parameters["temperature"] is { } t && !(t is JsonValue tv && tv.TryGetValue<double>(out var temperature) && temperature is >= 0 and <= 1)) errors.Add(new("/temperature", "out-of-range", "Def_Err_Range", "temperature is a number from 0 to 1."));
        if (parameters["maxTokens"] is { } m && !(m is JsonValue mv && mv.TryGetValue<int>(out var tokens) && tokens is >= 16 and <= 4000)) errors.Add(new("/maxTokens", "out-of-range", "Def_Err_Range", "maxTokens is a whole number from 16 to 4000."));
        if (parameters["optional"] is { } optional && !(optional is JsonValue ov && ov.TryGetValue<bool>(out _))) errors.Add(new("/optional", "wrong-type", "Def_Err_Type", "optional is true or false."));
        foreach (var name in new[] { "noAnswer", "failure" }) if (parameters[name] is { } text) DataSourceDefinitionKind.CheckLabel(text, "/" + name, errors);
        return errors;
    }

    /// <summary>The prompt with each <c>{value}</c> filled in (a value the step was not given is empty).</summary>
    public static string Prompt(string wording, IReadOnlyDictionary<string, string?> values) => Slot.Replace(wording, m => values.GetValueOrDefault(m.Groups[1].Value) ?? "");

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var p = invocation.Parameters;
        if (p is null || EntityJson.Str(p["prompt"]) is not { } wording || scope.ServiceProvider.GetServices<IAiPart>().FirstOrDefault(part => part.Key == EntityJson.Str(p["part"])) is not { } named)
            return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        var result = await named.RunAsync(new AiPartInput(Prompt(wording, invocation.Values), p["temperature"] is JsonValue tv && tv.TryGetValue<double>(out var temperature) ? temperature : 0.2,
            p["maxTokens"] is JsonValue mv && mv.TryGetValue<int>(out var tokens) ? tokens : null), ct);
        if (result.Answer is { } answer) return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["text"] = answer, ["answered"] = "true", ["model"] = result.Model });
        var text = p[result.Unreachable ? "failure" : "noAnswer"]?.Deserialize<TranslatableText>(PemsJson.Options)
            ?? (result.Unreachable ? Msg("The AI engine is currently unreachable. {detail}", "در حال حاضر امکان ارتباط با موتور هوش مصنوعی وجود ندارد. {detail}") : Msg("No response was received from the AI engine.", "پاسخی از موتور هوش مصنوعی دریافت نشد."));
        var told = RefusalTexts.Fill(text, new Dictionary<string, object?>(StringComparer.Ordinal) { ["detail"] = result.FailureDetail ?? "" });
        return p["optional"] is JsonValue ov && ov.TryGetValue<bool>(out var optional) && optional
            ? ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["text"] = told.Resolve(CultureInfo.GetCultureInfo(invocation.Culture)), ["answered"] = "false", ["model"] = result.Model })
            : ActionOutcome.Refused(told);
    }
}
