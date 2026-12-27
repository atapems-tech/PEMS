using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// The rows the database model itself ships (EF seed data: a change here is a new migration). The code lists follow the "VENDOR DOCUMENTATION MANAGEMENT
/// PROCEDURE", Appendix 1 to 3.
/// </summary>
internal static class ModelSeed
{
    private sealed record DisciplineRow(int Id, string Code, string Name, string Description, string? Aliases, string? Transmittal);
    private sealed record DocumentTypeRow(int Id, string Code, string Name, string? Aliases);
    private sealed record TypologyGroup(string Category, TypologyRow[] Rows);
    private sealed record TypologyRow(int Id, string Code, string Description);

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

    // Appendix 2: the document types a document number may name.
    private static readonly DocumentTypeRow[] DocumentTypes =
    [
        new(1, "MRQ", "Material Requisition", "MATERIAL REQUISITION"),
        new(2, "SPC", "Material / Equipment Specification", "SPECIFICATION,SPEC"),
        new(3, "POR", "Purchase Order", "PURCHASE ORDER,PO"),
        new(4, "JSS", "Job Specification for Supply", null),
        new(5, "JSD", "Job Specification for Design", null),
        new(6, "JSC", "Job / Material Specification for Construction", null),
        new(7, "MTO", "Material Take-off", "MATERIAL TAKE-OFF,MATERIAL TAKEOFF"),
        new(8, "LST", "List / Schedule", "LIST,SCHEDULE"),
        new(9, "PFD", "PFD, UFD", "UFD,PROCESS FLOW DIAGRAM"),
        new(10, "PID", "P&ID, Utility & Instrument Diagram", "P&ID,PIPING AND INSTRUMENTATION DIAGRAM"),
        new(11, "DWG", "Drawing", "DRAWING"),
        new(12, "DIA", "Diagram", "DIAGRAM"),
        new(13, "CLN", "Calculation Note", "CALCULATION NOTE,CALCULATION"),
        new(14, "STD", "Standard Drawing / Design", "STANDARD"),
        new(15, "PRC", "Procedure", "PROCEDURE"),
        new(16, "PLN", "Planning", "PLAN"),
        new(17, "CHO", "Change Order", "CHANGE ORDER"),
        new(18, "DSH", "Data Sheet", "DATASHEET,DATA SHEET"),
        new(19, "RPT", "Report", "REPORT"),
        new(20, "CNT", "Contract", "CONTRACT"),
        new(21, "ITP", "Inspection & Test Plan", "INSPECTION AND TEST PLAN,INSPECTION & TEST PLAN"),
        new(22, "IRC", "Inspection and Release Certificate", "INSPECTION RELEASE CERTIFICATE"),
        new(23, "RN", "Release Note", "RELEASE NOTE"),
        new(24, "TBA", "Technical Bid Analysis", null),
        new(25, "CBA", "Commercial Bid Analysis", null),
        new(26, "TN", "Transmittal Note", "TRANSMITTAL NOTE,TRANSMITTAL"),
        new(27, "NCR", "Non Conformance Report", "NON CONFORMANCE REPORT,NONCONFORMANCE"),
        new(28, "MNL", "Manual", "MANUAL"),
        new(29, "INX", "Index", "INDEX"),
    ];

