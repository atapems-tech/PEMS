using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-437 (#437, ADR-0014): data sources and actions as definitions. A data source says where a list of choices comes from (inline items, or a registered provider by key); an action says what happens
// when a form is submitted or a button is pressed (a registered handler by key, who may run it, what the user is told, where to go next). JSON names the provider or the handler; the code behind
// them is registered in the host, so a definition can never run code that is not reviewed, and an unknown name is refused when the definition is loaded.

/// <summary>What a data source provider is asked: the signed-in user and the language, plus the parameters of the definition.</summary>
public sealed record DataSourceRequest(string Culture, IReadOnlyCollection<string> Roles, string? UserName, IReadOnlyDictionary<string, string?> Parameters, IReadOnlyDictionary<string, string?>? Query = null, OptionSearch? Search = null);

/// <summary>A registered source of choices (departments, equipment statuses ...). Reads through the REST-level services with the same rights as the rest of the product.</summary>
public interface IDataSourceProvider
{
    string Key { get; }
    /// <summary>Roles that may read it; null = any signed-in user (the data source definition may still name a permission).</summary>
    IReadOnlyCollection<string>? AllowedRoles { get; }
    Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct);
    /// <summary>Checks the <c>parameters</c> of a data source definition that names this provider; refused at load.</summary>
    IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => [];
    /// <summary>SCRUM-574: seconds the options may be shared by the users of one permission set (the roles); 0 = never cached. Opt in only when the options do not depend on the user beyond the roles (no row-level rule, no "my items").</summary>
    int CacheSeconds => 0;
    /// <summary>SCRUM-1384: whether the provider answers <see cref="DataSourceRequest.Search"/> for a source with these parameters in the database; else the host searches the list as read.</summary>
    bool Searches(IReadOnlyDictionary<string, string?> parameters) => false;
}

/// <summary>The values an action works on and who runs it.</summary>
public sealed record ActionInvocation(IReadOnlyDictionary<string, string?> Values, string Culture, IReadOnlyCollection<string> Roles, string? UserName, JsonObject? Parameters = null, string? IpAddress = null, string? UserAgent = null,
    IReadOnlyList<UploadedFile>? Files = null);

/// <summary>One value of a secret page: its label and the value (shown once, never stored).</summary>
public sealed record SecretItem(TranslatableText Label, string Value);

/// <summary>SCRUM-816: the page shown once after an action that produced a secret.</summary>
public sealed record ActionSecret(TranslatableText Title, TranslatableText? Note, IReadOnlyList<SecretItem> Items, string? BackUrl, TranslatableText BackLabel);

/// <summary>What an action did. A refused action says why per field or for the form as a whole; a text is always in both languages.</summary>
public sealed record ActionOutcome(bool Ok, TranslatableText? Message = null, IReadOnlyDictionary<string, TranslatableText>? FieldErrors = null, TranslatableText? FormError = null, string? Redirect = null,
    IReadOnlyDictionary<string, string?>? Returned = null, FileResult? File = null, ActionSecret? Secret = null)
{
    /// <summary>SCRUM-816: the action produced a value to show once (a temporary password); the host answers with a no-store page, no redirect, no TempData.</summary>
    public static ActionOutcome Revealed(ActionSecret secret) => new(true, null, null, null, null, null, null, secret);

    /// <summary>SCRUM-615: the action produced a file for the user to download; the host sends it instead of redirecting.</summary>
    public static ActionOutcome Download(FileResult file, TranslatableText? message = null) => new(true, message, null, null, null, null, file);

    /// <summary>SCRUM-594: <paramref name="returned"/> are values the action produced (the id of a new row): later steps and the {name} placeholders of the redirect can use them.</summary>
    public static ActionOutcome Done(TranslatableText? message = null, string? redirect = null, IReadOnlyDictionary<string, string?>? returned = null) => new(true, message, null, null, redirect, returned);
    /// <summary>The refusal of an action whose definition misses something the run needs.</summary>
    public static readonly ActionOutcome NotSetUp = Refused(RefusalTexts.NotSetUp);

    /// <summary>The refusal of a caller without the right.</summary>
    public static readonly ActionOutcome NotPermitted = Refused(RefusalTexts.NotPermitted);

    public static ActionOutcome Refused(TranslatableText formError) => new(false, null, null, formError);
    public static ActionOutcome Refused(string field, TranslatableText error) => new(false, null, new Dictionary<string, TranslatableText> { [field] = error });

    /// <summary>SCRUM-1383: every refusal at once: the texts of one field together at the field, those without a field for the form; null when there is none.</summary>
    public static ActionOutcome? RefusedAll(IEnumerable<(string? Field, TranslatableText Text)> refusals)
    {
        var told = refusals.ToList();
        if (told.Count == 0) return null;
        var fields = told.Where(r => r.Field is not null).GroupBy(r => r.Field!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => RefusalTexts.Join(g.Select(r => r.Text))!, StringComparer.Ordinal);
        return new(false, null, fields.Count == 0 ? null : fields, RefusalTexts.Join(told.Where(r => r.Field is null).Select(r => r.Text)));
    }

    /// <summary>SCRUM-1383: two refusals as one; the other one when one is null.</summary>
    public static ActionOutcome? Both(ActionOutcome? first, ActionOutcome? second)
        => first is null || second is null ? first ?? second : RefusedAll(first.Refusals.Concat(second.Refusals));

    private IEnumerable<(string? Field, TranslatableText Text)> Refusals
    {
        get
        {
            foreach (var told in FieldErrors ?? new Dictionary<string, TranslatableText>()) yield return (told.Key, told.Value);
            if (FormError is not null) yield return (null, FormError);
        }
    }

    /// <summary>SCRUM-1383: every text of a refusal as one, for a caller that shows no fields; null when there is none.</summary>
    public TranslatableText? Reason => RefusalTexts.Join([FormError, .. FieldErrors?.Values ?? []]);
}

