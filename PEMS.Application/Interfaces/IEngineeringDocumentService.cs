using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public interface IEngineeringDocumentService
{
    Task<EngineeringDocumentSummaryCountsDto> GetSummaryCountsAsync(bool restrictToDiscipline, int? disciplineId);

    Task<List<EngineeringRevisionQualityDto>> GetRevisionQualityAsync(bool restrictToDiscipline, int? disciplineId, int? minRevisionCount, int? projectId = null);

    Task<EngineeringDocumentDto?> GetByIdAsync(int id);
}
