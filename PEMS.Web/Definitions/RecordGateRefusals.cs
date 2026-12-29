using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>What a gate keeps when an action it guards is refused, <c>"refused": { model, values, denial }</c>: a row of a log model, its values worked out as
/// those of a create-record effect, and with <c>denial</c> an entry of the access log. The root <c>step</c> of the expressions is the refusal: <c>by</c> is
/// <c>row</c> (the row lets nobody through), <c>permission</c> (it lets others through) or <c>rule</c> (a deny rule of the step that named the gate), and
/// <c>title</c> is the step of its flow the record is in. It is written after the rollback; one that cannot be written never lets an action
/// through.</summary>
public static class RecordGateRefusals
{
    public const string Property = "refused", Denial = "denial";
    private const string What = "The log of a refused action";
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("gate.refused"), DenialInputs = CatalogInputs.Of("gate.refused.denial");

    public static void Validate(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject refused) { errors.WrongType(at, "refused is { model, values, denial }: the row a refusal writes."); return; }
        errors.ExpectOnly(refused, Inputs, at);
        SlugWorkflowShape.CreateRecord(refused, at, errors);
        if (refused[Denial] is not { } entry) return;
        if (entry is not JsonObject denial) { errors.WrongType($"{at}/{Denial}", "denial is { when, resource, action, reason }."); return; }
        errors.ExpectOnly(denial, DenialInputs, $"{at}/{Denial}");
        foreach (var name in DenialInputs)
            if (Str(denial[name]) is { Length: > 0 } expression) errors.CheckExpression(expression, SlugWorkflowShape.WhenRoots, $"{at}/{Denial}/{name}");
            else if (name != "when" || denial[name] is not null)
                errors.Required($"{at}/{Denial}/{name}", $"{name} is an expression over record, user, posted and step.");
    }

    /// <summary>Keeps the refusal of <paramref name="gate"/> for the row <paramref name="id"/>, when the gate says so.</summary>
    public static async Task KeepAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, string gate, int id, ActionInvocation invocation,
        bool byRule = false)
    {
        if (type.Gates?.Gates.GetValueOrDefault(gate)?.Refused is not { } refused) return;
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        async Task Write()
        {
            using var own = scopes.CreateScope();
            using var _ = ActionScope.Enter(own.ServiceProvider);
            await WriteAsync(own.ServiceProvider, type, gate, refused, id, invocation, byRule);
        }
        if (db.Database.CurrentTransaction is not null) ActionAfterRollback.Hold(db, Write);
        else await SideWork.TryAsync(services.GetService<ILoggerFactory>(), What, Write);
    }

    private static async Task WriteAsync(IServiceProvider services, RecordModel type, string gate, JsonObject refused, int id, ActionInvocation invocation,
        bool byRule)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, default) is not { } row) return;
        var step = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["by"] = byRule ? "rule" : await RecordGates.LetsOthersAsync(services, db, type, gate, id, invocation, default) ? "permission" : "row",
            ["title"] = await services.GetRequiredService<IRecordFlowPosition>().ReadAsync(type, id, default) is { Started: true } at ? at.Stage : null,
        };
        var logs = services.GetService<ILoggerFactory>();
        await SideWork.TryAsync(logs, What, async () =>
        {
            var on = new FlowRecord(services, db, type, id, row, ModelFlow.StatusField(type)!, invocation);
            if (await ModelFlows.CreateRecordAsync(on, ModelFlow.CreateEffect(refused), step, null, default) is { } unwritten)
                throw new InvalidOperationException($"The gate {gate} of {type.Key} could not keep a refusal: "
                    + (unwritten.FormError?.ToString() ?? string.Join(", ", unwritten.FieldErrors?.Keys ?? [])));
        });
        if (refused[Denial] is JsonObject denial)
            await SideWork.TryAsync(logs, What, () => DenyAsync(services, db, denial, id, row, step, invocation));
    }

    /// <summary>The entry of the access log, when <paramref name="denial"/> says so for this row.</summary>
    public static async Task DenyAsync(IServiceProvider services, PEMSDbContext db, JsonObject denial, int id, IReadOnlyDictionary<string, object?> row,
        IReadOnlyDictionary<string, object?> step, ActionInvocation invocation)
    {
        var user = await ModelFlows.UserOfAsync(services, db, denial, invocation, default);
        var context = ModelFlows.EffectContext(row, user, invocation.Values, step);
        object? Of(string name) => Str(denial[name]) is { } text ? ExpressionCompiler.Compile(text, SlugWorkflowShape.WhenRoots).Evaluate(context) : null;
        if (denial["when"] is not null && Of("when") is not true) return;
        await services.GetRequiredService<IAccessControlService>().RecordDenialAsync(await AccessSteps.UserIdAsync(db, invocation.UserName, default),
            Of("resource") as string ?? "", Of("action") as string ?? "", id.ToString(CultureInfo.InvariantCulture), invocation.IpAddress,
            AccessDecisionReason.DeniedByWorkflowState, Of("reason") as string ?? "");
    }
}
