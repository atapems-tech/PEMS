using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>The gates of the shipped models over the in-memory rows: the permission, the <c>where</c> and the <c>anyOf</c> the engine asks in SQL. What a refusal writes is worked out by the engine's own
/// code. The roles and the named conditions (<c>any</c>) of a gate have no stand-in; they are tested with the engine.</summary>
public sealed partial class InMemoryRecordSteps
{
    /// <summary>The row with the step of the flow the record is in, where several steps share one stored status.</summary>
    private static Dictionary<string, object?> Standing(IServiceProvider services, Model model, object entity)
    {
        var row = model.Row(entity);
        if (ModelFlow.StatusField(model.Kind)?.Name is { } status && services.GetService<InMemoryFlowBook>()?.Status(model.Kind.Key, IdOf(row)) is { } held
            && Same(model.Stored(status, held), model.Stored(status, row[status]))) row[status] = held;
        return row;
    }

    private static int IdOf(Dictionary<string, object?> row) => Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);

    private static Task<RecordPosition?> PositionAsync(IServiceProvider services, Model model, Dictionary<string, object?> row, CancellationToken ct)
        => services.GetService<InMemoryFlowBook>()?.ReadAsync(model.Kind, IdOf(row), ct) ?? Task.FromResult<RecordPosition?>(null);

    /// <summary>The refusal of the gate a step names, kept as the gate says; null when the row passes. A create has no row yet.</summary>
    private static async Task<ActionOutcome?> GateAsync(IServiceProvider services, PEMSDbContext db, Model model, string? name, Dictionary<string, object?>? row, ActionInvocation invocation, CancellationToken ct)
    {
        if (name is null || await HoldsAsync(services, db, model, name, row, invocation.Roles, ct)) return null;
        if (row is not null) await KeepAsync(services, db, model, name, row, invocation, false, ct);
        return ActionOutcome.Refused(RecordGates.MessageOf(model.Kind, name));
    }

    /// <summary>Whether the gate lets the row through for a user in <paramref name="roles"/>; without roles: for somebody with every permission.</summary>
    private static async Task<bool> HoldsAsync(IServiceProvider services, PEMSDbContext db, Model model, string name, Dictionary<string, object?>? row, IReadOnlyCollection<string>? roles, CancellationToken ct)
    {
        var gate = model.Kind.Gates!.Gates[name];
        if (roles is not null && gate.Permission is { } permission && !await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct)) return false;
        if (row is null) return true;
        if (!Fits(db, row, gate.Where, _ => null)) return false;
        foreach (var way in gate.AnyOf)
        {
            var (of, at) = (model, row);
            if (way.On is { } lookup)
            {
                of = new Model(db, model.Kind.Field(lookup)!.Target!);
                if (of.Rows(db).SingleOrDefault(e => Same(of.Row(e)["id"], row[lookup])) is not { } target) continue;
                at = Standing(services, of, target);
            }
            if (await HoldsAsync(services, db, of, way.Gate, at, roles, ct)) return true;
        }
        return gate.AnyOf.Count == 0;
    }

    /// <summary>What a refusal leaves behind (<see cref="RecordGateRefusals"/>): the row of the log model and the entry of the access log.</summary>
    private static async Task KeepAsync(IServiceProvider services, PEMSDbContext db, Model model, string name, Dictionary<string, object?> row, ActionInvocation invocation, bool byRule, CancellationToken ct)
    {
        if (model.Kind.Gates!.Gates[name].Refused is not { } refused) return;
        var step = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["by"] = byRule ? "rule" : await HoldsAsync(services, db, model, name, row, null, ct) ? "permission" : "row",
            ["title"] = await PositionAsync(services, model, row, ct) is { Started: true } at ? at.Stage : null,
        };
        var user = await ModelFlows.UserOfAsync(services, db, refused["values"], invocation, ct);
        if (AddRow(db, model.Kind, IdOf(row), row, ModelFlow.CreateEffect(refused), invocation, user, step) is { } problem) throw new InvalidOperationException(problem.ToString());
        await db.SaveChangesAsync(ct);
        if (refused[RecordGateRefusals.Denial] is JsonObject denial) await RecordGateRefusals.DenyAsync(services, db, denial, IdOf(row), row, step, invocation);
    }

    /// <summary>The row a create-record effect writes; the problem when it cannot be made.</summary>
    private static TranslatableText? AddRow(PEMSDbContext db, RecordModel of, int id, Dictionary<string, object?> row, FlowEffect effect, ActionInvocation invocation, FlowUser user, Dictionary<string, object?> step)
    {
        var target = new Model(db, effect.Model!);
        var (made, problem) = ModelFlows.NewRow(of, id, row, target.Kind, effect, invocation.UserName, invocation.Roles, user, invocation.Values, step);
        if (made is null) return problem ?? TranslatableText.Literal("The effect is not set up.");
        var child = target.New();
        foreach (var (slug, value) in made) target.Set(child, slug, value);
        db.Add(child);
        return null;
    }
}
