namespace PEMS.Application.DTOs;

/// <summary>کاربر اجراکننده (از سشن سمت‌سرور، هرگز از ورودی فرم).</summary>
public sealed record WorkOrderActor(int? EmployeeId, IReadOnlyList<string> Roles);
