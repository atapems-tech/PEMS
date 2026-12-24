using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>Keeps the rows read from a table as a batch to review; no row writes an instrument before a person confirms it.</summary>
public interface ITableExtractionImportService
{
    Task<int> StageAsync(int attachmentId, string extractionMethod, List<TableExtractionRowInput> rows, int? createdById);
}