    // Appendix 3: the typology of a vendor document (TT of 3863-XX-VD-TT-...), by category.
    private static readonly TypologyGroup[] VendorTypologies =
    [
        new("Project Management / Planning / Procurement / Quality Assurance / HSE Assurance",
        [
            new(1, "PL", "Document List; Document Issuing Plan"),
            new(2, "PP", "Manufacturing schedule; Fabrication Plan; Progress Reports"),
            new(3, "PS", "List of Subvendors/Subcontractors; List of Suborders"),
            new(4, "PQ", "Quality Assurance Documents (Quality Plan, Site Quality Plan, Organization Chart, Audit plans)"),
            new(5, "PH", "HSE Assurance Documents (HSE Plan, Site HSE Plan)"),
        ]),
        new("Quality Control / Inspection & Testing",
        [
            new(6, "QC", "Inspection & Test Plan (Quality Control Plan)"),
            new(7, "QS", "Site (Construction) Inspection & Test Plan (relevant to Site assembled/tested equipment)"),
            new(8, "QP", "Inspection and Testing procedures (functional, performance, material, NDE, pressure (hydraulic) tests)"),
            new(9, "QT", "Factory Acceptance Test Procedures, Site Acceptance Test Procedures"),
        ]),
        new("Fabrication & Welding",
        [
            new(10, "FW", "Welding Books: Welding Process Specifications (WPS), Welding Process Qualifications (PQR), Welding maps; "
                + "Welding Repair Procedures; Heat Treatment Procedures"),
            new(11, "FO", "Description of the fabrication cycle, other Manufacturing Procedures, Cladding procedure"),
            new(12, "FP", "Internal Lining, Coating and Painting Procedures"),
        ]),
        new("Basic and Process Data / Performance Design Data",
        [
            new(13, "BC",
                "Heat/Material Balance; Thermal Calculations; Utilities calculation/consumption; Effluent/Waste/Emission List; "
                    + "Functional sizing calculations; Process Calculations, Performance Curves; Reliability & Availability Analysis"),
            new(14, "BO", "Description of working: Interlock, Control strategies and Sequences narratives; Cause/effect diagrams"),
            new(15, "BD", "Process Flow Diagrams; Piping & Instrument Diagrams; Machinery Circuits diagrams (lubrication / hydraulic / pneumatic)"),
        ]),
        new("General Configuration - Equipment List/Data Sheets",
        [
            new(16, "GE", "Equipment List; Auxiliary and other Components lists"),
            new(17, "GS", "Equipment Data Sheets/Specifications"),
            new(18, "GH", "Fire Fighting Equipment Data Sheets and Drawings"),
            new(19, "GP", "Spare Parts Lists, SPIR forms, Spare Parts Drawings (precomm / comm / capital / operation spare parts)"),
            new(20, "GL", "Lubricants Lists and Quantities (Schedules), Lubricant Specifications"),
            new(21, "GT", "List of special tools (erection, testing, operation)"),
        ]),
        new("Layouts / General Arrangements / Foundation Data",
        [
            new(22, "LG", "Equipment layout, General Arrangements (with data for foundations); Plot plans, "
                + "Layouts and requirements for UG services (sewers, piping / cable routing)"),
            new(23, "LF", "Foundations (or Process concrete structures) / Supports Calculations & Design"),
        ]),
        new("HSE Design",
        [
            new(24, "HG", "Material Safety Data Sheets"),
            new(25, "HN", "Noise Source Data Sheets"),
            new(26, "HF", "Sources or Areas of Release Data Sheets, Hazardous Areas Classification Drawings"),
        ]),
        new("Mechanical Design (Static Components)",
        [
            new(27, "SC", "Mechanical Calculations (Design/Code)"),
            new(28, "SD", "Vessels / Tanks / other Pressure Equipment Drawings - Nozzle Orientation"),
            new(29, "SS", "Auxiliary Steel Structures Specifications & Drawings"),
        ]),
        new("Mechanical Design (Rotating Components)",
        [
            new(30, "RC", "Mechanical Calculations (rotating elements, vibrations, pulsation, etc)"),
            new(31, "RD", "Machinery / Rotating Equipment Drawings"),
            new(32, "RM", "Other Mechanical Equipment Drawings"),
        ]),
        new("Piping Design",
        [
            new(33, "PC", "Piping Calculations (design, stress)"),
            new(34, "PD", "Piping Arrangement/Layouts, Piping Isometrics, Tie-in drawings"),
            new(35, "PG", "Piping Components General Specifications / Classes; Supports Specifications & Drawings"),
        ]),
        new("Instrumentation / Automation & Process Control Design",
        [
            new(36, "IB", "Block Diagrams, Architectural Diagrams"),
            new(37, "IL", "Instrument list, I/O lists, Alarm and trip lists, Memory Maps for Serial Communications, Point Configuration Database"),
            new(38, "IS", "Instrument Data Sheets & Specifications"),
            new(39, "IV", "Instrumental component drawings (instrumentation, valves, etc)"),
            new(40, "IC", "Instrumental Calculations (instrument sizing, SIL, etc)"),
            new(41, "IT", "Typical installation drawings"),
            new(42, "IW", "Instrumental wiring diagrams: Interconnection diagrams, DCS/PLC interfacing diagrams"),
            new(43, "IG", "Instrument layouts, Cable run layouts"),
            new(44, "IK", "List of cables (Instrumental)"),
            new(45, "ID", "Logic Diagrams, Loop Diagrams"),
            new(46, "IP", "Instrumentation / Instrumental Panels Construction Drawings"),
            new(47, "IM", "Man Machine Interface, Graphic Pages, Synoptic and Operating Panels layouts"),
        ]),
        new("Electrical Design",
        [
            new(48, "EB", "Block Diagrams, Architectural Diagrams"),
            new(49, "EU", "List of Electric Users / Electrical Consumptions"),
            new(50, "EC", "Electrical Calculations; Electrical Curves"),
            new(51, "ED", "Electric operating diagrams, one-line and interconnection diagrams, typical wiring diagrams, electric tracing diagrams, "
                + "grounding diagrams"),
            new(52, "ES", "Motors, Switchgears, Variable Speed Drivers, Distribution Boards, other Electrical Equipment Data Sheets / Specifications"),
            new(53, "EE", "Motors, Switchgears, Variable Speed Drivers, Distribution Boards, other Electrical Equipment Drawings"),
            new(54, "EG", "Electrical cable run layouts, Electrical equipment layout"),
            new(55, "EL", "List of cables (Electrical)"),
        ]),
        new("HVAC Design",
        [
            new(56, "VH", "Heat Dissipation Calculations"),
            new(57, "VC", "HVAC Design Calculation Reports / Utility Consumption Analyses"),
            new(58, "VG", "HVAC General Drawings"),
            new(59, "VL", "HVAC System Layouts/Sections (Mechanical Part)"),
            new(60, "VE", "HVAC System Layouts/Sections (Electrical/Automatic Control Parts)"),
            new(61, "VT", "HVAC System Material Take-Offs"),
        ]),
        new("Civil Design / Steel Structures Design",
        [
            new(62, "AD", "Building / Architectural Design (specifications and drawings)"),
            new(63, "AC", "Steel Structures Calculation reports"),
            new(64, "AE", "Steel Structures Assembly Drawings"),
            new(65, "AS", "Steel Structures Shop Drawings"),
            new(66, "AJ", "Steel Structures Joint Detail Drawings"),
            new(67, "AM", "Steel Structures Mark Lists"),
            new(68, "AA", "Steel Structures Accounting"),
        ]),
        new("Transportation, Storage, Preservation & Site Installation",
        [
            new(69, "DT", "Shipping and Handling Instructions / Transportation drawings"),
            new(70, "DS", "Storage and Preservation Instructions / Drawings"),
            new(71, "DI", "Installation, Field Assembling/Fabrication, Precommissioning Instructions/Drawings/List of Materials"),
        ]),
        new("Design Final Documentation",
        [
            new(72, "DB", "Manufacturer Data Book - or any subtype of"),
            new(73, "DL", "Manufacturer Data Book Index of Contents"),
        ]),
        new("Operation and Maintenance",
        [
            new(74, "OI", "Operating Instructions (Start-up and Operation)"),
            new(75, "OP", "Maintenance Instructions / Procedures / Detailed Drawings"),
            new(76, "OM", "Installation, Operation and Maintenance Manual - or any subtype of"),
            new(77, "OL", "Installation, Operation and Maintenance Manual Index of Contents"),
        ]),
        new("Certification of Manufacturing/Erection",
        [
            new(78, "MB", "Certification Dossier"),
            new(79, "ML", "Certification Dossier Index of Contents"),
        ]),
    ];

