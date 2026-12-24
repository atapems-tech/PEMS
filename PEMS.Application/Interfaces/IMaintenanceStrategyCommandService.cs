using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>The check and the create the strategy import runs for each row; the errors are codes (OpResult.Errors), never exceptions.</summary>
public interface IMaintenanceStrategyCommandService
{
    /// <summary>The rules of a create without saving (the preview of the import), the duplicate check included.</summary>
    Task<List<PEMS.Application.Common.RuleError>> ValidateAsync(StrategyInputDto input);

    Task<OpResult> CreateAsync(StrategyInputDto input, StrategyActor actor);
}
