using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-714: the writes of the personal correspondence cartable (display settings, tags, delegations, routing rules, contact groups, reminders) as operations, with the rules and the texts of
/// LetterCartableController: every record is the personal data of the signed-in user, the organizational ones need the Correspondence Approve permission (or a system administrator). A refused
/// command answers its text in the language of the page. The reads (settings, tag tree, delegations, rules, contacts, groups, reminders; SCRUM-8c) are operations too and are served as JSON at /x/cartable-*.
/// </summary>
public sealed record CartableDelegationsAnswer(List<LetterDelegationDto> Given, List<LetterDelegationDto> Received, List<DelegateCandidateDto> Candidates);
public sealed record CartableLookup(int Id, string Name);
public sealed record CartableTagRow(int Id, int TagId, string Name, string Color, int? ParentTagId, bool Personal, int SortOrder);
public sealed record CartableGroupRow(int Id, int GroupId, string Name, bool Personal, string EmployeeIds, string PartyIds);
public sealed record CartableRulesAnswer(List<LetterRoutingRuleDto> Rules, CartableRuleLookups Lookups);
public sealed record CartableRuleLookups(List<CartableLookup> Projects, List<CartableLookup> Disciplines);
