using PEMS.AI.Interfaces;
using PEMS.AI.Models;

namespace PEMS.AI.Services;

// SCRUM-1250 (wave 2, batch B; P23): named parts of the AI engine. A definition names a part by its key (handler answer.ask, "part": "grounded-answer");
// the prompt wording, the temperature and the answer limit are data of the definition, not code. A part never throws for an AI engine that is down: it
// answers what happened.

/// <summary>What a part is asked: the finished prompt and the limits of the answer.</summary>
public sealed record AiPartInput(string Prompt, double Temperature, int? MaxResponseTokens);

/// <summary>What a part answers: the text, or none (<see cref="Answer"/> null) with the technical detail when the engine could not be reached.</summary>
public sealed record AiPartResult(string? Answer, string? FailureDetail, string? Model = null)
{
    public bool Unreachable => Answer is null && FailureDetail is not null;
}

public interface IAiPart
{
    string Key { get; }
    Task<AiPartResult> RunAsync(AiPartInput input, CancellationToken ct);
}

/// <summary>
/// <c>grounded-answer</c>: one answer of the local model to a prompt that carries its own content ("answer only from the content below"), at a low
/// temperature and with a capped length. An empty answer is no answer; an engine that cannot be reached is a failure with its detail, never an exception.
/// </summary>
public sealed class GroundedAnswerPart(IOllamaService ollama) : IAiPart
{
    public const string PartKey = "grounded-answer";
    public string Key => PartKey;

    public async Task<AiPartResult> RunAsync(AiPartInput input, CancellationToken ct)
    {
        try
        {
            var answer = await ollama.GenerateAsync(input.Prompt, new OllamaGenerateOptions { Temperature = input.Temperature,
                MaxResponseTokens = input.MaxResponseTokens });
            return new AiPartResult(string.IsNullOrWhiteSpace(answer) ? null : answer, null, ollama.ModelName);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new AiPartResult(null, ex.Message);
        }
    }
}
