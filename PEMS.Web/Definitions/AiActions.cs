using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.AI.Services;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P23): answer.ask, a question answered by a named part of the AI engine from the text of one record.
//   { "kind": "handler", "handler": "answer.ask", "parameters": {
//       "part": "grounded-answer",                                   the named part (PEMS.AI, IAiPart)
//       "question": "question", "maxQuestion": 1000,                 the posted value with the question and its longest length
//       "context": { "recordType": "help.article", "match": { "code": "articleCode" }, "where": { "is-published": true },
//                    "text": "Help article: {code}\nTitle: {title}\nContent: {content}",   the content the answer is limited to ({field}; tags of a text are stripped)
//                    "missing": "No matching Help article was found for the given context.", "none": "No specific Help article is open right now; ..." },
//       "prompt": "You are ... Answer in {language} ...\n\nHELP CONTENT:\n{context}\n\nQUESTION:\n{question}",   the prompt wording, with {context}, {question} and {language}
//       "temperature": 0.2, "maxTokens": 300,
//       "empty": { fa, en },                                         the refusal of a blank question
//       "noAnswer": { fa, en }, "failure": { fa, en },               the answer when the part gives none, or cannot reach the engine ({detail})
//       "answer": { "title": { fa, en }, "label": { fa, en }, "note": { fa, en }, "backLabel": { fa, en }, "back": "/p/help-article-view?code={articleCode}", "backNone": "/p/help" } } }
// The context row is read under the model's read right and row access (a row the reader may not see is "missing"); without a posted match value the context is "none".
// The answer is shown once on the result page of an action (as a revealed value), with the way back.

