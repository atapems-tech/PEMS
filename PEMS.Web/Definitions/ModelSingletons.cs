using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (E1-A3 rest, A12): a singleton settings model ("singleton": true), one active row such as a replenishment switch or the part-catalogue settings.
// Its address /m/x opens the edit form of the newest active row (/f/m.x/{id}), or the create form when there is none, so its save makes that row; and a save that would make a second
// active row is refused by a counts rule the engine adds (the record itself is not counted on an edit). A singleton has no workflow.
public static class ModelSingletons
{
    public const string Property = "singleton";
    private const string Count = "active";

    private static readonly TranslatableText Second = TranslatableText.Of(("en", "These settings have one active row; edit it instead of adding another."), ("fa", "این تنظیمات یک ردیف فعال دارد؛ به‌جای افزودن ردیف دیگر، همان را ویرایش کنید."));

    /// <summary>Whether a model payload is a singleton.</summary>
    public static bool IsSingleton(JsonObject root) => root[Property] is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    /// <summary>The definition check: <c>singleton</c> is true or false, and a singleton has no workflow.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        if (node is not JsonValue v || !v.TryGetValue<bool>(out var on))
            errors.Add(new("/" + Property, "wrong-type", "Def_Err_Type", "singleton is true or false. | singleton مقدار true یا false است."));
        else if (on && root["workflow"] is not null)
            errors.Add(new("/" + Property, "overlap", "Def_Err_Overlap", "A singleton settings model has no workflow. | مدل تنظیماتِ تک‌ردیفی گردش کار ندارد."));
    }

    /// <summary>The counts rule the engine adds to a singleton <paramref name="key"/>: a save refused while another active row exists.</summary>
    public static RecordRule Rule(string key)
        => new($"counts.{Count} > 0", JsonSerializer.SerializeToNode(Second, PemsJson.Options), null, null,
            [new RecordRuleCount(Count, key, null, null, new JsonObject { ["is-active"] = true })]);

    /// <summary>
    /// For the address of a model: whether it is a singleton and, when it is, the id of its newest active row (null when there is none). Read at the address, not cached: the row may come
    /// and go.
    /// </summary>
    public static async Task<(bool Singleton, int? Row)> NewestAsync(IServiceProvider services, string key, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is not { Singleton: true } type) return (false, null);
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) return (true, null);   // no tables of models, so nobody has saved these settings
        var sql = $"SELECT TOP (1) {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "isActive")} = 1 ORDER BY {RecordSql.Sys(type, "createdAtUtc")} DESC, {RecordSql.Sys(type, "id")} DESC;";
        var id = await RecordDb.ScalarAsync(db, sql, [], ct);
        return (true, id is null or DBNull ? null : Convert.ToInt32(id, CultureInfo.InvariantCulture));
    }
}
