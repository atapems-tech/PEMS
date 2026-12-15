using PEMS.Web.Security;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Workspace;

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module workspace: the operations of the area ExecutiveDashboard, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-832: the data of the executive dashboard; the same rules as the old ExecutiveDashboardController.Data.
/// Contract: SCRUM-832: the JSON the executive dashboard bundle reads (served at /x/executive-dashboard-data), as an operation. Every section is filled only with the View right of its own module, and without the right to view all disciplines the engineering numbers are limited to the discipline of the employee (the rules of the old controller).
/// </summary>
public sealed class ExecutiveDashboardFunctions(IExecutiveDashboardService dashboard, ICurrentUserService currentUser, IPermissionService permissions, IAccessControlService accessControl, PEMSDbContext context)
{
    [PEMS.Application.Common.PemsOperation("ExecutiveDashboard", "Data")]
    public async Task<ExecutiveDashboardDto> DataAsync(int? projectId = null)
    {
        var roles = currentUser.Roles;
        var request = new ExecutiveDashboardRequest
        {
            ProjectId = projectId,
            CanViewEngineering = await permissions.HasPermissionAsync(roles, "EngineeringDocuments", "View"),
            CanViewVdr = await permissions.HasPermissionAsync(roles, "VDR", "View"),
            CanViewProcurement = await permissions.HasPermissionAsync(roles, "MaterialRequisition", "View")
                                 || await permissions.HasPermissionAsync(roles, "ProcurementPackage", "View"),
            CanViewCmms = await permissions.HasPermissionAsync(roles, "WorkOrder", "View"),
            CanViewCorrespondence = await permissions.HasPermissionAsync(roles, "Correspondence", "View")
        };

        // the rule of the engineering document list: without ViewAllDisciplines only the discipline of the employee (and documents without a discipline)
        var canViewAllDisciplines = (await accessControl.AuthorizeForRolesAsync(roles, "EngineeringDocuments", "ViewAllDisciplines")).Allowed;
        if (!canViewAllDisciplines)
        {
            request.RestrictToOwnDiscipline = true;
            if (currentUser.UserId.HasValue)
            {
                var userId = currentUser.UserId.Value;
                request.OwnDisciplineId = await context.Users.Where(u => u.Id == userId && u.EmployeeId != null)
                    .Join(context.Employees, u => u.EmployeeId, e => (int?)e.EmployeeId, (u, e) => (int?)e.DisciplineId)
                    .FirstOrDefaultAsync();
            }
        }

        return await dashboard.GetAsync(request);
    }
}
