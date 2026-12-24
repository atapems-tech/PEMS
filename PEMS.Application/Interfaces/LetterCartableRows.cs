using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public sealed record CartableLookup(int Id, string Name);
public sealed record CartableRulesAnswer(List<LetterRoutingRuleDto> Rules, CartableRuleLookups Lookups);
public sealed record CartableRuleLookups(List<CartableLookup> Projects, List<CartableLookup> Disciplines);
