using PEMS.AI.Models;

namespace PEMS.AI.Interfaces;

public interface IOllamaService
{
    /// <summary>The name of the model that answers when the options name none; null when it is not known (a test double).</summary>
    string? ModelName => null;

    Task<string> GenerateAsync(string prompt);
    Task<string> GenerateAsync(string prompt, OllamaGenerateOptions options);

    Task<float[]> GenerateEmbeddingAsync(string text);
}
