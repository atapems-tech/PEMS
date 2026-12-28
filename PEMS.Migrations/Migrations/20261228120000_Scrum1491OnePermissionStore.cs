using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1491: the rights of the roles stand in RolePermissionGrants only. RolePermissions (the matrix) and RoleModuleActions (named actions) were copied into it at every install and save; their
    /// classes left the EF model, the tables and their rows stay. No role gains or loses a right: the grants decided before and are not changed. What an older table says no to, or a default row never
    /// gave to this installation, is kept as a grant that is switched off, so that the defaults of the permission sets do not give it now.
    /// Only a database from before the grants (none is stored) takes its rights from the two older tables.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261228120000_Scrum1491OnePermissionStore")]
    public partial class Scrum1491OnePermissionStore : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DECLARE @first bit = CASE WHEN EXISTS (SELECT 1 FROM [dbo].[RolePermissionGrants]) THEN 0 ELSE 1 END;
DECLARE @old TABLE ([Role] nvarchar(256), [Resource] nvarchar(100), [Action] nvarchar(100), [Held] int);
INSERT INTO @old SELECT m.[RoleName], m.[ModuleName], f.[Action], f.[Held] FROM [dbo].[RolePermissions] m
    CROSS APPLY (VALUES (N'View', m.[CanView]), (N'Create', m.[CanCreate]), (N'Edit', m.[CanEdit]), (N'Delete', m.[CanDelete]), (N'Approve', m.[CanApprove]), (N'ManualNumber', m.[CanManualNumber]), 
        (N'Freeze', m.[CanFreeze]), (N'Unfreeze', m.[CanUnfreeze]), (N'Hold', m.[CanHold]), (N'ReleaseHold', m.[CanReleaseHold])) f([Action], [Held]);
INSERT INTO @old SELECT a.[RoleName], a.[Module], a.[Action], 1 FROM [dbo].[RoleModuleActions] a;

