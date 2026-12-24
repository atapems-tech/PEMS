using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

public interface IEngineeringDocumentRepository
{
    Task<EngineeringDocumentSummaryCountsDto> GetSummaryCountsAsync(bool restrictToDiscipline, int? disciplineId);

    Task<List<EngineeringRevisionQualityDto>> GetRevisionQualityAsync(bool restrictToDiscipline, int? disciplineId, int? minRevisionCount, int? projectId = null);

    Task<EngineeringDocument?> GetByIdAsync(int id);

    Task<string?> GetEmployeeSignaturePathAsync(int? employeeId);
}
