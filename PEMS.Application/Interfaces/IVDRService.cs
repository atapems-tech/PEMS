using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public interface IVDRService
{
    Task<VDRItemDto?> GetByIdAsync(int id);
}
