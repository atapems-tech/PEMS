using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>The rows the database model itself ships (EF seed data: a change here is a new migration). The codes of the disciplines follow the "VENDOR
/// DOCUMENTATION MANAGEMENT PROCEDURE", Appendix 1; the document types and the vendor typologies of it came with the first migrations.</summary>
internal static class ModelSeed
{
    private sealed record DisciplineRow(int Id, string Code, string Name, string Description, string? Aliases, string? Transmittal);

    private static readonly DateTime Created = new(2026, 1, 1);

    // Appendix 1: ids stay as they were (foreign keys point at them); the old internal code of a discipline is among its import aliases. The transmittal
    // letter (X of TV-X-UU-AAAA-NNNN) follows the mapping the user approved; null: the procedure gives the discipline none.
    private static readonly DisciplineRow[] Disciplines =
    [
        new(1, "PR", "Process", "Process Engineering", "PROC,PRO,PROCESS,PROCS", "J"),
        new(2, "ME", "Mechanical (Static)", "Mechanical Engineering - Static Equipment", "MECH,MEC,MECHANICAL,STATIC", "C"),
        new(3, "EL", "Electrical", "Electrical Engineering", "ELEC,ELE,ELECTRICAL,PWR,POWER", "N"),
        new(4, "IN", "Instrumentation & Control", "Instrumentation and Control Engineering", "INST,INS,IC,I&C,INSTRUMENT,CONTROL,INSTRUMENTATION", "K"),
        new(5, "PI", "Piping", "Piping Engineering", "PIPE,PIP,PIPING,PIPELINE", "X"),
        new(6, "CV", "Civil", "Civil Engineering", "CIVL,CI,CIV,CIVIL,CS", "A"),
        new(7, "PM", "Mechanical (Rotary)", "Mechanical Engineering - Rotary/Process Machinery & Packages", "ROTATING,ROTARY,MACHINERY,PACKAGE", "G"),
        new(8, "TC", "Telecommunication", "Telecommunication Engineering", "TELECOM,TELECOMMUNICATION", null),
        new(9, "CP", "Cathodic Protection", "Cathodic Protection Engineering", "CATHODIC", null),
        new(10, "AR", "Architectural", "Architectural Engineering", "ARCH,ARCHITECTURE", "A"),
        new(11, "ST", "Structural", "Structural Engineering", "STR,STRUCTURAL", "A"),
        new(12, "HS", "HSE", "Health, Safety & Environment", "HSE,SAFETY,HEALTH", "H"),
        new(13, "HV", "HVAC", "Heating, Ventilation & Air Conditioning", "HVAC", null),
        new(14, "CN", "Construction", "Construction Management", "CONSTRUCTION", null),
        new(15, "PQ", "Procurement", "Procurement", "PROCUREMENT,PURCHASING", null),
        new(16, "CC", "Cost Control", "Cost Control", "COST", "M"),
        new(17, "PL", "Project Planning & Control", "Project Planning and Control", "PLANNING", "M"),
        new(18, "PP", "Project Management", "Project Management", "PROJECTMGMT,PROJMGMT", "M"),
        new(19, "IT", "Information Technology", "Information Technology", "INFOTECH", null),
        new(20, "LB", "Laboratory", "Laboratory", "LAB,LABORATORY", "W"),
        new(21, "FN", "Financing", "Financing", "FINANCE,FINANCING", null),
        new(22, "QA", "Quality Assurance", "Quality Assurance", "QUALITY", null),
        new(23, "IP", "Insulation/Painting", "Insulation and Painting", "INSULATION,PAINTING", "X"),
    ];

    public static void Apply(ModelBuilder model)
    {
        model.Entity<Discipline>().HasData(Disciplines.Select(r => new Discipline
        {
            DisciplineId = r.Id, Code = r.Code, Name = r.Name, Description = r.Description, ImportAliases = r.Aliases, TransmittalCode = r.Transmittal,
                IsActive = true, CreatedDate = Created,
        }));
        model.Entity<Project>().HasData(new Project
        {
            ProjectId = 1, ProjectCode = "PEMS-001", ProjectName = "Polymer Plant Development", ClientName = "Petrochemical", Location = "Assaluyeh",
                Status = "Active", IsActive = true, CreatedDate = Created,
        });
    }
}
