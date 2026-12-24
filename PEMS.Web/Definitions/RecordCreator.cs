using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Security;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2f): <see cref="IRecordCreator"/> over <see cref="RecordWrites.CreateAsync"/>. It works in the scope of the caller (the same database context, so a transaction the caller holds is
/// the write's too) and names no model: the record type comes from the caller.
/// </summary>
public sealed class RecordCreator(IServiceProvider services) : IRecordCreator
{
    public async Task<RecordCreateResult> CreateAsync(string recordType, IReadOnlyDictionary<string, object?> values, string? userName = null, IReadOnlyCollection<string>? roles = null, CancellationToken ct = default)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct) is not { } type) return new(null, $"The record type '{recordType}' is not defined.");
        var row = new Dictionary<string, object?>(values, StringComparer.Ordinal);
        userName ??= services.GetService<ICurrentUserService>()?.UserName;   // server code that names no user writes as the signed-in one, so CreatedBy and the audit actor are kept
        var refused = await RecordWrites.CreateAsync(services, services.GetRequiredService<PEMSDbContext>(), type, row, userName, roles ?? [], null, ct);
        if (refused is not null) return new(null, Text(refused));
        return RecordLookups.Id(row.GetValueOrDefault("id")) is { } id ? new(id, null) : new(null, "The record was not written.");
    }

    public async Task<RecordCreateResult> FindOrCreateByTitleAsync(string recordType, string title, string? userName = null, CancellationToken ct = default)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct) is not { } type) return new(null, $"The record type '{recordType}' is not defined.");
        if (type.TitleField is not { } name || type.Field(name) is not { Type: "text" }) return new(null, $"The record type '{recordType}' has no text title field.");
        var text = title.Trim();
        if (text.Length == 0) return new(null, "The title is empty.");
        var id = RecordSql.Sys(type, "id");
        var found = RecordLookups.Id(await RecordDb.ScalarAsync(services.GetRequiredService<PEMSDbContext>(),
            $"SELECT TOP (1) {id} FROM {RecordSql.Quoted(type.Key)} WHERE LOWER({RecordSql.Column(type, name)}) = LOWER(@p0) ORDER BY {id};", [text], ct));
        return found is { } existing ? new(existing, null) : await CreateAsync(recordType, new Dictionary<string, object?>(StringComparer.Ordinal) { [name] = text }, userName, null, ct);
    }

    private static string Text(ActionOutcome refused)
    {
        var text = refused.FormError ?? refused.FieldErrors?.Values.FirstOrDefault() ?? refused.Message;
        return text is null ? "The record was refused." : text.Resolve(System.Globalization.CultureInfo.CurrentUICulture);
    }
}
