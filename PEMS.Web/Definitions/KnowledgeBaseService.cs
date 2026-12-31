using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PEMS.AI.Interfaces;
using PEMS.Application.DTOs;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The semantic search: the local model turns a text into numbers (an embedding), which are kept with the text in the database, and a search compares
/// them in memory (cosine similarity), so no vector database is needed. Without the model nothing is kept and nothing is searched.</summary>
public sealed class KnowledgeBaseService(IServiceProvider services, PEMSDbContext context, IOllamaService model,
    ILogger<KnowledgeBaseService> log) : IKnowledgeBaseService
{
    /// <summary>How many entries are read at a time; of each part only the nearest are kept.</summary>
    public int Part { get; init; } = 500;

    public async Task IndexAsync(string sourceType, int sourceId, string content)
    {
        if (await EmbeddingAsync(content) is not { } embedding) return;
        var entry = await context.KnowledgeBaseEntries.FirstOrDefaultAsync(x => x.SourceType == sourceType && x.SourceId == sourceId);
        if (entry is null)
            context.KnowledgeBaseEntries.Add(entry = new KnowledgeBaseEntry { SourceType = sourceType, SourceId = sourceId, CreatedDate = Clock.Now });
        else entry.UpdatedDate = Clock.Now;
        entry.Content = content;
        entry.EmbeddingJson = JsonSerializer.Serialize(embedding);
        await context.SaveChangesAsync();
    }

    public async Task<List<KnowledgeBaseSearchResultDto>?> SearchAsync(KnowledgeBaseQuestion question, CancellationToken ct = default)
    {
        if (await EmbeddingAsync(question.Text) is not { } asked) return null;
        var registry = services.GetRequiredService<RecordModelRegistry>();
        var near = new List<(int Entry, double Score)>();
        foreach (var kept in Keepers(await registry.ModelsAsync(ct))
            .Where(k => question.Types.Count == 0 || question.Types.Contains(k.Key)))
            near.AddRange(await NearestAsync(kept.Key, kept.ToList(), asked, question, ct));

        var best = Best(near, question.Top);
        var ids = best.Select(n => n.Entry).ToList();
        var entries = await context.KnowledgeBaseEntries.AsNoTracking().Where(e => ids.Contains(e.KnowledgeBaseEntryId))
            .ToDictionaryAsync(e => e.KnowledgeBaseEntryId, ct);
        return best.Where(n => entries.ContainsKey(n.Entry)).Select(n => (Entry: entries[n.Entry], n.Score))
            .Select(n => new KnowledgeBaseSearchResultDto { SourceType = n.Entry.SourceType, SourceId = n.Entry.SourceId, Content = n.Entry.Content,
                SimilarityScore = n.Score }).ToList();
    }

    /// <summary>The models behind each entry type: the one that keeps the entries (<c>index</c>) and the one whose search asks for them
    /// (<c>search.meaning</c>), often the same.</summary>
    public static ILookup<string, RecordModel> Keepers(IEnumerable<RecordModel> types)
        => types.SelectMany(t => new[] { t.Index?.Type, t.Search?.Typed?.Meaning }.OfType<string>().Distinct(StringComparer.Ordinal).Select(name => (name, t)))
            .ToLookup(k => k.name, k => k.t, StringComparer.Ordinal);

    private static List<(int Entry, double Score)> Best(IEnumerable<(int Entry, double Score)> near, int top)
        => near.OrderByDescending(n => n.Score).Take(top).ToList();

    private async Task<List<(int Entry, double Score)>> NearestAsync(string entryType, IReadOnlyList<RecordModel> keepers, float[] asked,
        KnowledgeBaseQuestion question, CancellationToken ct)
    {
        var (near, finder) = (new List<(int Entry, double Score)>(), new RecordFinder(question.Roles, question.UserName));
        try
        {
            var parameters = new List<object?> { entryType };
            var sql = $"SELECT TOP ({Part}) [KnowledgeBaseEntryId], [EmbeddingJson] FROM [KnowledgeBaseEntries] WHERE [SourceType] = @p0";
            foreach (var keeper in keepers) sql += $" AND [SourceId] IN ({await RecordFindable.IdsAsync(services, keeper, finder, parameters, ct)})";
            sql += $" AND [KnowledgeBaseEntryId] > @p{parameters.Count} ORDER BY [KnowledgeBaseEntryId];";
            parameters.Add(0);
            List<Dictionary<string, object?>> rows;
            do
            {
                rows = await RecordDb.RowsAsync(context, sql, parameters, ["entry", "embedding"], ct);
                foreach (var row in rows)
                    if (Read((string)row["embedding"]!) is { } embedding && embedding.Length == asked.Length && Similarity(asked, embedding) is var score
                        && score >= question.Least) near.Add(((int)row["entry"]!, score));
                near = Best(near, question.Top);
                if (rows.Count > 0) parameters[^1] = rows[^1]["entry"];
            }
            while (rows.Count == Part);
            return near;
        }
        catch (Exception ex) when (ex is GridQueryException or System.Data.Common.DbException)
        {
            log.LogWarning(ex, "The entries of {Type} were not searched.", entryType);
            return [];
        }
    }

    private async Task<float[]?> EmbeddingAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return await model.GenerateEmbeddingAsync(text) is { Length: > 0 } embedding ? embedding : null; }
        catch (Exception ex)
        {
            log.LogWarning(ex, "The model gave no numbers for a text; it is not searched by meaning.");
            return null;
        }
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