/// <summary>The rows a grid or a view asks of a data source (SCRUM-437): the standard grid query (paging, sorting, filters, quick search) already parsed, and who asks.
/// SCRUM-1302 (A13): <paramref name="Query"/> holds the request's own query values, for a provider that reads a value the grid query does not name (the parent of a tree level); null when none.</summary>
public sealed record GridDataRequest(GridRequest Grid, string Culture, IReadOnlyCollection<string> Roles, string? UserName, IReadOnlyDictionary<string, string?> Parameters,
    IReadOnlyDictionary<string, string?>? Query = null);

/// <summary>A registered source of grid rows: reads through the product's services with the rights of the user (row-level rules included) and answers with items and the total.</summary>
public interface IGridDataProvider
{
    string Key { get; }
    /// <summary>Roles that may read it; null = any signed-in user (the data source definition may still name a permission).</summary>
    IReadOnlyCollection<string>? AllowedRoles { get; }
    /// <summary>Items are anonymous or typed rows; they are written as JSON with the MVC defaults (camel case).</summary>
    Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct);
    /// <summary>Checks the <c>parameters</c> of a data source definition that names this provider; refused at load.</summary>
    IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => [];
}

/// <summary>A registered action: the code a stored action definition may name.</summary>
public interface IActionHandler
{
    string Key { get; }
    /// <summary>Roles that may run it; null = any signed-in user (the action definition may still name a permission).</summary>
    IReadOnlyCollection<string>? AllowedRoles { get; }
    Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct);
    /// <summary>Checks the <c>parameters</c> object of an action definition that names this handler (what the handler needs besides the posted values); refused at load.</summary>
    IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => [];
}

/// <summary>
/// SCRUM-1283: the access decision a handler or provider takes in its own body, beyond <c>AllowedRoles</c> and the definition's permission: the rights of the record type, model, entity or operation
/// its definition names. The handler's run asks this same decision first (one method, called by the run and by <see cref="MayAsync"/>), so a caller that asks it gets the runtime's own answer.
/// It reads definitions and grants only, never a row. <typeparamref name="TRequest"/> is what the run gets: <see cref="ActionInvocation"/> (with the definition's parameters),
/// <see cref="GridDataRequest"/> or <see cref="DataSourceRequest"/>.
/// </summary>
public interface IAccessGate<in TRequest>
{
    /// <summary>False when the run would refuse this caller for their rights; true otherwise (a definition that is not set up is refused for another reason, not this one).</summary>
    Task<bool> MayAsync(TRequest request, CancellationToken ct);
}

/// <summary>SCRUM-1283: what a gate decided before a run: go on, refuse because the caller lacks the right (<see cref="Denied"/>), or refuse for another reason (the definition is not set up).</summary>
public sealed record GateResult(ActionOutcome? Refusal, bool Denied)
{
    public static readonly GateResult Pass = new(null, false);
    public static GateResult Deny(ActionOutcome refusal) => new(refusal, true);
    public static GateResult Stop(ActionOutcome refusal) => new(refusal, false);
    public bool Passed => Refusal is null;
}

/// <summary><see cref="StepUpRequired"/> (SCRUM-595): the action needs a security-key confirmation first; <see cref="ActionResult.StepUpOptionsJson"/> is the challenge to run in the browser.</summary>
public enum ActionStatus { Ok, NotFound, Forbidden, Refused, StepUpRequired }

/// <summary>SCRUM-1283: what <see cref="ActionExecutor.AccessAsync"/> decided: <see cref="Forbidden"/> by the executor (permission, handler roles), <see cref="Denied"/> by the handler's gate.</summary>
public enum ActionAccess { Allowed, NotFound, Forbidden, Denied }

public sealed record ActionResult(ActionStatus Status, ActionOutcome? Outcome, TranslatableText? Message, string? Redirect, string? StepUpOptionsJson = null, bool RedirectBack = false);

public enum DataStatus { Ok, NotFound, Forbidden, Invalid }

/// <summary>
/// SCRUM-1283: what <see cref="FormOptionsHydrator.AccessAsync"/> decided about a data source of options: <see cref="Forbidden"/> by its permission, <see cref="ProviderForbidden"/> by the provider's
/// roles, <see cref="Denied"/> by the provider's gate; <see cref="Missing"/>, <see cref="NotOptions"/> and <see cref="NoProvider"/> are a definition that is not set up.
/// </summary>
public enum OptionsAccess { Allowed, Missing, Forbidden, NotOptions, NoProvider, ProviderForbidden, Denied }

/// <summary>SCRUM-1302 (A13): <paramref name="HasMore"/> is true when rows follow the page (a tree picker asks the next page then).</summary>
public sealed record DataResult(DataStatus Status, IReadOnlyList<object>? Items = null, int Total = 0, string? Error = null, bool HasMore = false, string? Opened = null);

/// <summary>SCRUM-1090: a provider that asks the <c>permission</c> of its parameters itself (<see cref="RecordAccess.Permission"/>), so a source that reads it may hand its own on.</summary>
public interface IReadsUnderPermission
{
    static string? Of(IReadOnlyDictionary<string, string?> parameters) => parameters.GetValueOrDefault(RecordAccess.Permission);

    static void Check(JsonObject parameters, List<DefinitionFieldError> errors) => RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/" + RecordAccess.Permission, errors);
}
