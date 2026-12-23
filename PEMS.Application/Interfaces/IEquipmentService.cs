using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

public interface IEquipmentService
{
    // طبق سند «PEMS — Global Data Grid Standard» (فاز ۵C - Equipment Reconciliation):
    // GetAllAsync بدون Skip/Take کل جدول را برمی‌گرداند - این متد جدید همان فیلترها را در SQL
    // صفحه‌بندی می‌کند. GetAllAsync دست‌نخورده باقی می‌ماند (فقط همین یک فراخوان‌کننده دارد:
    // EquipmentController.Index، که به این متد سوییچ می‌کند).
    Task<PagedResult<EquipmentDto>> GetPagedAsync(
        int page = 1, int pageSize = 50, int? projectId = null, int? disciplineId = null,
        string? equipmentType = null, string? status = null, string? q = null);

    Task<EquipmentPassportDto?> GetPassportAsync(int equipmentId);

}

