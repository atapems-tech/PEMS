namespace PEMS.Application.DTOs;

public class KnowledgeBaseSearchResultDto
{
    public string SourceType { get; set; } = "";
    public int SourceId { get; set; }
    public string Content { get; set; } = "";
    public double SimilarityScore { get; set; }
}

/// <summary>SCRUM-1342: a question to the semantic search: the text, how many entries at most, and who asks (without a reader there is no question).</summary>
public sealed record KnowledgeBaseQuestion(string Text, int Top, IReadOnlyCollection<string> Roles, string? UserName)
{
    /// <summary>The entry types asked for; empty = all.</summary>
    public IReadOnlyCollection<string> Types { get; init; } = [];

    /// <summary>The least similarity, from -1 to 1.</summary>
    public double Least { get; init; } = -1;
}
