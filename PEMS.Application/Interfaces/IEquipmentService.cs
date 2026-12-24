using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

public interface IEquipmentService
{
    Task<EquipmentPassportDto?> GetPassportAsync(int equipmentId);

}

