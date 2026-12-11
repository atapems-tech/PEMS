namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1252 (design §3.4d): what follows a publish or a rollback of one definition, after it is saved: publishing a module creates its schema, publishing a model its table (additive only).
/// A hook logs its own problems; the publish stands whatever a hook does.
/// </summary>
public interface IDefinitionPublished
{
    Task PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default);
}
