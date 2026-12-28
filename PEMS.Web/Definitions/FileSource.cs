using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>A data source that answers <c>GET /x/{key}</c> with a file, JSON or a page to lead on to; it has no choices for a field.</summary>
public interface IFileSource : IDataSourceProvider
{
    /// <summary>The answer for the user and the query of <paramref name="request"/>.</summary>
    Task<FileReply> ReplyAsync(IServiceProvider services, JsonObject parameters, DataSourceRequest request, CancellationToken ct);

    Task<IReadOnlyList<FieldOption>> IDataSourceProvider.LoadAsync(DataSourceRequest request, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<FieldOption>>([]);
}

/// <summary>What a file source answers: a <see cref="File"/>, <see cref="Json"/> or the <see cref="Path"/> of a page; with none of them, why.</summary>
public sealed record FileReply(DataStatus Status = DataStatus.Ok)
{
    public static readonly FileReply Missing = new(DataStatus.NotFound), Refused = new(DataStatus.Forbidden);

    public SourceFile? File { get; init; }
    public object? Json { get; init; }
    public string? Path { get; init; }
}

/// <summary>A file, shown in the browser when it is <paramref name="Inline"/>, else saved under its name.</summary>
public sealed record SourceFile(byte[] Bytes, string ContentType, string? Name, bool Inline = false);
