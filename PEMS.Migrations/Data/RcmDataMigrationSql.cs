namespace PEMS.Persistence.DataMigrations;

/// <summary>
/// The data step of the released migration 20261013070629_RcmClassLevelStrategy, which calls it by this name and may not be edited: old labels to stable codes, a strategy of one tag to a template with
/// an assignment, the plans linked to it. Idempotent, no row is lost. The SQL is written out, so an old database is changed the same way whatever the program becomes. It goes with the
/// migration, when no supported release is older than 2026-10-13.
/// </summary>
public static class RcmDataMigrationSql
{
    public static readonly string[] UpStatements =
    [
        "UPDATE MaintenanceStrategies SET FamilyId = NEWID() WHERE FamilyId = '00000000-0000-0000-0000-000000000000'",
        "UPDATE MaintenanceStrategies SET StrategyType = CASE LOWER(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(StrategyType)),N' ',N''),N'-',N''),N'_',N''),NCHAR(8204),N''))" +
            " WHEN N'preventive' THEN N'Preventive' WHEN N'پیشگیرانه' THEN N'Preventive' WHEN N'pm' THEN N'Preventive' WHEN N'predictive' THEN N'Predictive'" +
            " WHEN N'پیشبینانه' THEN N'Predictive' WHEN N'پیشبینی' THEN N'Predictive' WHEN N'pdm' THEN N'Predictive' WHEN N'cbm' THEN N'CBM' WHEN N'مبتنیبروضعیت' THEN N'CBM'" +
            " WHEN N'پایشوضعیت' THEN N'CBM' WHEN N'corrective' THEN N'Corrective' WHEN N'اصلاحی' THEN N'Corrective' WHEN N'cm' THEN N'Corrective'" +
            " WHEN N'runtofailure' THEN N'RunToFailure' WHEN N'rtf' THEN N'RunToFailure' WHEN N'اجراتاخرابی' THEN N'RunToFailure' WHEN N'failurefinding' THEN N'FailureFinding'" +
            " WHEN N'redesign' THEN N'Redesign' WHEN N'بازطراحی' THEN N'Redesign' ELSE StrategyType END WHERE StrategyType IS NOT NULL",
        "UPDATE MaintenanceStrategies SET ConsequenceCategory = CASE LOWER(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(ConsequenceCategory)),N' ',N''),N'-',N''),N'_',N''),NCHAR(8204),N''))" +
            " WHEN N'safety' THEN N'Safety' WHEN N'ایمنی' THEN N'Safety' WHEN N'environmental' THEN N'Environmental' WHEN N'environment' THEN N'Environmental'" +
            " WHEN N'زیستمحیطی' THEN N'Environmental' WHEN N'محیطزیست' THEN N'Environmental' WHEN N'operational' THEN N'Operational' WHEN N'production' THEN N'Operational'" +
            " WHEN N'عملیاتی' THEN N'Operational' WHEN N'تولیدی' THEN N'Operational' WHEN N'economic' THEN N'NonOperational' WHEN N'nonoperational' THEN N'NonOperational'" +
            " WHEN N'اقتصادی' THEN N'NonOperational' WHEN N'غیرعملیاتی' THEN N'NonOperational' WHEN N'hidden' THEN N'Hidden' WHEN N'پنهان' THEN N'Hidden' ELSE ConsequenceCategory END" +
            " WHERE ConsequenceCategory IS NOT NULL",
        "UPDATE MaintenanceStrategies SET Frequency = CASE LOWER(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(Frequency)),N' ',N''),N'-',N''),N'_',N''),NCHAR(8204),N''))" +
            " WHEN N'daily' THEN N'Daily' WHEN N'روزانه' THEN N'Daily' WHEN N'weekly' THEN N'Weekly' WHEN N'هفتگی' THEN N'Weekly' WHEN N'monthly' THEN N'Monthly'" +
            " WHEN N'ماهانه' THEN N'Monthly' WHEN N'ماهیانه' THEN N'Monthly' WHEN N'quarterly' THEN N'Quarterly' WHEN N'سهماهه' THEN N'Quarterly' WHEN N'فصلی' THEN N'Quarterly'" +
            " WHEN N'semiannual' THEN N'SemiAnnual' WHEN N'ششماهه' THEN N'SemiAnnual' WHEN N'yearly' THEN N'Yearly' WHEN N'annual' THEN N'Yearly' WHEN N'سالانه' THEN N'Yearly'" +
            " WHEN N'سالیانه' THEN N'Yearly' ELSE Frequency END WHERE Frequency IS NOT NULL",
        "UPDATE MaintenanceStrategies SET IsHiddenFailure = 1 WHERE ConsequenceCategory = N'Hidden' AND IsHiddenFailure = 0",
        "UPDATE MaintenanceStrategies SET DefaultIntervalDays = CASE Frequency WHEN N'Daily' THEN 1 WHEN N'Weekly' THEN 7 WHEN N'Monthly' THEN 30 WHEN N'Quarterly' THEN 91" +
            " WHEN N'SemiAnnual' THEN 182 WHEN N'Yearly' THEN 365 END" +
            " WHERE DefaultIntervalDays IS NULL AND Frequency IN (N'Daily', N'Weekly', N'Monthly', N'Quarterly', N'SemiAnnual', N'Yearly')",
        "UPDATE s SET s.EquipmentClassId = e.EquipmentClassId FROM MaintenanceStrategies s JOIN Equipments e ON e.EquipmentId = s.EquipmentId" +
            " WHERE s.EquipmentClassId IS NULL AND e.EquipmentClassId IS NOT NULL",
        "UPDATE s SET s.FailureModeId = fm.FailureModeId, s.FailureModeCode = fm.Code FROM MaintenanceStrategies s CROSS APPLY (SELECT TOP 1 m.FailureModeId, m.Code" +
            " FROM FailureModes m WHERE m.IsActive = 1 AND (m.Code = s.FailureModeCode OR LOWER(m.Name) = LOWER(s.FailureModeCode))" +
            " ORDER BY CASE WHEN m.EquipmentClassId = s.EquipmentClassId THEN 0 WHEN m.EquipmentClassId IS NULL THEN 1 ELSE 2 END) fm" +
            " WHERE s.FailureModeId IS NULL AND s.FailureModeCode IS NOT NULL",
        "UPDATE s SET s.Status = CASE WHEN s.IsActive = 1 THEN N'Active' ELSE N'Retired' END," +
            " s.RetiredAt = CASE WHEN s.IsActive = 0 THEN COALESCE(s.RetiredAt, GETDATE()) ELSE s.RetiredAt END FROM MaintenanceStrategies s" +
            " WHERE s.Status = N'Draft' AND s.EquipmentId IS NOT NULL AND s.SupersedesStrategyId IS NULL AND NOT EXISTS (SELECT 1 FROM MaintenanceStrategyHistories h" +
            " WHERE h.MaintenanceStrategyId = s.MaintenanceStrategyId)",
        "UPDATE s SET s.Status = N'Draft' FROM MaintenanceStrategies s" +
            " WHERE s.Status = N'Active' AND s.IsActive = 1 AND (s.StrategyType IN (N'RunToFailure', N'Corrective') AND (s.ConsequenceCategory IN (N'Safety', N'Environmental', N'Hidden') OR s.IsHiddenFailure = 1))",
        "UPDATE s SET s.ReviewDate = COALESCE(s.ReviewDate, GETDATE()) FROM MaintenanceStrategies s" +
            " WHERE s.Status = N'Active' AND s.EquipmentId IS NOT NULL AND (s.FailureModeId IS NULL OR LEN(LTRIM(RTRIM(COALESCE(s.Justification, N'')))) < 20)",
        "INSERT INTO MaintenanceStrategyAssignments (MaintenanceStrategyId, EquipmentId, Status, AssignedDate, OverrideStatus, IsActive, CreatedDate, CreatedBy)" +
            " SELECT s.MaintenanceStrategyId, s.EquipmentId, CASE WHEN s.IsActive = 1 THEN N'Active' ELSE N'Retired' END, s.CreatedDate, N'None', s.IsActive, s.CreatedDate, N'RcmMigration'" +
            " FROM MaintenanceStrategies s WHERE s.EquipmentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM MaintenanceStrategyAssignments a" +
            " WHERE a.MaintenanceStrategyId = s.MaintenanceStrategyId AND a.EquipmentId = s.EquipmentId)",
        "UPDATE p SET p.MaintenanceStrategyAssignmentId = a.MaintenanceStrategyAssignmentId FROM MaintenancePlans p" +
            " JOIN MaintenanceStrategyAssignments a ON a.MaintenanceStrategyId = p.MaintenanceStrategyId AND a.EquipmentId = p.EquipmentId" +
            " WHERE p.MaintenanceStrategyAssignmentId IS NULL",
        "INSERT INTO MaintenanceStrategyHistories (MaintenanceStrategyId, MaintenanceStrategyAssignmentId, VersionNumber, Action, FromStatus, ToStatus, Comment, ActorName, Timestamp)" +
            " SELECT s.MaintenanceStrategyId, NULL, s.VersionNumber, N'Created', NULL, s.Status, N'Migrated from tag-level strategy', N'RcmMigration', GETDATE()" +
            " FROM MaintenanceStrategies s WHERE s.EquipmentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM MaintenanceStrategyHistories h" +
            " WHERE h.MaintenanceStrategyId = s.MaintenanceStrategyId)",
    ];
}
