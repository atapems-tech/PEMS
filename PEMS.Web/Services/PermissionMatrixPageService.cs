using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Web.Services;

/// <summary>The permission matrix of the roles: the modules it lists are also the allow-list of what can be saved. A cell is <c>Module|Action</c>.</summary>
public sealed class PermissionMatrixPageService(IPermissionService permissions, IDefinitionStore definitions) : IPermissionMatrixPageService
{
    private Task<IReadOnlyList<string>> ModuleNamesAsync() => ModuleSettings.NamesAsync(definitions, ModuleSettings.PermissionMatrix);

    private async Task<List<string>> RightsAsync()
        => (await ModuleNamesAsync()).SelectMany(module => Permission.Standard.Select(action => module + "." + action)).ToList();

    public async Task<List<MatrixModuleRowDto>> ModulesAsync() => (await ModuleNamesAsync()).Select(m => new MatrixModuleRowDto { Module = m }).ToList();

    public async Task<List<MatrixCellsRowDto>> CellsOfRoleAsync(string roleName)
    {
        var rights = await RightsAsync();
        var held = (await permissions.HeldAsync(roleName, rights)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [new MatrixCellsRowDto { RoleName = roleName, Cells = string.Join(",", rights.Where(held.Contains).Select(right => right.Replace('.', '|'))) }];
    }

    public async Task<MatrixSaveResult> SetRoleAsync(string roleName, string? cells)
    {
        if (string.IsNullOrWhiteSpace(roleName)) return new MatrixSaveResult(false, T("نقش الزامی است.", "The role is required."));
        var ticked = (cells ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(cell => cell.Replace('|', '.')).ToHashSet(StringComparer.Ordinal);
        // only the rights of the matrix are saved; another cell is ignored
        return await permissions.SetAsync(roleName.Trim(), await RightsAsync(), ticked) ? new MatrixSaveResult(true, null)
            : new MatrixSaveResult(false, T("این نقش پیدا نشد.", "There is no such role."));
    }
}