    public static void Apply(ModelBuilder model)
    {
        model.Entity<Discipline>().HasData(Disciplines.Select(r => new Discipline
        {
            DisciplineId = r.Id, Code = r.Code, Name = r.Name, Description = r.Description, ImportAliases = r.Aliases, TransmittalCode = r.Transmittal,
                IsActive = true, CreatedDate = Created,
        }));
        model.Entity<DocumentTypeCode>().HasData(DocumentTypes.Select(r => new DocumentTypeCode
        {
            DocumentTypeCodeId = r.Id, Code = r.Code, Name = r.Name, ImportAliases = r.Aliases, IsActive = true, CreatedDate = Created,
        }));
        model.Entity<VendorDocumentTypologyCode>().HasData(VendorTypologies.SelectMany(g => g.Rows, (g, r) => new VendorDocumentTypologyCode
        {
            VendorDocumentTypologyCodeId = r.Id, Code = r.Code, Category = g.Category, Description = r.Description, IsActive = true, CreatedDate = Created,
        }));
        model.Entity<Project>().HasData(new Project
        {
            ProjectId = 1, ProjectCode = "PEMS-001", ProjectName = "Polymer Plant Development", ClientName = "Petrochemical", Location = "Assaluyeh",
                Status = "Active", IsActive = true, CreatedDate = Created,
        });
    }
}
