namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1252 (design §3.4d): what follows a publish or a rollback of one definition, after it is saved: publishing a module creates its schema, publishing a model its table (additive only).
/// SCRUM-1397: a hook returns what it could not do, or throws. Inside a change set that fails the whole set; else the publish stands and the next start repeats it.
/// </summary>
public interface IDefinitionPublished
{
    Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default);
}

/// <summary>
/// SCRUM-767: what follows a publish, a rollback or an undo once it is final, told once with everything that differs (<see cref="DefinitionMembers.Changed"/>), by old kind and key: a container holds
/// many old definitions, so the row alone does not say that a permission set or a list in it changed, and one that did not change is not named. A change set tells it after its transaction
/// committed, never inside it (a hook may open its own connection) and not at all when the set failed. A hook logs its own problems; the publish stands whatever a hook does.
/// </summary>
public interface IDefinitionsChanged
{
    Task ChangedAsync(IReadOnlyList<ChangedDefinition> changed, string actor, CancellationToken ct = default);
}
