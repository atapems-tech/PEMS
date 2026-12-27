using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Web.Services;

/// <summary>The permission matrix of the roles: the modules it lists are also the allow-list of what can be saved.</summary>
public sealed class PermissionMatrixPageService(IPermissionService permissions, IDefinitionStore definitions) : IPermissionMatrixPageService
{
    /// <summary>The rows of the matrix: <c>settings.permissionMatrix</c> of the modules.</summary>
    private Task<IReadOnlyList<string>> ModuleNamesAsync() => ModuleSettings.NamesAsync(definitions, ModuleSettings.PermissionMatrix);

    private static readonly (string Column, Func<RolePermissionDto, bool> Get, Action<ModulePermissionInput> Set)[] Columns =
    {
        ("View", r => r.CanView, i => i.CanView = true), ("Create", r => r.CanCreate, i => i.CanCreate = true), ("Edit", r => r.CanEdit, i => i.CanEdit = true),
            ("Delete", r => r.CanDelete, i => i.CanDelete = true),
        ("Approve", r => r.CanApprove, i => i.CanApprove = true), ("ManualNumber", r => r.CanManualNumber, i => i.CanManualNumber = true),
            ("Freeze", r => r.CanFreeze, i => i.CanFreeze = true),
        ("Unfreeze", r => r.CanUnfreeze, i => i.CanUnfreeze = true), ("Hold", r => r.CanHold, i => i.CanHold = true),
            ("ReleaseHold", r => r.CanReleaseHold, i => i.CanReleaseHold = true)
    };

    public async Task<List<MatrixModuleRowDto>> ModulesAsync() => (await ModuleNamesAsync()).Select(m => new MatrixModuleRowDto { Module = m }).ToList();

    public async Task<List<MatrixCellsRowDto>> CellsOfRoleAsync(string roleName)
    {
        var modules = await ModuleNamesAsync();
        var rows = (await permissions.GetMatrixAsync()).Where(r => string.Equals(r.RoleName, roleName, StringComparison.Ordinal)
            && modules.Contains(r.ModuleName));
        var cells = rows.SelectMany(r => Columns.Where(c => c.Get(r)).Select(c => r.ModuleName + "|" + c.Column));
        return [new MatrixCellsRowDto { RoleName = roleName, Cells = string.Join(",", cells) }];
    }

    public async Task<MatrixSaveResult> SetRoleAsync(string roleName, string? cells)
    {
        if (string.IsNullOrWhiteSpace(roleName)) return new MatrixSaveResult(false, T("نقش الزامی است.", "The role is required."));
        var inputs = (await ModuleNamesAsync()).ToDictionary(m => m, m => new ModulePermissionInput { ModuleName = m }, StringComparer.Ordinal);
        foreach (var cell in (cells ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = cell.Split('|');
            // an unknown module is ignored: only the modules of the matrix can be saved
            if (parts.Length != 2 || !inputs.TryGetValue(parts[0], out var input)) continue;
            Columns.FirstOrDefault(c => c.Column == parts[1]).Set?.Invoke(input);
        }
        await permissions.SetPermissionsAsync(roleName.Trim(), inputs.Values);
        return new MatrixSaveResult(true, null);
    }
}
