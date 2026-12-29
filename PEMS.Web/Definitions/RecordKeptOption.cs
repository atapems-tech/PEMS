using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary><c>"keepCurrent": { "id": "param:id", "model": "example.item", "field": "assignee", "suffix": { "fa": "...", "en": "not eligible" } }</c> of
/// <see cref="RecordOptionsProvider"/>. A form then never loses a value it holds.</summary>
public static class RecordKeptOption
{
    public const string Key = "keepCurrent";
    private const string Named = "param:";
    private static readonly CatalogInputs Known = CatalogInputs.Of("options.keep");

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Key] is not { } node) return;
        if (Known.Fit(node) is not { } keep || Param(keep) is null || !IsInBoth(keep["suffix"])
            || !IsModelName(keep["model"]) || !RecordSql.IsName(Str(keep["field"])))
            errors.WrongType("/" + Key, "keepCurrent is { id: \"param:name\", model, field, suffix: a text in fa and en }: the field of the stored row whose "
                + "value stays among the options.");
    }

    /// <summary>The options with the kept one behind them; <paramref name="read"/> gives the option of a value, whatever the conditions of the
    /// source.</summary>
    public static async Task<IReadOnlyList<FieldOption>> AddAsync(IServiceProvider services, PEMSDbContext db, DataSourceRequest request,
        IReadOnlyList<FieldOption> options,
        Func<string, Task<IReadOnlyList<FieldOption>>> read, CancellationToken ct)
    {
        if (request.Parameters.Json(Key) is not JsonObject keep || Param(keep) is not { } param) return options;
        if (RecordLookups.Id(request.Query?.GetValueOrDefault(param)) is not { } id) return options;
        // the stored value is shown to who may read its row only
        if (await services.GetRequiredService<RecordModelRegistry>().GetAsync(Str(keep["model"]), ct) is not { } named
            || await RecordAccess.ReaderAsync(services, named, null, request.Roles, ct) is not { } type || type.Field(Str(keep["field"])) is not { } field
            || type.HiddenFrom(request.Roles).Contains(field.Name) || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct))
            return options;
        var row = await RecordFields.RowAsync(db, type, id, ct);
        var current = EntityJson.Show(RecordValues.Shown(row?.GetValueOrDefault(field.Name)));
        if (string.IsNullOrEmpty(current) || options.Any(o => o.Value == current) || await read(current) is not [var kept, ..]) return options;
        var suffix = keep["suffix"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Empty;
        return [.. options, new FieldOption { Value = current, Label = OptionInputs.Marked(kept.Label.ToString(), suffix) }];
    }

    private static string? Param(JsonObject keep)
        => Str(keep["id"]) is { } id && id.StartsWith(Named, StringComparison.Ordinal) && id.Length > Named.Length ? id[Named.Length..] : null;
}
