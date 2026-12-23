using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1111: teams, positions and assignments are the organization models. What is left here are the two maintenance group writes of the maintenance master data.</summary>
public class OrganizationStructureService(PEMSDbContext _context) : IOrganizationStructureService
{
    public async Task<int> CreateGroupAsync(string code, string name, int disciplineId, int? parentMaintenanceGroupId, string? description)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            throw new Exception("کد و نام گروه تعمیراتی الزامی هستند.");

        if (!await _context.Disciplines.AnyAsync(x => x.DisciplineId == disciplineId))
            throw new Exception("دیسیپلین یافت نشد.");

        if (parentMaintenanceGroupId.HasValue &&
            !await _context.MaintenanceGroups.AnyAsync(x => x.MaintenanceGroupId == parentMaintenanceGroupId.Value))
            throw new Exception("گروه والد یافت نشد.");

        var duplicate = await _context.MaintenanceGroups
            .AnyAsync(x => x.Name == name.Trim() || x.Code == code.Trim());
        if (duplicate)
            throw new Exception("گروه تعمیراتی با همین کد یا نام از قبل وجود دارد.");

        var group = new MaintenanceGroup
        {
            Code = code.Trim(),
            Name = name.Trim(),
            DisciplineId = disciplineId,
            ParentMaintenanceGroupId = parentMaintenanceGroupId,
            Description = description,
            IsActive = true,
            CreatedDate = DateTime.Now
        };

        await _context.MaintenanceGroups.AddAsync(group);
        await _context.SaveChangesAsync();
        return group.MaintenanceGroupId;
    }

    public async Task MoveGroupAsync(int maintenanceGroupId, int? newParentMaintenanceGroupId)
    {
        var group = await _context.MaintenanceGroups.FirstOrDefaultAsync(x => x.MaintenanceGroupId == maintenanceGroupId);
        if (group == null) throw new Exception("گروه تعمیراتی یافت نشد.");

        if (newParentMaintenanceGroupId.HasValue)
        {
            if (newParentMaintenanceGroupId.Value == maintenanceGroupId)
                throw new Exception("یک گروه نمی‌تواند والد خودش باشد.");

            var newParent = await _context.MaintenanceGroups
                .FirstOrDefaultAsync(x => x.MaintenanceGroupId == newParentMaintenanceGroupId.Value);
            if (newParent == null) throw new Exception("گروه والد جدید یافت نشد.");

            if (await IsDescendantOfAsync(candidateAncestorId: maintenanceGroupId, nodeId: newParentMaintenanceGroupId.Value,
                    getParentId: async id => (await _context.MaintenanceGroups.Where(x => x.MaintenanceGroupId == id)
                        .Select(x => (int?)x.ParentMaintenanceGroupId).FirstOrDefaultAsync())))
            {
                throw new Exception("این جابه‌جایی یک سلسله‌مراتب چرخه‌ای می‌سازد (گروه مقصد زیرمجموعه‌ی همین گروه است).");
            }
        }

        group.ParentMaintenanceGroupId = newParentMaintenanceGroupId;
        await _context.SaveChangesAsync();
    }

    private static async Task<bool> IsDescendantOfAsync(int candidateAncestorId, int nodeId, Func<int, Task<int?>> getParentId)
    {
        var current = (int?)nodeId;
        var guard = 0;
        while (current.HasValue && guard++ < 100000)
        {
            if (current.Value == candidateAncestorId) return true;
            current = await getParentId(current.Value);
        }
        return false;
    }
}
