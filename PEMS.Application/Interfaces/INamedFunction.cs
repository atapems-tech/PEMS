namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1264 (design §3.5): a <b>named function</b>, the one escape hatch for logic that a model rule, a formula or a workflow effect cannot say. Functions are registered in one list (the
/// service collection, <c>AddScoped&lt;INamedFunction, ...&gt;</c>) and a workflow calls one by its name from a transition: <c>{ "kind": "call", "function": "shop.close-order" }</c>. The function runs
/// inside the transition's transaction, on the same services (so the same database connection), after the status has moved; a refusal undoes the whole transition.
/// SCRUM-1304 (E1-B7): one transaction across flow and data. <see cref="NamedFunctionCall.Services"/> is the move's own scope, so the scoped <c>PEMSDbContext</c> it gives is the move's context:
/// an EF <c>SaveChanges</c> on it joins the open transaction, and a later refusal (of this function, a later effect or the entry into the new status) undoes the EF write with the move.
/// A function must not open a scope of its own for its writes (a new scope is a new context, outside the transaction).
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
    IReadOnlyCollection<string> Roles, IServiceProvider Services)
{
    /// <summary>
    /// SCRUM-1304 (E1-B6): true when the function is a transition's <c>check</c> (<c>"check": "permits.check-approver-authority"</c>): it decides whether the step is allowed, before the move and
    /// with the record as it is (<see cref="ToStatus"/> is where the step would go). A check must not write; its refusal disables the step with the reason.
    /// </summary>
    public bool Check { get; init; }
}

/// <summary>The answer of a named function: done, or refused with the reason in both languages (the transition is then undone).</summary>
public sealed record NamedFunctionResult(bool Ok, string? ReasonEn = null, string? ReasonFa = null)
{
    public static readonly NamedFunctionResult Done = new(true);

    public static NamedFunctionResult Refused(string en, string fa) => new(false, en, fa);

    /// <summary>
    /// SCRUM-1304 (E1-B10): the employees a function names as the candidates of a status whose owner is the function (<c>"responsible": { "kind": "function", "function": "m.fn" }</c>); all of
    /// them are selected. None (empty) skips the status, as the old resolver's NOT_APPLICABLE.
    /// </summary>
    public IReadOnlyList<int>? Actors { get; init; }

    /// <summary>SCRUM-1304 (E1-B10): done, with <paramref name="employees"/> as the candidates.</summary>
    public static NamedFunctionResult Candidates(IReadOnlyList<int> employees) => new(true) { Actors = employees };

    /// <summary>
    /// SCRUM-1321: the values a function called by an action (<c>function.call</c>) produced, by name (<c>result</c>: the id of the row it created); the redirect of the action uses them as
    /// <c>{name}</c>. On a done answer <see cref="ReasonEn"/> and <see cref="ReasonFa"/>, when given, are the message shown to the user.
    /// </summary>
    public IReadOnlyDictionary<string, string?>? Returned { get; init; }

    /// <summary>SCRUM-1321: done, with the id of the row the function created as <c>{result}</c>.</summary>
    public static NamedFunctionResult Created(int id) => new(true) { Returned = new Dictionary<string, string?> { ["result"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture) } };

    /// <summary>
    /// SCRUM-1324 (G-DL): the file a function produced (a document, a PDF, an image, an export); the action sends it instead of redirecting. A function that only reads and answers a file
    /// declares <see cref="INamedDownload"/>, and then a link may run it by GET (<c>GET /a/{key}</c> of a <c>function.call</c> action with <c>"get": true</c>).
    /// </summary>
    public NamedFunctionDownload? File { get; init; }

    /// <summary>SCRUM-1324 (G-DL): done, with <paramref name="file"/> for the user.</summary>
    public static NamedFunctionResult Download(NamedFunctionDownload file) => new(true) { File = file };
}

/// <summary>
/// SCRUM-1320 (W1-D, joined in train 7): an uploaded file given to a named function that an action calls (<c>function.call</c> with an argument <c>file:field</c>): the field it came in, its name
/// as the browser sent it, and its bytes, after the upload guard checked it with the action's <c>upload</c> profile. It is the argument's value in <see cref="NamedFunctionCall.Record"/>.
/// </summary>
public sealed record NamedFunctionFile(string Field, string FileName, byte[] Bytes);

/// <summary>SCRUM-1324 (G-DL): a file a named function produced: its name, content type and bytes; <paramref name="Inline"/> shows it in the browser (a PDF or an image) instead of saving it.</summary>
public sealed record NamedFunctionDownload(string FileName, string ContentType, byte[] Bytes, bool Inline = false);

/// <summary>
/// SCRUM-1324 (G-DL): a named function that only reads and answers a file (<see cref="NamedFunctionResult.Download"/>). Its code declares that it changes nothing, so a link may run it by GET
/// (<c>GET /a/{key}</c>, an action <c>function.call</c> with <c>"get": true</c>), which carries no antiforgery token; any other function stays POST only. Its permission is its
/// <see cref="ICodePermission"/>, as for every function an action calls.
/// </summary>
public interface INamedDownload : INamedFunction { }
