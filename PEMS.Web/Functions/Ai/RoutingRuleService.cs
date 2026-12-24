using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Ai;

public sealed class RoutingRuleService(PEMSDbContext context) : IRoutingRuleService
{
    private Task<RoutingRule?> RuleAsync(string category) => context.RoutingRules.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentCategory == category && x.IsActive);

    public async Task<string?> GetTargetModuleAsync(string category) => (await RuleAsync(category))?.TargetModule ?? "Unrouted";

    public async Task<bool> AllowsAutoRoutingAsync(string category) => (await RuleAsync(category))?.AllowAutoRouting ?? false;

    public async Task<AIConfidenceSettingsDto> GetConfidenceSettingsAsync()
    {
        var settings = await context.AIConfidenceSettings.AsNoTracking().FirstOrDefaultAsync() ?? new AIConfidenceSettings();
        return new AIConfidenceSettingsDto { HighThreshold = settings.HighThreshold, MediumThreshold = settings.MediumThreshold };
    }
}
