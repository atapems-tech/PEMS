using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Workspace;

/// <summary>The signed-in user's own profile (one row): the employee behind the account and the stored photo and signature (paths of this site, empty when there are none); <c>Message</c> says when no employee is linked to the account.</summary>
public sealed record MyProfileRow(string FullName, string Position, string PersonnelCode, string PhotoUrl, string SignatureUrl, string Message);

/// <summary>
/// SCRUM-1331 (W3-S): in the named-function home of the module workspace: the operations of the area MyProfile, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-729: what MyProfileController showed, as an operation: the employee found through the user name. SCRUM-1173: the photo and the signature are saved by the image.save handler.
/// Contract: The My Profile page as operations (SCRUM-729): every user manages only the employee linked to their own account (found by the signed-in user name, never by an id from the input).
/// </summary>
public sealed class MyProfileFunctions(PEMSDbContext context)
{
    private const string NoEmployee = "کارمند مرتبط با این حساب کاربری یافت نشد - برای ثبت عکس/امضا باید حساب شما به یک رکورد Employee وصل باشد.";

    private async Task<Employee?> EmployeeAsync(string userName)
    {
        if (string.IsNullOrEmpty(userName)) return null;
        var employeeId = await context.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        return employeeId.HasValue ? await context.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId.Value) : null;
    }

    [PEMS.Application.Common.PemsOperation("MyProfile", "Profile")]
    public async Task<List<MyProfileRow>> ProfileAsync(string userName)
    {
        var e = await EmployeeAsync(userName);
        return e is null ? [new MyProfileRow("", "", "", "", "", NoEmployee)]
            : [new MyProfileRow(e.FirstName + " " + e.LastName, e.Position ?? "", e.PersonnelCode ?? "", e.PhotoPath ?? "", e.SignaturePath ?? "", "")];
    }
}