public sealed class AiAskAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    /// <summary>The gate the surface asks: the read right of the model the context names (the run checks the same, then the row access).</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str((invocation.Parameters?["context"] as JsonObject)?["recordType"]) is not { } key) return true;
        using var scope = ActionScope.Open(scopes);
        return await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is not { } type || await RecordAccess.CanReadAsync(scope.ServiceProvider, type, invocation.Roles, ct);
    }

    public const string HandlerKey = "answer.ask";
    public const int DefaultMaxQuestion = 1000, MaxPrompt = 8000, MaxContext = 12000;
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "part", "question", "maxQuestion", "context", "prompt", "temperature", "maxTokens", "empty", "noAnswer", "failure", "answer" };
    private static readonly HashSet<string> ContextProperties = new(StringComparer.Ordinal) { "recordType", "match", "where", "text", "missing", "none" };
    private static readonly HashSet<string> AnswerProperties = new(StringComparer.Ordinal) { "title", "label", "note", "backLabel", "back", "backNone" };
    private static readonly Regex Slot = new(@"\{([A-Za-z][A-Za-z0-9-]*)\}", RegexOptions.Compiled);
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("", "required", "Def_Err_Required", "answer.ask needs part, question, context and prompt.")];
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of answer.ask."));
        if (EntityJson.Str(parameters["part"]) is not { Length: > 0 and <= 60 }) errors.Add(new("/part", "required", "Def_Err_Required", "part is the key of a named part of the AI engine (for example grounded-answer)."));
        if (EntityJson.Str(parameters["question"]) is not { Length: > 0 and <= 64 }) errors.Add(new("/question", "required", "Def_Err_Required", "question is the name of the posted value with the question."));
        if (parameters["maxQuestion"] is { } mq && !(mq is JsonValue mqv && mqv.TryGetValue<int>(out var max) && max is >= 1 and <= 4000)) errors.Add(new("/maxQuestion", "out-of-range", "Def_Err_Range", "maxQuestion is a whole number from 1 to 4000."));
        if (EntityJson.Str(parameters["prompt"]) is not { Length: > 0 and <= MaxPrompt } prompt || !prompt.Contains("{context}", StringComparison.Ordinal) || !prompt.Contains("{question}", StringComparison.Ordinal))
            errors.Add(new("/prompt", "required", "Def_Err_Required", $"prompt is the wording of the question to the AI engine (at most {MaxPrompt} characters), with {{context}} and {{question}} (and {{language}})."));
        if (parameters["temperature"] is { } t && !(t is JsonValue tv && tv.TryGetValue<double>(out var temperature) && temperature is >= 0 and <= 1)) errors.Add(new("/temperature", "out-of-range", "Def_Err_Range", "temperature is a number from 0 to 1."));
        if (parameters["maxTokens"] is { } mt && !(mt is JsonValue mtv && mtv.TryGetValue<int>(out var tokens) && tokens is >= 16 and <= 4000)) errors.Add(new("/maxTokens", "out-of-range", "Def_Err_Range", "maxTokens is a whole number from 16 to 4000."));
        foreach (var name in new[] { "empty", "noAnswer", "failure" }) if (parameters[name] is { } text) DataSourceDefinitionKind.CheckLabel(text, "/" + name, errors);
        if (parameters["context"] is not JsonObject context) errors.Add(new("/context", "required", "Def_Err_Required", "context is { recordType, match, where, text, missing, none }: the record whose text the answer is limited to."));
        else
        {
            foreach (var p in context) if (!ContextProperties.Contains(p.Key)) errors.Add(new("/context/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of context."));
            if (!RecordSql.IsTypeKey(EntityJson.Str(context["recordType"]))) errors.Add(new("/context/recordType", "required", "Def_Err_Required", "context.recordType is the key of a record type or the address of a model."));
            if (context["match"] is not JsonObject { Count: 1 } match || !RecordSql.IsName(match.First().Key) || EntityJson.Str(match.First().Value) is not { Length: > 0 })
                errors.Add(new("/context/match", "required", "Def_Err_Required", "context.match is one entry: a field of the record to the name of the posted value that finds it."));
            if (context["where"] is { } w && !RecordFilter.IsWhere(w)) errors.Add(new("/context/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
            if (EntityJson.Str(context["text"]) is not { Length: > 0 and <= MaxPrompt } text || !Slot.IsMatch(text)) errors.Add(new("/context/text", "required", "Def_Err_Required", "context.text is the content given to the AI engine, with {field} slots of the record."));
            foreach (var name in new[] { "missing", "none" }) if (context[name] is { } fallback && EntityJson.Str(fallback) is not { Length: > 0 and <= 1000 }) errors.Add(new("/context/" + name, "wrong-type", "Def_Err_Type", name + " is a text of at most 1000 characters."));
        }
        if (parameters["answer"] is not JsonObject answer) errors.Add(new("/answer", "required", "Def_Err_Required", "answer is { title, label, note, backLabel, back, backNone }: how the answer is shown."));
        else
        {
            foreach (var p in answer) if (!AnswerProperties.Contains(p.Key)) errors.Add(new("/answer/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of answer."));
            foreach (var name in new[] { "title", "label", "backLabel" })
                if (answer[name] is null) errors.Add(new("/answer/" + name, "required", "Def_Err_Required", name + " is a text in fa and en."));
                else DataSourceDefinitionKind.CheckLabel(answer[name], "/answer/" + name, errors);
            if (answer["note"] is { } note) DataSourceDefinitionKind.CheckLabel(note, "/answer/note", errors);
            foreach (var name in new[] { "back", "backNone" })
                if (answer[name] is { } back && (EntityJson.Str(back) is not { } path || !path.StartsWith('/') || path.StartsWith("//"))) errors.Add(new("/answer/" + name, "invalid-redirect", "Def_Err_Redirect", name + " is a path of this site."));
        }
        return errors;
    }

    /// <summary>The content of one record for the prompt: the text with each <c>{field}</c> filled in, tags stripped; cut at <see cref="MaxContext"/>.</summary>
    public static string ContextText(string template, IReadOnlyDictionary<string, object?> row)
    {
        var text = Slot.Replace(template, m => Tags.Replace(EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(m.Groups[1].Value))), " ").Trim());
        return text.Length > MaxContext ? text[..MaxContext] : text;
    }

    /// <summary>The prompt: the definition's wording with the content, the question and the language of the reader.</summary>
    public static string Prompt(string wording, string context, string question, string culture)
        => wording.Replace("{language}", culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? "Persian" : "English", StringComparison.Ordinal)
            .Replace("{context}", context, StringComparison.Ordinal).Replace("{question}", question, StringComparison.Ordinal);

    /// <summary>The way back: <c>back</c> with the posted values filled in when the context value was posted, else <c>backNone</c>.</summary>
    public static string? Back(JsonObject answer, bool hasContext, IReadOnlyDictionary<string, string?> values)
        => hasContext && EntityJson.Str(answer["back"]) is { } back ? Slot.Replace(back, m => Uri.EscapeDataString(values.GetValueOrDefault(m.Groups[1].Value) ?? "")) : EntityJson.Str(answer["backNone"]) ?? EntityJson.Str(answer["back"]);

    private static string? Text(JsonNode? node, string culture)
    {
        var fa = culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        return node is JsonObject o ? EntityJson.Str(o[fa ? "fa" : "en"]) ?? EntityJson.Str(o[fa ? "en" : "fa"]) : null;
    }

    /// <summary>The answer shown to the user: the part's answer, else the definition's text for "no answer" or for an engine that cannot be reached (with <c>{detail}</c>).</summary>
    public static string Shown(AiPartResult result, JsonObject p, string culture)
    {
        var fa = culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        if (result.Answer is { } answer) return answer;
        return result.Unreachable
            ? (Text(p["failure"], culture) ?? (fa ? "در حال حاضر امکان ارتباط با موتور هوش مصنوعی وجود ندارد. جزئیات فنی: {detail}" : "The AI engine is currently unreachable. Technical detail: {detail}")).Replace("{detail}", result.FailureDetail, StringComparison.Ordinal)
            : Text(p["noAnswer"], culture) ?? (fa ? "پاسخی از موتور هوش مصنوعی دریافت نشد. لطفاً دوباره تلاش کنید." : "No response was received from the AI engine. Please try again.");
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var notSetUp = ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (p is null || p["context"] is not JsonObject context || p["answer"] is not JsonObject answer || EntityJson.Str(p["prompt"]) is not { } wording) return notSetUp;
        var questionField = EntityJson.Str(p["question"]) ?? "question";
        var question = invocation.Values.GetValueOrDefault(questionField)?.Trim();
        if (string.IsNullOrEmpty(question))
            return ActionOutcome.Refused(questionField, p["empty"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("Write a question.", "سؤال خود را بنویسید."));
        var maxQuestion = p["maxQuestion"] is JsonValue mq && mq.TryGetValue<int>(out var max) ? max : DefaultMaxQuestion;
        if (question.Length > maxQuestion) return ActionOutcome.Refused(questionField, Msg($"The question has at most {maxQuestion} characters.", $"سؤال حداکثر {maxQuestion} نویسه دارد."));

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (services.GetServices<IAiPart>().FirstOrDefault(part => part.Key == EntityJson.Str(p["part"])) is not { } named) return notSetUp;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(context["recordType"]), ct) is not { } type || context["match"] is not JsonObject { Count: 1 } match) return notSetUp;
        if (!await RecordAccess.CanReadAsync(services, type, invocation.Roles, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));

        // the content: the one row the posted value finds, under the reader's row access and the where; no posted value = no record is open
        var posted = invocation.Values.GetValueOrDefault(EntityJson.Str(match.First().Value) ?? "");
        var hasContext = !string.IsNullOrWhiteSpace(posted);
        var content = EntityJson.Str(context["none"]) ?? "";
        if (hasContext)
        {
            content = EntityJson.Str(context["missing"]) ?? "";
            type = await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct);
            var pick = RecordReadAction.PickSql(type, new JsonObject { ["match"] = match.DeepClone(), ["where"] = context["where"]?.DeepClone() }, invocation.Values, invocation.Roles, invocation.UserName);
            var db = services.GetRequiredService<PEMSDbContext>();
            if (pick is { } read && RecordLookups.Id(await RecordDb.ScalarAsync(db, read.Sql, read.Parameters, ct)) is { } id && await RecordFields.RowAsync(db, type, id, ct) is { } row)
            {
                var hidden = type.HiddenFrom(invocation.Roles);
                content = ContextText(EntityJson.Str(context["text"]) ?? "", row.Where(r => !hidden.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal));
            }
        }
        var result = await named.RunAsync(new AiPartInput(Prompt(wording, content, question, invocation.Culture),
            p["temperature"] is JsonValue tv && tv.TryGetValue<double>(out var temperature) ? temperature : 0.2, p["maxTokens"] is JsonValue mt && mt.TryGetValue<int>(out var tokens) ? tokens : 300), ct);

        TranslatableText Label(string name, TranslatableText text) => answer[name]?.Deserialize<TranslatableText>(PemsJson.Options) ?? text;
        var answerText = TranslatableText.Of(("en", "Answer"), ("fa", "پاسخ"));
        var backText = TranslatableText.Of(("en", "Back"), ("fa", "بازگشت"));
        return ActionOutcome.Revealed(new ActionSecret(Label("title", answerText), answer["note"]?.Deserialize<TranslatableText>(PemsJson.Options),
            [new SecretItem(Label("label", answerText), Shown(result, p, invocation.Culture))], Back(answer, hasContext, invocation.Values), Label("backLabel", backText)));
    }
}