-- the default rows that were for a new module, a new role or a module without named actions only
IF @first = 0
BEGIN
    DECLARE @default TABLE ([Role] nvarchar(256), [Name] nvarchar(200), [For] nvarchar(10), [Resource] AS LEFT([Name], CHARINDEX(N'.', [Name]) - 1),
        [Action] AS SUBSTRING([Name], CHARINDEX(N'.', [Name]) + 1, 100));
    INSERT INTO @default ([Role], [Name], [For]) SELECT v.[Role], v.[Name], N'module' FROM (VALUES
        (N'DisciplineEngineer', N'WorkRequest.Create'), (N'DisciplineEngineer', N'WorkRequest.View'), (N'EngineeringManager', N'Inspection.Approve'),
        (N'EngineeringManager', N'Inspection.Create'), (N'EngineeringManager', N'Inspection.Delete'), (N'EngineeringManager', N'Inspection.View'),
        (N'EngineeringManager', N'StoreRequisition.Approve'), (N'EngineeringManager', N'StoreRequisition.Create'),
        (N'EngineeringManager', N'StoreRequisition.Delete'), (N'EngineeringManager', N'StoreRequisition.View'),
        (N'EngineeringManager', N'WorkRequest.Approve'), (N'EngineeringManager', N'WorkRequest.Create'),
        (N'EngineeringManager', N'WorkRequest.Delete'), (N'EngineeringManager', N'WorkRequest.View'),
        (N'EngineeringSupervisor', N'Inspection.Approve'), (N'EngineeringSupervisor', N'Inspection.Create'),
        (N'EngineeringSupervisor', N'Inspection.View'), (N'EngineeringSupervisor', N'StoreRequisition.Approve'),
        (N'EngineeringSupervisor', N'StoreRequisition.Create'), (N'EngineeringSupervisor', N'StoreRequisition.View'),
        (N'EngineeringSupervisor', N'WorkRequest.Approve'), (N'EngineeringSupervisor', N'WorkRequest.Create'),
        (N'EngineeringSupervisor', N'WorkRequest.View'), (N'MaintenanceEngineer', N'Inspection.Create'),
        (N'MaintenanceEngineer', N'Inspection.View'), (N'MaintenanceEngineer', N'StoreRequisition.Create'),
        (N'MaintenanceEngineer', N'StoreRequisition.View'), (N'MaintenanceEngineer', N'WorkRequest.Create'),
        (N'MaintenanceEngineer', N'WorkRequest.View'), (N'QAManager', N'Inspection.Create'), (N'QAManager', N'Inspection.View'),
        (N'Viewer', N'Inspection.View'), (N'Viewer', N'StoreRequisition.View'), (N'Viewer', N'WorkRequest.View')) v([Role], [Name]);
    INSERT INTO @default ([Role], [Name], [For]) SELECT v.[Role], v.[Name], N'role' FROM (VALUES
        (N'PRC.Buyer', N'IRN.View'), (N'PRC.Buyer', N'MaterialRequisition.Create'), (N'PRC.Buyer', N'MaterialRequisition.Edit'),
        (N'PRC.Buyer', N'MaterialRequisition.View'), (N'PRC.Buyer', N'PreProcurement.Edit'), (N'PRC.Buyer', N'PreProcurement.View'),
        (N'PRC.Buyer', N'ProcurementPackage.View'), (N'PRC.Manager', N'MaterialRequisition.Edit'), (N'PRC.Manager', N'MaterialRequisition.View'),
        (N'PRC.Manager', N'PreProcurement.Approve'), (N'PRC.Manager', N'PreProcurement.Edit'), (N'PRC.Manager', N'PreProcurement.View'),
        (N'PRC.Manager', N'ProcurementPackage.View'), (N'WH.Manager', N'Barcode.View'), (N'WH.Manager', N'IRN.Edit'), (N'WH.Manager', N'IRN.View'),
        (N'WH.Manager', N'InventoryMasterData.Edit'), (N'WH.Manager', N'InventoryMasterData.View'), (N'WH.Manager', N'MaterialItem.Edit'),
        (N'WH.Manager', N'MaterialItem.View'), (N'WH.Manager', N'StoreRequisition.Approve'), (N'WH.Manager', N'StoreRequisition.View'),
        (N'WH.Storekeeper', N'Barcode.Create'), (N'WH.Storekeeper', N'Barcode.View'), (N'WH.Storekeeper', N'IRN.Create'),
        (N'WH.Storekeeper', N'IRN.Edit'), (N'WH.Storekeeper', N'IRN.View'), (N'WH.Storekeeper', N'InventoryMasterData.Create'),
        (N'WH.Storekeeper', N'InventoryMasterData.Edit'), (N'WH.Storekeeper', N'InventoryMasterData.View'),
        (N'WH.Storekeeper', N'MaterialItem.Create'), (N'WH.Storekeeper', N'MaterialItem.Edit'), (N'WH.Storekeeper', N'MaterialItem.View'),
        (N'WH.Storekeeper', N'StoreRequisition.Create'), (N'WH.Storekeeper', N'StoreRequisition.Edit'),
        (N'WH.Storekeeper', N'StoreRequisition.View')) v([Role], [Name]);
    INSERT INTO @default ([Role], [Name], [For]) SELECT v.[Role], v.[Name], N'action' FROM (VALUES
        (N'EngineeringManager', N'ExecutionGate.StartWork'), (N'EngineeringManager', N'ExecutionGate.View'),
        (N'EngineeringManager', N'GasTest.Create'), (N'EngineeringManager', N'GasTest.Invalidate'), (N'EngineeringManager', N'GasTest.View'),
        (N'EngineeringManager', N'LOTO.Cancel'), (N'EngineeringManager', N'LOTO.Create'), (N'EngineeringManager', N'LOTO.Deisolate'),
        (N'EngineeringManager', N'LOTO.Isolate'), (N'EngineeringManager', N'LOTO.Verify'), (N'EngineeringManager', N'LOTO.View'),
        (N'EngineeringManager', N'Permit.Approve'), (N'EngineeringManager', N'Permit.Cancel'), (N'EngineeringManager', N'Permit.Close'),
        (N'EngineeringManager', N'Permit.Create'), (N'EngineeringManager', N'Permit.Edit'), (N'EngineeringManager', N'Permit.Issue'),
        (N'EngineeringManager', N'Permit.Reject'), (N'EngineeringManager', N'Permit.Resume'), (N'EngineeringManager', N'Permit.Revoke'),
        (N'EngineeringManager', N'Permit.Submit'), (N'EngineeringManager', N'Permit.Suspend'), (N'EngineeringManager', N'Permit.View'),
        (N'EngineeringManager', N'ShiftHandover.Acknowledge'), (N'EngineeringManager', N'ShiftHandover.Complete'),
        (N'EngineeringManager', N'ShiftHandover.Create'), (N'EngineeringManager', N'ShiftHandover.Prepare'),
        (N'EngineeringManager', N'ShiftHandover.View'), (N'EngineeringManager', N'Simops.AcceptRisk'), (N'EngineeringManager', N'Simops.Confirm'),
        (N'EngineeringManager', N'Simops.Create'), (N'EngineeringManager', N'Simops.Resolve'), (N'EngineeringManager', N'Simops.View'),
        (N'EngineeringManager', N'StoreRequisition.Approve'), (N'EngineeringManager', N'StoreRequisition.Cancel'),
        (N'EngineeringManager', N'StoreRequisition.Close'), (N'EngineeringManager', N'StoreRequisition.CloseShort'),
        (N'EngineeringManager', N'StoreRequisition.Create'), (N'EngineeringManager', N'StoreRequisition.Issue'),
        (N'EngineeringManager', N'StoreRequisition.Reject'), (N'EngineeringManager', N'StoreRequisition.Reserve'),
        (N'EngineeringManager', N'StoreRequisition.SetApprovedQuantity'), (N'EngineeringManager', N'StoreRequisition.Submit'),
        (N'EngineeringManager', N'StoreRequisition.View'), (N'EngineeringSupervisor', N'ExecutionGate.StartWork'),
        (N'EngineeringSupervisor', N'ExecutionGate.View'), (N'EngineeringSupervisor', N'GasTest.Create'),
        (N'EngineeringSupervisor', N'GasTest.Invalidate'), (N'EngineeringSupervisor', N'GasTest.View'), (N'EngineeringSupervisor', N'LOTO.Cancel'),
        (N'EngineeringSupervisor', N'LOTO.Create'), (N'EngineeringSupervisor', N'LOTO.Deisolate'), (N'EngineeringSupervisor', N'LOTO.Isolate'),
        (N'EngineeringSupervisor', N'LOTO.Verify'), (N'EngineeringSupervisor', N'LOTO.View'), (N'EngineeringSupervisor', N'Permit.Approve'),
        (N'EngineeringSupervisor', N'Permit.Cancel'), (N'EngineeringSupervisor', N'Permit.Create'), (N'EngineeringSupervisor', N'Permit.Edit'),
        (N'EngineeringSupervisor', N'Permit.Issue'), (N'EngineeringSupervisor', N'Permit.Reject'), (N'EngineeringSupervisor', N'Permit.Resume'),
        (N'EngineeringSupervisor', N'Permit.Submit'), (N'EngineeringSupervisor', N'Permit.Suspend'), (N'EngineeringSupervisor', N'Permit.View'),
        (N'EngineeringSupervisor', N'ShiftHandover.Acknowledge'), (N'EngineeringSupervisor', N'ShiftHandover.Complete'),
        (N'EngineeringSupervisor', N'ShiftHandover.Create'), (N'EngineeringSupervisor', N'ShiftHandover.Prepare'),
        (N'EngineeringSupervisor', N'ShiftHandover.View'), (N'EngineeringSupervisor', N'Simops.AcceptRisk'),
        (N'EngineeringSupervisor', N'Simops.Confirm'), (N'EngineeringSupervisor', N'Simops.Create'), (N'EngineeringSupervisor', N'Simops.Resolve'),
        (N'EngineeringSupervisor', N'Simops.View'), (N'EngineeringSupervisor', N'StoreRequisition.Approve'),
        (N'EngineeringSupervisor', N'StoreRequisition.Cancel'), (N'EngineeringSupervisor', N'StoreRequisition.Close'),
        (N'EngineeringSupervisor', N'StoreRequisition.CloseShort'), (N'EngineeringSupervisor', N'StoreRequisition.Create'),
        (N'EngineeringSupervisor', N'StoreRequisition.Issue'), (N'EngineeringSupervisor', N'StoreRequisition.Reject'),
        (N'EngineeringSupervisor', N'StoreRequisition.Reserve'), (N'EngineeringSupervisor', N'StoreRequisition.SetApprovedQuantity'),
        (N'EngineeringSupervisor', N'StoreRequisition.Submit'), (N'EngineeringSupervisor', N'StoreRequisition.View'),
        (N'MaintenanceEngineer', N'ExecutionGate.View'), (N'MaintenanceEngineer', N'GasTest.Create'), (N'MaintenanceEngineer', N'GasTest.View'),
        (N'MaintenanceEngineer', N'LOTO.Cancel'), (N'MaintenanceEngineer', N'LOTO.Create'), (N'MaintenanceEngineer', N'LOTO.Deisolate'),
        (N'MaintenanceEngineer', N'LOTO.Isolate'), (N'MaintenanceEngineer', N'LOTO.View'), (N'MaintenanceEngineer', N'Permit.Approve'),
        (N'MaintenanceEngineer', N'Permit.Cancel'), (N'MaintenanceEngineer', N'Permit.Create'), (N'MaintenanceEngineer', N'Permit.Edit'),
        (N'MaintenanceEngineer', N'Permit.Reject'), (N'MaintenanceEngineer', N'Permit.Submit'), (N'MaintenanceEngineer', N'Permit.View'),
        (N'MaintenanceEngineer', N'ShiftHandover.Acknowledge'), (N'MaintenanceEngineer', N'ShiftHandover.Complete'),
        (N'MaintenanceEngineer', N'ShiftHandover.Create'), (N'MaintenanceEngineer', N'ShiftHandover.Prepare'),
        (N'MaintenanceEngineer', N'ShiftHandover.View'), (N'MaintenanceEngineer', N'Simops.Create'), (N'MaintenanceEngineer', N'Simops.View'),
        (N'MaintenanceEngineer', N'StoreRequisition.Create'), (N'MaintenanceEngineer', N'StoreRequisition.Submit'),
        (N'MaintenanceEngineer', N'StoreRequisition.View'), (N'QAManager', N'ExecutionGate.View'), (N'QAManager', N'GasTest.View'),
        (N'QAManager', N'LOTO.View'), (N'QAManager', N'Permit.Approve'), (N'QAManager', N'Permit.Reject'), (N'QAManager', N'Permit.View'),
        (N'QAManager', N'ShiftHandover.View'), (N'QAManager', N'Simops.View'), (N'Viewer', N'ExecutionGate.View'), (N'Viewer', N'GasTest.View'),
        (N'Viewer', N'LOTO.View'), (N'Viewer', N'Permit.View'), (N'Viewer', N'ShiftHandover.View'), (N'Viewer', N'Simops.View'),
        (N'Viewer', N'StoreRequisition.View'), (N'WH.Manager', N'StoreRequisition.Approve'), (N'WH.Manager', N'StoreRequisition.Cancel'),
        (N'WH.Manager', N'StoreRequisition.Close'), (N'WH.Manager', N'StoreRequisition.CloseShort'), (N'WH.Manager', N'StoreRequisition.Create'),
        (N'WH.Manager', N'StoreRequisition.Issue'), (N'WH.Manager', N'StoreRequisition.Reject'), (N'WH.Manager', N'StoreRequisition.Reserve'),
        (N'WH.Manager', N'StoreRequisition.SetApprovedQuantity'), (N'WH.Manager', N'StoreRequisition.Submit'),
        (N'WH.Manager', N'StoreRequisition.View'), (N'WH.Storekeeper', N'StoreRequisition.Close'), (N'WH.Storekeeper', N'StoreRequisition.Create'),
        (N'WH.Storekeeper', N'StoreRequisition.Issue'), (N'WH.Storekeeper', N'StoreRequisition.Reserve'),
        (N'WH.Storekeeper', N'StoreRequisition.Submit'), (N'WH.Storekeeper', N'StoreRequisition.View')) v([Role], [Name]);
    INSERT INTO @old SELECT d.[Role], d.[Resource], d.[Action], 0 FROM @default d
    WHERE d.[For] = N'role' AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] m WHERE m.[RoleName] = d.[Role] AND m.[ModuleName] = d.[Resource])
        OR d.[For] = N'module' AND EXISTS (SELECT 1 FROM [dbo].[RolePermissions] m WHERE m.[ModuleName] = d.[Resource])
            AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] m WHERE m.[RoleName] = d.[Role] AND m.[ModuleName] = d.[Resource])
        OR d.[For] = N'action' AND EXISTS (SELECT 1 FROM [dbo].[RoleModuleActions] a WHERE a.[Module] = d.[Resource])
            AND NOT EXISTS (SELECT 1 FROM [dbo].[RoleModuleActions] a WHERE a.[RoleName] = d.[Role] AND a.[Module] = d.[Resource] AND a.[Action] = d.[Action]);
