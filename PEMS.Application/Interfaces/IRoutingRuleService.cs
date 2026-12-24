using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>What the intake of a file asks the models ai.routing-rule and ai.confidence-setting.</summary>
public interface IRoutingRuleService
{
    Task<string?> GetTargetModuleAsync(string category);

    Task<bool> AllowsAutoRoutingAsync(string category);

    Task<AIConfidenceSettingsDto> GetConfidenceSettingsAsync();
}
