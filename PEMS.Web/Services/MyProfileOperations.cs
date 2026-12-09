using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

/// <summary>SCRUM-729: what MyProfileController showed, as an operation: the employee found through the user name. SCRUM-1173: the photo and the signature are saved by the image.save handler.</summary>
public sealed class MyProfileOperations(PEMSDbContext context) : IMyProfileOperations
{
    private const string NoEmployee = "کارمند مرتبط با این حساب کاربری یافت نشد - برای ثبت عکس/امضا باید حساب شما به یک رکورد Employee وصل باشد.";

    private async Task<Employee?> EmployeeAsync(string userName)
    {
        if (string.IsNullOrEmpty(userName)) return null;
        var employeeId = await context.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        return employeeId.HasValue ? await context.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId.Value) : null;
    }

    public async Task<List<MyProfileRow>> ProfileAsync(string userName)
    {
        var e = await EmployeeAsync(userName);
        return e is null ? [new MyProfileRow("", "", "", "", "", NoEmployee)]
            : [new MyProfileRow(e.FirstName + " " + e.LastName, e.Position ?? "", e.PersonnelCode ?? "", e.PhotoPath ?? "", e.SignaturePath ?? "", "")];
    }
}