END

INSERT INTO [dbo].[Permissions] ([Name], [ResourceName], [ActionName], [IsDestructive], [IsActive], [CreatedDate])
SELECT o.[Resource] + N'.' + o.[Action], MIN(o.[Resource]), MIN(o.[Action]),
    MAX(CASE WHEN o.[Action] IN (N'Delete', N'Cancel', N'Reject', N'Approve', N'Issue', N'Close', N'Freeze', N'Unfreeze', N'Hold', N'ReleaseHold', N'Revoke', N'Isolate', N'Deisolate', N'Suspend', N'Resume') THEN 1 ELSE 0 END), 1, GETDATE()
FROM @old o WHERE NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] p WHERE p.[Name] = o.[Resource] + N'.' + o.[Action])
GROUP BY o.[Resource] + N'.' + o.[Action];

INSERT INTO [dbo].[RolePermissionGrants] ([RoleId], [PermissionId], [IsActive], [CreatedDate])
SELECT r.[Id], p.[PermissionId], CASE WHEN @first = 1 THEN MAX(o.[Held]) ELSE 0 END, GETDATE()
FROM @old o JOIN [dbo].[AspNetRoles] r ON r.[Name] = o.[Role] JOIN [dbo].[Permissions] p ON p.[Name] = o.[Resource] + N'.' + o.[Action]
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissionGrants] g WHERE g.[RoleId] = r.[Id] AND g.[PermissionId] = p.[PermissionId])
GROUP BY r.[Id], p.[PermissionId];");
        }

        /// <summary>The way back: the two older tables say again what the grants say, because the version before copies them over the grants at its next install.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DECLARE @held TABLE ([Role] nvarchar(256), [Name] nvarchar(200));
