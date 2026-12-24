using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// Semantic Search / RAG واقعی طبق AI Architecture (Volume VIII - Bible): بدون Vector Database
/// جداگانه، Embedding ها محلی (Ollama) تولید و در همان SQL Server نگه‌داری می‌شوند.
/// </summary>
public interface IKnowledgeBaseService
{
    Task IndexAsync(string sourceType, int sourceId, string content);

    /// <summary>The entries nearest in meaning to the text, of the records the asking user may find and of no others.</summary>
    Task<List<KnowledgeBaseSearchResultDto>> SearchAsync(KnowledgeBaseQuestion question, CancellationToken ct = default);
}
