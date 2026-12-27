using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Workflow;

/// <summary>
/// SCRUM-1019: an owner of a status a flow can declare: <c>{ "kind": "requester-manager", "level": 1 }</c> (the requester's manager, 1 = direct, up to 3)
/// or <c>{ "kind": "record-field", "field": "receiver" }</c>
/// (the user named in a user field of the record). Each shape has one stable platform key (<see cref="Key"/>), so every flow that needs it shares one
/// responsibility row.
/// </summary>
public sealed class ShippedResponsible
{
    public const string RequesterManager = "requester-manager";
    public const string RecordField = "record-field";
    public const string RecordFieldPrefix = "record-field.";
    private static readonly System.Text.RegularExpressions.Regex FieldName = new("^[a-z][A-Za-z0-9]{0,63}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    public string Kind { get; set; } = "";
    public int? Level { get; set; }
    public string? Field { get; set; }

    /// <summary>The stable responsibility key of this shape: requester-manager-{level} or record-field.{field}.</summary>
    public string Key => Kind == RequesterManager ? $"requester-manager-{Level ?? 1}" : RecordFieldPrefix + Field;

    /// <summary>What is wrong with the shape, or null.</summary>
    public string? Problem() => Kind switch
    {
        RequesterManager => Level is null or (>= 1 and <= 3) && Field is null ? null : "A requester-manager owner has a level from 1 to 3 and no field.",
        // SCRUM-1304 (E1-B2): a model field is named by its slug (requested-by), so a slug is accepted too
        RecordField => Field is not null && (FieldName.IsMatch(Field) || PEMS.Application.Definitions.Slug.IsValid(Field)) && Level is null ? null
            : "A record-field owner names a field of the record (small letters and digits) and no level.",
        _ => $"responsible.kind is {RequesterManager} or {RecordField}.",
    };
}

/// <summary>
/// SCRUM-1304 (E1-B2): the platform responsibility rows of the owners a flow declares (<c>responsible</c> of its statuses): the row of an owner's key is
/// created when it is missing; an existing row is the customer's and is kept.
/// </summary>
public static class ResponsibilityRows
{
    /// <summary>At the install: the rows of every published flow (a flow published later: ModelFlowResponsiblesOnPublish).</summary>
    public static async Task<int> ApplyAsync(IServiceProvider services, CancellationToken ct)
        => await EnsureAsync(services.GetRequiredService<PEMSDbContext>(), (await services.GetRequiredService<IDefinitionStore>()
            .ListPublishedAsync(SlugKinds.Workflow, "core", ct)).SelectMany(d => OfModelFlow(d.PayloadJson)), ct);

    public static async Task<int> EnsureAsync(PEMSDbContext db, IEnumerable<ShippedResponsible> owners, CancellationToken ct)
    {
        var created = 0;
        foreach (var r in owners)
        {
            if (await db.WorkflowActorResponsibilities.AnyAsync(x => x.ResponsibilityKey == r.Key, ct)
                || db.WorkflowActorResponsibilities.Local.Any(x => x.ResponsibilityKey == r.Key)) continue;
            var manager = r.Kind == ShippedResponsible.RequesterManager;
            var level = r.Level ?? 1;
            db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility
            {
                ResponsibilityKey = r.Key,
                Kind = manager ? ActorResponsibilityKinds.RequesterManager : ActorResponsibilityKinds.RecordField,
                ManagerLevel = manager ? level : null,
                DisplayName = manager ? $"Requester's manager (level {level})" : $"The user in the record field '{r.Field}'",
                DisplayNameFa = manager ? $"مدیر درخواست‌دهنده (سطح {level})" : $"کاربرِ فیلد «{r.Field}» رکورد",
                Description = "Shipped by a workflow definition (SCRUM-1019).",
                SelectionStrategy = manager ? ActorSelectionStrategies.Queue : ActorSelectionStrategies.SingleActor,
                IsActive = true,
            });
            created++;
        }
        if (created > 0) await db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>
    /// The owners a model flow declares: each <c>responsible</c> of its statuses (an object, or a list of them, SCRUM-1304 B10) of the kind
    /// requester-manager or record-field whose shape is valid. A <c>responsibility</c> entry names a row the customer configures, so it ships none. Empty
    /// for a payload that does not parse.
    /// </summary>
    public static IReadOnlyList<ShippedResponsible> OfModelFlow(string payloadJson)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; }
        catch (JsonException) { return []; }
        static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        var owners = new List<ShippedResponsible>();
        foreach (var status in (root?["statuses"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var entries = status["responsible"] switch
            {
                JsonObject one => new List<JsonObject> { one },
                JsonArray list => list.OfType<JsonObject>().ToList(),
                _ => new List<JsonObject>(),
            };
            foreach (var e in entries)
            {
                var owner = new ShippedResponsible { Kind = Str(e["kind"]) ?? "", Level = Int(e["level"]), Field = Str(e["field"]) };
                if (owner.Kind is ShippedResponsible.RequesterManager or ShippedResponsible.RecordField && owner.Problem() is null
                    && owners.All(o => o.Key != owner.Key)) owners.Add(owner);
            }
        }
        return owners;
    }
}
