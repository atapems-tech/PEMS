using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (wave 2, batch B; P23): <c>answer.ask</c> and the named part <c>grounded-answer</c>, with a fake AI client: the prompt is built from the record's fields, a blank question and a failing engine answer their texts.</summary>
public sealed class AiAskWave2Tests
{
    private sealed class FakeOllama(Func<string, string> answer) : PEMS.AI.Interfaces.IOllamaService
    {
        public string? Prompt;
        public PEMS.AI.Models.OllamaGenerateOptions? Options;
        public Task<string> GenerateAsync(string prompt) => GenerateAsync(prompt, new());
        public Task<string> GenerateAsync(string prompt, PEMS.AI.Models.OllamaGenerateOptions options) { Prompt = prompt; Options = options; return Task.FromResult(answer(prompt)); }
        public Task<float[]> GenerateEmbeddingAsync(string text) => Task.FromResult(Array.Empty<float>());
    }

    private const string Ask = """
        { "part": "grounded-answer", "question": "question", "maxQuestion": 1000,
          "context": { "recordType": "help.article", "match": { "code": "articleCode" }, "where": { "is-published": true }, "text": "Help article: {code}\nTitle: {title}\nContent: {content}",
                       "missing": "No matching Help article was found for the given context.", "none": "No specific Help article is open right now." },
          "prompt": "Answer ONLY from the content. Language: {language}.\n\nHELP CONTENT:\n{context}\n\nQUESTION:\n{question}", "temperature": 0.2, "maxTokens": 300,
          "empty": { "fa": "سؤال خود را بنویسید.", "en": "Write a question." },
          "failure": { "fa": "موتور در دسترس نیست: {detail}", "en": "The engine is unreachable: {detail}" },
          "answer": { "title": { "fa": "پرسش از هوش مصنوعی", "en": "Ask PEMS AI" }, "label": { "fa": "پاسخ", "en": "Answer" }, "backLabel": { "fa": "بازگشت", "en": "Back to the article" },
                      "back": "/p/help-article-view?code={articleCode}", "backNone": "/p/help" } }
        """;

    private static JsonObject P() => JsonNode.Parse(Ask)!.AsObject();

    [Fact]
    public async Task The_named_part_answers_from_the_prompt_and_never_throws()
    {
        var ok = new FakeOllama(_ => "It is advisory.");
        var part = new PEMS.AI.Services.GroundedAnswerPart(ok);
        Assert.Equal("grounded-answer", part.Key);
        var answer = await part.RunAsync(new("the prompt", 0.2, 300), default);
        Assert.Equal("It is advisory.", answer.Answer);
        Assert.Equal("the prompt", ok.Prompt);
        Assert.Equal(0.2, ok.Options!.Temperature);
        Assert.Equal(300, ok.Options.MaxResponseTokens);
        var none = await new PEMS.AI.Services.GroundedAnswerPart(new FakeOllama(_ => "  ")).RunAsync(new("p", 0.2, 300), default);
        Assert.Null(none.Answer);
        Assert.False(none.Unreachable);
        var down = await new PEMS.AI.Services.GroundedAnswerPart(new FakeOllama(_ => throw new HttpRequestException("connection refused"))).RunAsync(new("p", 0.2, 300), default);
        Assert.True(down.Unreachable);
        Assert.Equal("connection refused", down.FailureDetail);
    }

    [Fact]
    public void The_prompt_is_built_from_the_record_and_the_texts_are_the_definitions()
    {
        var row = new Dictionary<string, object?> { ["code"] = "idc", ["title"] = "IDC", ["content"] = "<p>IDC is <b>advisory</b>.</p>" };
        var context = AiAskAction.ContextText("Help article: {code}\nTitle: {title}\nContent: {content}", row);
        Assert.Equal("Help article: idc\nTitle: IDC\nContent: IDC is  advisory .", context);
        var prompt = AiAskAction.Prompt((string)P()["prompt"]!, context, "What is IDC?", "fa-IR");
        Assert.Contains("Language: Persian.", prompt);
        Assert.Contains("HELP CONTENT:\nHelp article: idc", prompt);
        Assert.EndsWith("QUESTION:\nWhat is IDC?", prompt);
        // the answer: the part's, else the definition's text (failure with the detail), else the engine's default
        Assert.Equal("fine", AiAskAction.Shown(new("fine", null), P(), "en"));
        Assert.Equal("The engine is unreachable: refused", AiAskAction.Shown(new(null, "refused"), P(), "en"));
        Assert.Equal("موتور در دسترس نیست: refused", AiAskAction.Shown(new(null, "refused"), P(), "fa"));
        Assert.Equal("No response was received from the AI engine. Please try again.", AiAskAction.Shown(new(null, null), P(), "en"));
        // the way back: to the article when one was posted, else the help home
        var answer = (JsonObject)P()["answer"]!;
        Assert.Equal("/p/help-article-view?code=a%20b", AiAskAction.Back(answer, true, new Dictionary<string, string?> { ["articleCode"] = "a b" }));
        Assert.Equal("/p/help", AiAskAction.Back(answer, false, new Dictionary<string, string?>()));
    }

    [Fact]
    public async Task A_blank_question_is_refused_before_anything_is_read_and_the_parameters_are_checked()
    {
        var ask = new AiAskAction(null!);
        Assert.Equal("answer.ask", ask.Key);
        Assert.Empty(ask.ValidateParameters(P()));
        var blank = await ask.ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["question"] = "   " }, "en", [], "sara", P()), default);
        Assert.False(blank.Ok);
        Assert.Equal("Write a question.", blank.FieldErrors!["question"].Texts["en"]);
        var tooLong = await ask.ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["question"] = new string('x', 1001) }, "en", [], "sara", P()), default);
        Assert.False(tooLong.Ok);

        static JsonObject Without(string name) { var p = P(); p.Remove(name); return p; }
        Assert.Contains("/part", ask.ValidateParameters(Without("part")).Select(e => e.Pointer));
        Assert.Contains("/context", ask.ValidateParameters(Without("context")).Select(e => e.Pointer));
        Assert.Contains("/answer", ask.ValidateParameters(Without("answer")).Select(e => e.Pointer));
        var noSlots = P(); noSlots["prompt"] = "Answer the question.";
        Assert.Contains("/prompt", ask.ValidateParameters(noSlots).Select(e => e.Pointer));
        var wrongMatch = P(); wrongMatch["context"]!["match"] = new JsonObject();
        Assert.Contains("/context/match", ask.ValidateParameters(wrongMatch).Select(e => e.Pointer));
        var outside = P(); outside["answer"]!["back"] = "https://elsewhere";
        Assert.Contains("/answer/back", ask.ValidateParameters(outside).Select(e => e.Pointer));
    }
}