INSERT INTO @held SELECT r.[Name], p.[Name] FROM [dbo].[RolePermissionGrants] g JOIN [dbo].[AspNetRoles] r ON r.[Id] = g.[RoleId]
    JOIN [dbo].[Permissions] p ON p.[PermissionId] = g.[PermissionId] WHERE g.[IsActive] = 1;
UPDATE m SET
        [CanView] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.View') THEN 1 ELSE 0 END,
        [CanCreate] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.Create') THEN 1 ELSE 0 END,
        [CanEdit] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.Edit') THEN 1 ELSE 0 END,
        [CanDelete] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.Delete') THEN 1 ELSE 0 END,
        [CanApprove] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.Approve') THEN 1 ELSE 0 END,
        [CanManualNumber] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.ManualNumber') THEN 1 ELSE 0 END,
        [CanFreeze] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.Freeze') THEN 1 ELSE 0 END,
        [CanUnfreeze] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.Unfreeze') THEN 1 ELSE 0 END,
        [CanHold] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.Hold') THEN 1 ELSE 0 END,
        [CanReleaseHold] = CASE WHEN EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = m.[RoleName] AND h.[Name] = m.[ModuleName] + N'.ReleaseHold') THEN 1 ELSE 0 END
FROM [dbo].[RolePermissions] m WHERE EXISTS (SELECT 1 FROM [dbo].[AspNetRoles] r WHERE r.[Name] = m.[RoleName]);
DELETE a FROM [dbo].[RoleModuleActions] a WHERE EXISTS (SELECT 1 FROM [dbo].[AspNetRoles] r WHERE r.[Name] = a.[RoleName])
    AND NOT EXISTS (SELECT 1 FROM @held h WHERE h.[Role] = a.[RoleName] AND h.[Name] = a.[Module] + N'.' + a.[Action]);");
        }
    }
}
