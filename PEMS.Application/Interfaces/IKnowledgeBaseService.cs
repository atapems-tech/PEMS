using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>Search by meaning and answers from the documents (RAG): the embeddings are made locally by Ollama and kept in the same SQL Server, without a vector
/// database.</summary>
public interface IKnowledgeBaseService
{
    Task IndexAsync(string sourceType, int sourceId, string content);

    /// <summary>The entries nearest in meaning to the text, of the records the asking user may find and of no others; null when nothing was searched, because
    /// the model that turns the text into numbers is not set up or does not answer.</summary>
    Task<List<KnowledgeBaseSearchResultDto>?> SearchAsync(KnowledgeBaseQuestion question, CancellationToken ct = default);
}
