using PEMS.Application.Migration;
using PEMS.UI.Abstractions;
using PEMS.Web.Services;

namespace PEMS.Web.Definitions;

// SCRUM-784 (gap of SCRUM-449): the export and import of definitions as actions, so the history page and an import form are stored definitions over the same service the REST API uses. Export serves the package of one
// version as a file; import reads an uploaded package file and creates drafts (nothing is published). The rights are the permissions of the action definitions (Definitions.View to export, Definitions.Create to import).
// SCRUM-1272: both go through the one migrator service of definition packages (IDefinitionPackages): the file is a definitions package of the migrator, and the import puts the drafts into the
// importer's open change set.

/// <summary>
/// <c>definition.export</c>: the package of one version of a definition as a file. The posted <c>id</c> is the version reference of the history grid, <c>appKey:kind:key:number</c> (a reference without a number exports
/// the published version). The file is a definitions package of the migrator (SCRUM-1272), so it imports anywhere through the definition import or the migrator center.
/// </summary>
public sealed class DefinitionExportAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "definition.export";
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The definition reference and the version number of <c>appKey:kind:key[:number]</c>; null for text that is not one.</summary>
    public static (string Reference, int? Version)? Parse(string? id)
    {
        var parts = (id ?? "").Split(':');
        if (parts.Length is not (3 or 4) || parts.Any(string.IsNullOrWhiteSpace)) return null;
        if (parts.Length == 3) return (string.Join(':', parts), null);
        return int.TryParse(parts[3], out var n) && n >= 1 ? (string.Join(':', parts[..3]), n) : null;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Parse(invocation.Values.GetValueOrDefault("id")) is not { } target)
            return ActionOutcome.Refused("id", TranslatableText.Of(("en", "Choose a version to export."), ("fa", "نسخه‌ای برای خروجی انتخاب کنید.")));
        using var scope = ActionScope.Open(scopes);
        var parts = target.Reference.Split(':');
        var stem = $"{parts[0]}.{parts[1]}.{parts[2]}" + (target.Version is { } n ? $".v{n}" : "");
        var package = await scope.ServiceProvider.GetRequiredService<IDefinitionPackages>().ExportAsync([new DefinitionVersionRef(target.Reference, target.Version)], stem, ct);
        return package.Ok ? ActionOutcome.Download(new FileResult(package.Bytes!, package.FileName, package.ContentType)) : ActionOutcome.Refused("id", DefinitionPackages.Text(package.Problem!));
    }
}

/// <summary>
/// <c>definition.import</c>: reads the uploaded package file (the form field <c>package</c>, up to 5 MB), a definitions package of the migrator or an older <c>pems.definitions/1</c> JSON file, and
/// creates drafts through the same checks as the REST import (kind, payload, content hash); nothing is published. A draft of a module, model, screen or workflow joins the importer's open change
/// set, and the success message names it. An install, update or feed package is refused: it runs in the migrator center.
/// </summary>
public sealed class DefinitionImportAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "definition.import";
    public const long MaxBytes = 5 * 1024 * 1024;
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var file = invocation.Files?.FirstOrDefault(f => f.Field == "package");
        if (file is null) return ActionOutcome.Refused("package", TranslatableText.Of(("en", "Choose a package file."), ("fa", "یک فایل بسته انتخاب کنید.")));
        if (file.Length > MaxBytes) return ActionOutcome.Refused("package", TranslatableText.Of(("en", "The package is larger than 5 MB."), ("fa", "حجم بسته بیش از ۵ مگابایت است.")));

        byte[] bytes;
        await using (var stream = file.Open())
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        using var scope = ActionScope.Open(scopes);
        var packages = scope.ServiceProvider.GetRequiredService<IDefinitionPackages>();
        var read = packages.Read(bytes);
        if (!read.Ok) return ActionOutcome.Refused("package", DefinitionPackages.Text(read.Problem!));
        if (read.Manifest is { Kind: not PackageKind.Definitions } other)
            return ActionOutcome.Refused("package", TranslatableText.Of(("en", $"This migrator package ({other.Kind.ToString().ToLowerInvariant()}) runs in the migrator center, not here."),
                ("fa", "این بستهٔ نصب، به‌روزرسانی یا تغذیهٔ مهاجرت است: آن را در مرکز مهاجرت اجرا کنید.")));
        var imported = await packages.ImportAsync(read.Definitions, invocation.UserName ?? "unknown", ct);
        return imported.Ok
            ? ActionOutcome.Done(DefinitionPackages.Text(imported.Message), imported.ChangeSet is { } set ? $"/p/change-set?id={set}" : null)
            : ActionOutcome.Refused("package", DefinitionPackages.Text(imported.Message));
    }
}
