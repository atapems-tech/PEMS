namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1264 (design §3.5): a <b>named function</b>, the one escape hatch for logic that a model rule, a formula or a workflow effect cannot say. Functions are registered in one list (the
/// service collection, <c>AddScoped&lt;INamedFunction, ...&gt;</c>) and a workflow calls one by its name from a transition: <c>{ "kind": "call", "function": "shop.close-order" }</c>. The function runs
/// inside the transition's transaction, on the same services (so the same database connection), after the status has moved; a refusal undoes the whole transition.
/// </summary>
public interface INamedFunction
{
    /// <summary>The name a workflow calls: lowercase slugs joined by dots, the module first (<c>shop.close-order</c>).</summary>
    string Name { get; }

    Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct);
}

/// <summary>
/// What a named function is given: the model (<c>m.x</c>), the record's id and its values by field slug (after the move), the transition and the user. <paramref name="Services"/> is the scope of the
/// transition, so a write through it takes part in the same transaction.
/// </summary>
public sealed record NamedFunctionCall(string Model, int RecordId, IReadOnlyDictionary<string, object?> Record, string Transition, string? FromStatus, string ToStatus, string? UserName,
    IReadOnlyCollection<string> Roles, IServiceProvider Services);

/// <summary>The answer of a named function: done, or refused with the reason in both languages (the transition is then undone).</summary>
public sealed record NamedFunctionResult(bool Ok, string? ReasonEn = null, string? ReasonFa = null)
{
    public static readonly NamedFunctionResult Done = new(true);

    public static NamedFunctionResult Refused(string en, string fa) => new(false, en, fa);
}
