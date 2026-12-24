using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PEMS.AI.Interfaces;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// The semantic search: the local model turns a text into numbers (an embedding), which are kept with the text in the database, and a search compares them in memory (cosine similarity), so no vector
/// database is needed. What is kept is said by the models (<see cref="RecordIndex"/>), what is asked by the data source <see cref="SemanticSearchProvider"/>. Without the model nothing is kept and
/// nothing is found: the work around it is never stopped.
/// </summary>
public sealed class KnowledgeBaseService(PEMSDbContext context, IOllamaService model) : IKnowledgeBaseService
{
    public async Task IndexAsync(string sourceType, int sourceId, string content)
    {
        if (await EmbeddingAsync(content) is not { } embedding) return;
        var entry = await context.KnowledgeBaseEntries.FirstOrDefaultAsync(x => x.SourceType == sourceType && x.SourceId == sourceId);
        if (entry is null) context.KnowledgeBaseEntries.Add(entry = new KnowledgeBaseEntry { SourceType = sourceType, SourceId = sourceId, CreatedDate = DateTime.Now });
        else entry.UpdatedDate = DateTime.Now;
        entry.Content = content;
        entry.EmbeddingJson = JsonSerializer.Serialize(embedding);
        await context.SaveChangesAsync();
    }

    public async Task<List<KnowledgeBaseSearchResultDto>> SearchAsync(string query, int topK = 5)
    {
        if (await EmbeddingAsync(query) is not { } asked) return [];
        var entries = await context.KnowledgeBaseEntries.AsNoTracking().ToListAsync();
        return entries.Select(entry => (Entry: entry, Embedding: Read(entry.EmbeddingJson))).Where(e => e.Embedding?.Length == asked.Length)
            .Select(e => new KnowledgeBaseSearchResultDto { SourceType = e.Entry.SourceType, SourceId = e.Entry.SourceId, Content = e.Entry.Content, SimilarityScore = Similarity(asked, e.Embedding!) })
            .OrderByDescending(r => r.SimilarityScore).Take(topK).ToList();
    }

    /// <summary>The numbers of a text; null for an empty text and when the model is not installed or cannot be reached.</summary>
    private async Task<float[]?> EmbeddingAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return await model.GenerateEmbeddingAsync(text) is { Length: > 0 } embedding ? embedding : null; }
        catch (Exception) { return null; }
    }

    private static float[]? Read(string json)
    {
        try { return JsonSerializer.Deserialize<float[]>(json); }
        catch (JsonException) { return null; }
    }

    private static double Similarity(float[] a, float[] b)
    {
        double dot = 0, lengthA = 0, lengthB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            lengthA += a[i] * a[i];
            lengthB += b[i] * b[i];
        }
        return lengthA == 0 || lengthB == 0 ? 0 : dot / (Math.Sqrt(lengthA) * Math.Sqrt(lengthB));
    }
}
