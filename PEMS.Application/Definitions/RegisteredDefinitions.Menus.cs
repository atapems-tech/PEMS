// <generated-once> SCRUM-1246: moved from PEMS.Persistence/Definitions/System/menu/core/sidebar-menu.json; edit here from now on.
namespace PEMS.Application.Definitions;

public static partial class RegisteredDefinitions
{
    /// <summary>The product sidebar outside the modules (home, my work, the licence-module sections, the links to the controller screens) and the visibility catalogue an administrator overrides per role. The module sections are generated (ModuleMenus).</summary>
    private static readonly Entry[] Menus =
    [
        new("menu", "sidebar-menu", """{"fa":"منوی کناری","en":"Sidebar menu"}""", """{"fa":"بخش‌ها، زیرتیترها و پیوندهای منوی کناری محصول، و فهرست کلیدهای نمایش که مدیر برای هر نقش بازنویسی می‌کند.","en":"The sections, subheadings and links of the product sidebar, and the visibility keys an administrator overrides per role."}""",
            """
            {
              "items": [
                {
                  "key": "home",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Dashboard",
                  "icon": "bi-speedometer2",
                  "rule": "Always",
                  "page": "home"
                },
                {
                  "key": "exec.dashboard",
                  "kind": "link",
                  "order": 15,
                  "titleKey": "Exec_NavTitle",
                  "icon": "bi-graph-up-arrow",
                  "rule": "Perm:EngineeringDocuments.View",
                  "page": "executive-dashboard"
                },
                {
                  "key": "mywork",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "My Work",
                  "icon": "bi-list-check",
                  "rule": "Always",
                  "page": "my-work",
                  "badge": "mywork.pending"
                },
                {
                  "key": "quicksetup",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Quick Setup",
                  "icon": "bi-rocket-takeoff",
                  "rule": "Module:QuickSetup",
                  "page": "quick-setup"
                },
                {
                  "key": "importcenter",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "IC_Title",
                  "icon": "bi-cloud-arrow-up",
                  "rule": "Module:ImportCenter",
                  "page": "import-center"
                },
                {
                  "key": "sec.eng",
                  "kind": "section",
                  "order": 100,
                  "titleKey": "EngineeringManagement",
                  "icon": "bi-building",
                  "rule": "Module:EngineeringManagement",
                  "activeControllers": "EngineeringDashboard,Projects,EngineeringDocuments,DocumentRegister,DocumentRevisions,DocumentWorkflow,VDR,Transmittal,MDB"
                },
                {
                  "key": "eng.dashboard",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "EngineeringDashboard",
                  "icon": "bi-speedometer2",
                  "rule": "Always",
                  "page": "engineering-dashboard"
                },
                {
                  "key": "eng.projects",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Projects",
                  "icon": "bi-kanban",
                  "rule": "Always",
                  "page": "projects"
                },
                {
                  "key": "eng.documents",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "EngineeringDocuments",
                  "icon": "bi-file-earmark-text",
                  "rule": "Always",
                  "page": "eng-docs"
                },
                {
                  "key": "eng.register",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "DocumentRegister",
                  "icon": "bi-journal-bookmark",
                  "rule": "Always",
                  "page": "document-register"
                },
                {
                  "key": "eng.revisions",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 50,
                  "titleKey": "Document Revision",
                  "icon": "bi-clock-history",
                  "rule": "Always",
                  "page": "document-revisions"
                },
                {
                  "key": "eng.docworkflow",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 60,
                  "titleKey": "Document Workflow",
                  "icon": "bi-diagram-2",
                  "rule": "Always",
                  "page": "document-workflow"
                },
                {
                  "key": "eng.vdr",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 70,
                  "titleKey": "VDR",
                  "icon": "bi-journal-check",
                  "rule": "Always",
                  "page": "vdr"
                },
                {
                  "key": "eng.transmittal",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 80,
                  "titleKey": "Transmittal",
                  "icon": "bi-send",
                  "rule": "Always",
                  "page": "transmittals"
                },
                {
                  "key": "eng.mdb",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 90,
                  "titleKey": "MDB",
                  "icon": "bi-collection",
                  "rule": "Always",
                  "page": "mdb"
                },
                {
                  "key": "eng.disciplines",
                  "parent": "sec.eng",
                  "kind": "link",
                  "order": 130,
                  "titleKey": "Disciplines",
                  "icon": "bi-diagram-3",
                  "rule": "Perm:DisciplineWorkspace.View",
                  "page": "discipline-workspaces"
                },
                {
                  "key": "sec.ai",
                  "kind": "section",
                  "order": 200,
                  "titleKey": "AI & Knowledge",
                  "icon": "bi-robot",
                  "rule": "Module:AIIntelligence",
                  "activeControllers": "EngineeringDocumentIntelligence,KnowledgeBase,AISearch,ChatAssistant,AIInsights"
                },
                {
                  "key": "ai.docintel",
                  "parent": "sec.ai",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "DocumentIntelligence",
                  "icon": "bi-diagram-3-fill",
                  "rule": "Perm:EngineeringDocuments.View",
                  "page": "eng-intel"
                },
                {
                  "key": "ai.kb",
                  "parent": "sec.ai",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "KnowledgeBaseSearch",
                  "icon": "bi-stars",
                  "rule": "Always",
                  "page": "knowledge-base"
                },
                {
                  "key": "ai.search",
                  "parent": "sec.ai",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "AI Search",
                  "icon": "bi-search-heart",
                  "rule": "Always",
                  "page": "ai-search"
                },
                {
                  "key": "ai.chat",
                  "parent": "sec.ai",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Engineering Chat Assistant",
                  "icon": "bi-chat-dots",
                  "rule": "Always",
                  "page": "chat-assistant"
                },
                {
                  "key": "ai.copilot",
                  "parent": "sec.ai",
                  "kind": "link",
                  "order": 50,
                  "titleKey": "Engineering Copilot",
                  "icon": "bi-stars",
                  "rule": "Always",
                  "page": "ai-insights"
                },
                {
                  "key": "sec.correspondence",
                  "kind": "section",
                  "order": 300,
                  "titleKey": "CorrespondenceDocControl",
                  "icon": "bi-envelope-paper",
                  "rule": "Module:CorrespondenceDocControl",
                  "activeControllers": "Letter,DCC,TechnicalQuery"
                },
                {
                  "key": "corr.letters",
                  "parent": "sec.correspondence",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Correspondence",
                  "icon": "bi-envelope-paper",
                  "rule": "Always",
                  "page": "letters"
                },
                {
                  "key": "corr.referrals",
                  "parent": "sec.correspondence",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "MyReferrals",
                  "icon": "bi-person-check",
                  "rule": "Always",
                  "page": "letter-my-referrals"
                },
                {
                  "key": "corr.dcc",
                  "parent": "sec.correspondence",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "DCC",
                  "icon": "bi-building-gear",
                  "rule": "Always",
                  "page": "dcc"
                },
                {
                  "key": "corr.tq",
                  "parent": "sec.correspondence",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "TQ / TSR / RFI",
                  "icon": "bi-question-circle",
                  "rule": "Always",
                  "page": "technical-queries"
                },
                {
                  "key": "sec.quality",
                  "kind": "section",
                  "order": 400,
                  "titleKey": "QualityControl",
                  "icon": "bi-patch-check",
                  "rule": "Module:QualityControl",
                  "activeControllers": "QC,MOC"
                },
                {
                  "key": "quality.qc",
                  "parent": "sec.quality",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "QC / QA",
                  "icon": "bi-patch-check",
                  "rule": "Always",
                  "page": "qc",
                  "activeControllers": "QC"
                },
                {
                  "key": "quality.moc",
                  "parent": "sec.quality",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "MOC",
                  "icon": "bi-arrow-repeat",
                  "rule": "Always",
                  "url": "/moc/change"
                },
                {
                  "key": "sec.procurement",
                  "kind": "section",
                  "order": 500,
                  "titleKey": "Nav_ProcurementSupplyChain",
                  "icon": "bi-cart3",
                  "rule": "Module:EngineeringManagement|Module:ContractManagement|Module:Inventory|Flag:PartCatalogue|Flag:PartCatalogueReports",
                  "activeControllers": "ProcurementPackage,Tender,MaterialRequisition,Contract,Vendor,PurchaseOrder,Inventory,MaterialItem,IrnReceipt,InventoryMasterData,InventoryTransaction,StoreRequisition,Replenishment,PartCatalogueRequest,PartCatalogueReport,PartCatalogueAdmin"
                },
                {
                  "key": "proc.vendors",
                  "parent": "sec.procurement",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Vendors",
                  "icon": "bi-building",
                  "rule": "Module:ContractManagement&Perm:Vendors.View",
                  "page": "vendors"
                },
                {
                  "key": "proc.sub.avl",
                  "parent": "sec.procurement",
                  "kind": "subheading",
                  "order": 15,
                  "titleKey": "Nav_Proc_Avl",
                  "rule": "Perm:Avl.View"
                },
                {
                  "key": "proc.avl.entries",
                  "parent": "proc.sub.avl",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Nav_Proc_AvlEntries",
                  "icon": "bi-patch-check",
                  "rule": "Perm:Avl.View",
                  "page": "avl"
                },
                {
                  "key": "proc.avl.versions",
                  "parent": "proc.sub.avl",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Nav_Proc_AvlVersions",
                  "icon": "bi-file-earmark-pdf",
                  "rule": "Perm:Avl.View",
                  "page": "avl-versions"
                },
                {
                  "key": "proc.avl.imports",
                  "parent": "proc.sub.avl",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Nav_Proc_AvlImports",
                  "icon": "bi-cloud-upload",
                  "rule": "Perm:Avl.View",
                  "page": "avl-imports"
                },
                {
                  "key": "proc.sub.purchasing",
                  "parent": "sec.procurement",
                  "kind": "subheading",
                  "order": 20,
                  "titleKey": "Nav_Proc_Purchasing",
                  "rule": "Always"
                },
                {
                  "key": "proc.preprocurement",
                  "parent": "proc.sub.purchasing",
                  "kind": "link",
                  "order": 5,
                  "titleKey": "Ppr_Title",
                  "icon": "bi-inbox",
                  "rule": "Perm:PreProcurement.View",
                  "page": "pre-procurement"
                },
                {
                  "key": "proc.mr",
                  "parent": "proc.sub.purchasing",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Material Requisition",
                  "icon": "bi-cart-check",
                  "rule": "Module:EngineeringManagement&Perm:MaterialRequisition.View",
                  "page": "material-requisitions"
                },
                {
                  "key": "proc.package",
                  "parent": "proc.sub.purchasing",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "ProcurementPackage",
                  "icon": "bi-folder2-open",
                  "rule": "Module:EngineeringManagement&Perm:ProcurementPackage.View",
                  "page": "procurement-packages"
                },
                {
                  "key": "proc.tender",
                  "parent": "proc.sub.purchasing",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Tender",
                  "icon": "bi-clipboard-check",
                  "rule": "Module:EngineeringManagement&Perm:Tender.View",
                  "page": "tenders",
                  "activeControllers": "Tender"
                },
                {
                  "key": "proc.po",
                  "parent": "proc.sub.purchasing",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Purchase Orders",
                  "icon": "bi-receipt",
                  "rule": "Module:ContractManagement&Perm:PurchaseOrder.View",
                  "page": "purchase-orders"
                },
                {
                  "key": "proc.sub.contracts",
                  "parent": "sec.procurement",
                  "kind": "subheading",
                  "order": 30,
                  "titleKey": "Contracts",
                  "rule": "Always"
                },
                {
                  "key": "proc.contracts",
                  "parent": "proc.sub.contracts",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Contracts",
                  "icon": "bi-file-earmark-ruled",
                  "rule": "Module:ContractManagement&Perm:Contracts.View",
                  "page": "contracts",
                  "activeControllers": "Contract"
                },
                {
                  "key": "proc.milestones",
                  "parent": "proc.sub.contracts",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Contract Milestones",
                  "icon": "bi-flag",
                  "rule": "Module:ContractManagement",
                  "url": "/ComingSoon?title=Contract%20Milestones&section=Contract%20Management"
                },
                {
                  "key": "proc.claims",
                  "parent": "proc.sub.contracts",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Claims",
                  "icon": "bi-exclamation-diamond",
                  "rule": "Module:ContractManagement",
                  "url": "/ComingSoon?title=Claims&section=Contract%20Management"
                },
                {
                  "key": "proc.sub.warehouse",
                  "parent": "sec.procurement",
                  "kind": "subheading",
                  "order": 40,
                  "titleKey": "Warehouse",
                  "rule": "Always"
                },
                {
                  "key": "proc.wh.dashboard",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Dashboard",
                  "icon": "bi-speedometer2",
                  "rule": "Module:Inventory&Perm:MaterialItem.View",
                  "page": "inventory"
                },
                {
                  "key": "proc.wh.material",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Material Master",
                  "icon": "bi-box-seam",
                  "rule": "Module:Inventory&Perm:MaterialItem.View",
                  "page": "material-items"
                },
                {
                  "key": "proc.wh.irn",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Incoming Receipts (IRN)",
                  "icon": "bi-truck",
                  "rule": "Module:Inventory&Perm:IRN.View",
                  "page": "irn-receipts"
                },
                {
                  "key": "proc.wh.ledger",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Transaction Ledger",
                  "icon": "bi-list-ul",
                  "rule": "Module:Inventory&Perm:MaterialItem.View",
                  "page": "inventory-ledger"
                },
                {
                  "key": "proc.wh.sr",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 50,
                  "titleKey": "Store Requisitions",
                  "icon": "bi-clipboard-check",
                  "rule": "Module:Inventory&Perm:StoreRequisition.View",
                  "page": "store-requisitions",
                  "badge": "storerequisitions.awaitingapproval"
                },
                {
                  "key": "proc.wh.replenishment",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 60,
                  "titleKey": "Repl_Menu",
                  "icon": "bi-cart-plus",
                  "rule": "Module:Inventory&Flag:Replenishment",
                  "page": "replenishment"
                },
                {
                  "key": "proc.wh.masterdata",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 70,
                  "titleKey": "Master Data",
                  "icon": "bi-collection",
                  "rule": "Module:Inventory&Perm:InventoryMasterData.View",
                  "page": "inventory-master-data"
                },
                {
                  "key": "proc.wh.partcatalogue",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 80,
                  "titleKey": "Pc_Menu",
                  "icon": "bi-journal-plus",
                  "rule": "Flag:PartCatalogue",
                  "page": "pc-requests",
                  "badge": "mywork.module.PartCatalogue",
                  "activeControllers": "PartCatalogueRequest"
                },
                {
                  "key": "proc.wh.partcatalogue.reports",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 85,
                  "titleKey": "PcRpt_Menu",
                  "icon": "bi-bar-chart-line",
                  "rule": "Flag:PartCatalogueReports",
                  "page": "pc-report"
                },
                {
                  "key": "proc.wh.partcatalogue.admin",
                  "parent": "proc.sub.warehouse",
                  "kind": "link",
                  "order": 90,
                  "titleKey": "Pc_Title_Admin",
                  "icon": "bi-sliders",
                  "rule": "Flag:PartCatalogueAdmin",
                  "page": "pc-admin"
                },
                {
                  "key": "sec.projctrl",
                  "kind": "section",
                  "order": 600,
                  "titleKey": "ProjectControls",
                  "icon": "bi-sliders",
                  "rule": "Module:ProjectControls",
                  "activeControllers": "Task,TaskManager,Tag,Report,Meeting"
                },
                {
                  "key": "proj.tasks",
                  "parent": "sec.projctrl",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Tasks",
                  "icon": "bi-check2-square",
                  "rule": "Perm:Task.View",
                  "page": "task-actions",
                  "badge": "tasks.open",
                  "activeControllers": "Task"
                },
                {
                  "key": "proj.taskmanager",
                  "parent": "sec.projctrl",
                  "kind": "link",
                  "order": 15,
                  "titleKey": "Nav_TaskManager",
                  "icon": "bi-kanban",
                  "rule": "Perm:Task.View",
                  "page": "task-manager"
                },
                {
                  "key": "proj.meetings",
                  "parent": "sec.projctrl",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Meetings",
                  "icon": "bi-people",
                  "rule": "Always",
                  "page": "meetings"
                },
                {
                  "key": "proj.reports",
                  "parent": "sec.projctrl",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Reports",
                  "icon": "bi-graph-up",
                  "rule": "Always",
                  "page": "report-correspondence"
                },
                {
                  "key": "sec.cmms",
                  "kind": "section",
                  "order": 700,
                  "titleKey": "CmmsIntegration",
                  "icon": "bi-tools",
                  "rule": "Module:CmmsIntegration",
                  "activeControllers": "Equipment,Instrument,Asset,MaintenanceStrategy,FailureModeCatalog,StrategyImport,MaintenancePlan,MaintenanceCalendar,JobPlan,WorkRequest,WorkOrder,SparePart,Team,Crew,ShiftHandover,MaintenanceMasterData,EquipmentClassification,RcmFmea,EquipmentCriticality,CriticalityAssessment,FunctionalLocation,Barcode,Reliability,Inspection,Kpi,Permit,CmmsReadiness,CmmsOperations"
                },
                {
                  "key": "cmms.equipment",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Equipment",
                  "icon": "bi-gear",
                  "rule": "CmmsItem:Equipment",
                  "page": "equipments",
                  "activeControllers": "Equipment"
                },
                {
                  "key": "cmms.instrument",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Instrument Passport",
                  "icon": "bi-cpu",
                  "rule": "CmmsItem:Instrument",
                  "page": "instruments",
                  "activeControllers": "Instrument"
                },
                {
                  "key": "cmms.asset",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Assets",
                  "icon": "bi-diagram-2",
                  "rule": "CmmsItem:Asset",
                  "page": "assets",
                  "activeControllers": "Asset"
                },
                {
                  "key": "cmms.sub.planning",
                  "parent": "sec.cmms",
                  "kind": "subheading",
                  "order": 40,
                  "titleKey": "Maintenance Planning",
                  "rule": "Always"
                },
                {
                  "key": "cmms.strategy",
                  "parent": "cmms.sub.planning",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Maintenance Strategy",
                  "icon": "bi-diagram-2",
                  "rule": "CmmsItem:MaintenanceStrategy",
                  "page": "strategy-list",
                  "activeControllers": "MaintenanceStrategy"
                },
                {
                  "key": "cmms.plan",
                  "parent": "cmms.sub.planning",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Maintenance Plan",
                  "icon": "bi-calendar-check",
                  "rule": "CmmsItem:MaintenancePlan",
                  "page": "maintenance-plans",
                  "activeControllers": "MaintenancePlan"
                },
                {
                  "key": "cmms.backlog",
                  "parent": "cmms.sub.planning",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Maintenance Backlog",
                  "icon": "bi-hourglass-split",
                  "rule": "CmmsItem:CmmsOperations",
                  "page": "maintenance-backlog"
                },
                {
                  "key": "cmms.calendar",
                  "parent": "cmms.sub.planning",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Maintenance Calendar",
                  "icon": "bi-calendar3-week",
                  "rule": "CmmsItem:MaintenanceCalendar",
                  "page": "maintenance-calendar",
                  "activeControllers": "MaintenanceCalendar"
                },
                {
                  "key": "cmms.jobplan",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 50,
                  "titleKey": "Job Plans",
                  "icon": "bi-list-check",
                  "rule": "CmmsItem:JobPlan",
                  "page": "job-plans"
                },
                {
                  "key": "cmms.workrequest",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 60,
                  "titleKey": "Work Requests",
                  "icon": "bi-clipboard-plus",
                  "rule": "CmmsItem:WorkRequest",
                  "page": "work-requests",
                  "activeControllers": "WorkRequest"
                },
                {
                  "key": "cmms.workorder",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 70,
                  "titleKey": "Work Order",
                  "icon": "bi-clipboard-check",
                  "rule": "CmmsItem:WorkOrder",
                  "page": "work-orders",
                  "badge": "workorders.open",
                  "activeControllers": "WorkOrder"
                },
                {
                  "key": "cmms.sparepart",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 80,
                  "titleKey": "Spare Parts",
                  "icon": "bi-tools",
                  "rule": "CmmsItem:SparePart",
                  "page": "spare-parts"
                },
                {
                  "key": "cmms.team",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 90,
                  "titleKey": "Teams",
                  "icon": "bi-people",
                  "rule": "CmmsItem:Team",
                  "page": "teams"
                },
                {
                  "key": "cmms.crew",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 100,
                  "titleKey": "Crews",
                  "icon": "bi-people-fill",
                  "rule": "CmmsItem:Crew",
                  "page": "crews"
                },
                {
                  "key": "cmms.shifthandover",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 110,
                  "titleKey": "Shift Handovers",
                  "icon": "bi-arrow-left-right",
                  "rule": "CmmsItem:ShiftHandover",
                  "page": "shift-handovers"
                },
                {
                  "key": "cmms.masterdata",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 120,
                  "titleKey": "Maintenance Master Data",
                  "icon": "bi-collection",
                  "rule": "CmmsItem:MaintenanceMasterData",
                  "page": "maintenance-master-data"
                },
                {
                  "key": "cmms.classification",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 130,
                  "titleKey": "Equipment Classification",
                  "icon": "bi-diagram-3-fill",
                  "rule": "CmmsItem:EquipmentClassification",
                  "page": "classification-dashboard",
                  "activeControllers": "EquipmentClassification"
                },
                {
                  "key": "cmms.readiness",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 140,
                  "titleKey": "CMMS Readiness",
                  "icon": "bi-clipboard-check",
                  "rule": "CmmsItem:CmmsReadiness",
                  "page": "cmms-readiness"
                },
                {
                  "key": "cmms.operations",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 150,
                  "titleKey": "CMMS Operations",
                  "icon": "bi-speedometer2",
                  "rule": "CmmsItem:CmmsOperations",
                  "page": "cmms-operations"
                },
                {
                  "key": "cmms.rcm",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 160,
                  "titleKey": "RCM / FMEA",
                  "icon": "bi-clipboard2-pulse",
                  "rule": "CmmsItem:RcmFmea",
                  "page": "rcm-fmea",
                  "activeControllers": "RcmFmea"
                },
                {
                  "key": "cmms.criticality",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 170,
                  "titleKey": "Criticality Analysis",
                  "icon": "bi-shield-exclamation",
                  "rule": "CmmsItem:EquipmentCriticality",
                  "page": "equipment-criticalities",
                  "activeControllers": "EquipmentCriticality"
                },
                {
                  "key": "cmms.assessment",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 180,
                  "titleKey": "Criticality Assessment",
                  "icon": "bi-clipboard2-check",
                  "rule": "CmmsItem:CriticalityAssessment",
                  "page": "criticality-assessment-dashboard",
                  "activeControllers": "CriticalityAssessment"
                },
                {
                  "key": "cmms.reliability",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 190,
                  "titleKey": "Reliability",
                  "icon": "bi-graph-up-arrow",
                  "rule": "CmmsItem:Reliability",
                  "page": "reliability-dashboard",
                  "activeControllers": "Reliability"
                },
                {
                  "key": "cmms.inspection",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 200,
                  "titleKey": "Inspections",
                  "icon": "bi-clipboard-pulse",
                  "rule": "CmmsItem:Inspection",
                  "page": "inspections"
                },
                {
                  "key": "cmms.kpi",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 210,
                  "titleKey": "KPI Dashboard",
                  "icon": "bi-speedometer2",
                  "rule": "CmmsItem:Kpi",
                  "page": "kpi"
                },
                {
                  "key": "cmms.permit",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 220,
                  "titleKey": "Permits",
                  "icon": "bi-shield-check",
                  "rule": "CmmsItem:Permit",
                  "page": "permits",
                  "activeControllers": "Permit"
                },
                {
                  "key": "cmms.fl",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 230,
                  "titleKey": "Functional Locations",
                  "icon": "bi-diagram-3",
                  "rule": "CmmsItem:FunctionalLocation",
                  "page": "functional-locations",
                  "activeControllers": "FunctionalLocation"
                },
                {
                  "key": "cmms.barcode",
                  "parent": "sec.cmms",
                  "kind": "link",
                  "order": 240,
                  "titleKey": "Barcode",
                  "icon": "bi-upc-scan",
                  "rule": "CmmsItem:Barcode",
                  "page": "barcodes"
                },
                {
                  "key": "sec.operations",
                  "kind": "section",
                  "order": 800,
                  "titleKey": "Operations & Production",
                  "icon": "bi-diagram-3-fill",
                  "rule": "Module:Operations",
                  "activeControllers": "Production,ProductionOrder,ProductionRun"
                },
                {
                  "key": "ops.dashboard",
                  "parent": "sec.operations",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Dashboard",
                  "icon": "bi-speedometer2",
                  "rule": "Perm:Production.View",
                  "page": "production-dashboard"
                },
                {
                  "key": "ops.orders",
                  "parent": "sec.operations",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Production Orders",
                  "icon": "bi-clipboard-data",
                  "rule": "Perm:Production.View",
                  "page": "production-orders"
                },
                {
                  "key": "sec.admin",
                  "kind": "section",
                  "order": 1000,
                  "titleKey": "Administration",
                  "icon": "bi-gear",
                  "rule": "Module:Administration|Flag:DisciplineMaster",
                  "activeControllers": "Settings,Users,Department,Employee,OrganizationImport,Intake,OCRProcessing,AIExtraction,TableExtraction,Relationship",
                  "activeArea": "Admin"
                },
                {
                  "key": "admin.settings",
                  "parent": "sec.admin",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Settings",
                  "icon": "bi-gear",
                  "rule": "Module:Administration",
                  "page": "settings"
                },
                {
                  "key": "admin.numbering",
                  "parent": "sec.admin",
                  "kind": "link",
                  "order": 15,
                  "titleKey": "Num_Title",
                  "icon": "bi-123",
                  "rule": "Module:Administration&Role:SystemAdmin",
                  "page": "numbering"
                },
                {
                  "key": "admin.sub.access",
                  "parent": "sec.admin",
                  "kind": "subheading",
                  "order": 20,
                  "titleKey": "User & Access",
                  "rule": "Always"
                },
                {
                  "key": "admin.users",
                  "parent": "admin.sub.access",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Users",
                  "icon": "bi-people",
                  "rule": "Module:Administration",
                  "page": "users"
                },
                {
                  "key": "admin.roles",
                  "parent": "admin.sub.access",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Roles",
                  "icon": "bi-shield-check",
                  "rule": "Module:Administration",
                  "page": "roles"
                },
                {
                  "key": "admin.workflow",
                  "parent": "admin.sub.access",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Workflow Management",
                  "icon": "bi-diagram-3",
                  "rule": "Module:Administration",
                  "page": "workflow-management"
                },
                {
                  "key": "admin.navmenu",
                  "parent": "admin.sub.access",
                  "kind": "link",
                  "order": 35,
                  "titleKey": "Nav_Admin_Title",
                  "icon": "bi-menu-button-wide",
                  "rule": "Module:Administration&Role:SystemAdmin",
                  "page": "navigation-menu"
                },
                {
                  "key": "admin.help",
                  "parent": "admin.sub.access",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Help Administration",
                  "icon": "bi-life-preserver",
                  "rule": "Module:Administration",
                  "page": "help-admin"
                },
                {
                  "key": "admin.sub.org",
                  "parent": "sec.admin",
                  "kind": "subheading",
                  "order": 30,
                  "titleKey": "Organization",
                  "rule": "Always"
                },
                {
                  "key": "admin.departments",
                  "parent": "admin.sub.org",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "Departments",
                  "icon": "bi-building",
                  "rule": "Module:Administration",
                  "page": "departments"
                },
                {
                  "key": "admin.employees",
                  "parent": "admin.sub.org",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Employees",
                  "icon": "bi-people",
                  "rule": "Module:Administration",
                  "page": "employees"
                },
                {
                  "key": "admin.disciplines",
                  "parent": "admin.sub.org",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Disc_Master_Nav",
                  "icon": "bi-sliders",
                  "rule": "Module:Administration|Flag:DisciplineMaster",
                  "page": "disciplines"
                },
                {
                  "key": "admin.positions",
                  "parent": "admin.sub.org",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Org_Positions_Nav",
                  "icon": "bi-person-badge",
                  "rule": "Module:Administration",
                  "page": "organization-positions"
                },
                {
                  "key": "admin.org",
                  "parent": "admin.sub.org",
                  "kind": "link",
                  "order": 50,
                  "titleKey": "Org_Title",
                  "icon": "bi-diagram-3",
                  "rule": "Module:Administration",
                  "page": "organization-chart"
                },
                {
                  "key": "admin.sub.ai",
                  "parent": "sec.admin",
                  "kind": "subheading",
                  "order": 40,
                  "titleKey": "AI Administration",
                  "rule": "Always"
                },
                {
                  "key": "admin.intake",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "AIIntakeQueue",
                  "icon": "bi-inboxes",
                  "rule": "Module:Administration",
                  "page": "intake"
                },
                {
                  "key": "admin.ocr",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "OCR Processing",
                  "icon": "bi-badge-ad",
                  "rule": "Module:Administration&Perm:OCRProcessing.View",
                  "page": "ocr-processing"
                },
                {
                  "key": "admin.aiextraction",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "AI Extraction",
                  "icon": "bi-cpu",
                  "rule": "Module:Administration&Perm:AIExtraction.View",
                  "page": "ai-extraction"
                },
                {
                  "key": "admin.tables",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Table Extraction",
                  "icon": "bi-table",
                  "rule": "Module:Administration&Perm:TableExtraction.View",
                  "page": "table-extraction"
                },
                {
                  "key": "admin.relationship",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 50,
                  "titleKey": "RelationshipExplorer",
                  "icon": "bi-diagram-3",
                  "rule": "Module:Administration&Perm:Relationship.View",
                  "page": "relationship-explorer",
                  "activeControllers": "Relationship"
                },
                {
                  "key": "admin.routing",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 60,
                  "titleKey": "AI Routing Rules",
                  "icon": "bi-signpost-split",
                  "rule": "Module:Administration",
                  "page": "routing-rules"
                },
                {
                  "key": "admin.routingconfidence",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 61,
                  "titleKey": "Confidence Gates",
                  "icon": "bi-speedometer2",
                  "rule": "Module:Administration",
                  "page": "routing-confidence"
                },
                {
                  "key": "admin.contractauthority",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 70,
                  "titleKey": "Contract Approval Authority",
                  "icon": "bi-shield-check",
                  "rule": "Module:Administration",
                  "page": "contract-approval-authority"
                },
                {
                  "key": "admin.poauthority",
                  "parent": "admin.sub.ai",
                  "kind": "link",
                  "order": 75,
                  "titleKey": "Po_AuthorityTitle",
                  "icon": "bi-receipt-cutoff",
                  "rule": "Module:Administration",
                  "page": "po-authority"
                },
                {
                  "key": "admin.sub.monitoring",
                  "parent": "sec.admin",
                  "kind": "subheading",
                  "order": 50,
                  "titleKey": "System Monitoring",
                  "rule": "Always"
                },
                {
                  "key": "admin.auditlog",
                  "parent": "admin.sub.monitoring",
                  "kind": "link",
                  "order": 10,
                  "titleKey": "AuditLog",
                  "icon": "bi-clock-history",
                  "rule": "Module:Administration",
                  "page": "audit-log"
                },
                {
                  "key": "admin.authaudit",
                  "parent": "admin.sub.monitoring",
                  "kind": "link",
                  "order": 20,
                  "titleKey": "Authorization Audit",
                  "icon": "bi-journal-check",
                  "rule": "Module:Administration",
                  "page": "authorization-audit"
                },
                {
                  "key": "admin.dbupdate",
                  "parent": "admin.sub.monitoring",
                  "kind": "link",
                  "order": 25,
                  "titleKey": "Database Update",
                  "icon": "bi-database-up",
                  "rule": "Module:Administration",
                  "page": "database-update"
                },
                {
                  "key": "admin.license",
                  "parent": "admin.sub.monitoring",
                  "kind": "link",
                  "order": 26,
                  "titleKey": "Licence",
                  "icon": "bi-key",
                  "rule": "Module:Administration",
                  "page": "license"
                },
                {
                  "key": "admin.performance",
                  "parent": "admin.sub.monitoring",
                  "kind": "link",
                  "order": 30,
                  "titleKey": "Performance Testing",
                  "icon": "bi-speedometer2",
                  "rule": "Module:Administration",
                  "page": "performance"
                },
                {
                  "key": "admin.hangfire",
                  "parent": "admin.sub.monitoring",
                  "kind": "link",
                  "order": 40,
                  "titleKey": "Background Jobs Dashboard",
                  "icon": "bi-hdd-stack",
                  "rule": "Module:Administration",
                  "url": "/hangfire",
                  "newTab": true
                }
              ],
              "visibility": {
                "modules": [
                  {
                    "key": "EngineeringManagement",
                    "titleKey": "EngineeringManagement"
                  },
                  {
                    "key": "AIIntelligence",
                    "titleKey": "AI & Knowledge"
                  },
                  {
                    "key": "CorrespondenceDocControl",
                    "titleKey": "CorrespondenceDocControl"
                  },
                  {
                    "key": "QualityControl",
                    "titleKey": "QualityControl"
                  },
                  {
                    "key": "ContractManagement",
                    "titleKey": "ContractManagement"
                  },
                  {
                    "key": "ProjectControls",
                    "titleKey": "ProjectControls"
                  },
                  {
                    "key": "CmmsIntegration",
                    "titleKey": "CmmsIntegration"
                  },
                  {
                    "key": "Inventory",
                    "titleKey": "Warehouse"
                  },
                  {
                    "key": "Operations",
                    "titleKey": "Operations & Production"
                  },
                  {
                    "key": "Administration",
                    "titleKey": "Administration"
                  },
                  {
                    "key": "QuickSetup",
                    "titleKey": "Quick Setup"
                  },
                  {
                    "key": "ImportCenter",
                    "titleKey": "IC_Title"
                  }
                ],
                "items": [
                  {
                    "module": "CmmsIntegration",
                    "key": "Equipment",
                    "resource": null,
                    "titleKey": "Equipment"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Instrument",
                    "resource": null,
                    "titleKey": "Instrument Passport"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Asset",
                    "resource": null,
                    "titleKey": "Assets"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "MaintenanceStrategy",
                    "resource": "MaintenanceStrategy",
                    "titleKey": "Maintenance Strategy",
                    "subgroup": "Maintenance Planning"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "MaintenancePlan",
                    "resource": "MaintenancePlan",
                    "titleKey": "Maintenance Plan",
                    "subgroup": "Maintenance Planning"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "CmmsOperations",
                    "resource": "WorkOrder",
                    "titleKey": "Maintenance Backlog",
                    "subgroup": "Maintenance Planning"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "MaintenanceCalendar",
                    "resource": "WorkOrder",
                    "titleKey": "Maintenance Calendar",
                    "subgroup": "Maintenance Planning"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "JobPlan",
                    "resource": "JobPlan",
                    "titleKey": "Job Plans"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "WorkRequest",
                    "resource": "WorkRequest",
                    "titleKey": "Work Requests"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "WorkOrder",
                    "resource": "WorkOrder",
                    "titleKey": "Work Order"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "SparePart",
                    "resource": null,
                    "titleKey": "Spare Parts"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Team",
                    "resource": "Team",
                    "titleKey": "Teams"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Crew",
                    "resource": "Crew",
                    "titleKey": "Crews"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "ShiftHandover",
                    "resource": "ShiftHandover",
                    "titleKey": "Shift Handovers"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "MaintenanceMasterData",
                    "resource": "MaintenanceMasterData",
                    "titleKey": "Maintenance Master Data"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "EquipmentClassification",
                    "resource": "MaintenanceMasterData",
                    "titleKey": "Equipment Classification"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "RcmFmea",
                    "resource": "RCMFMEA",
                    "titleKey": "RCM / FMEA"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "EquipmentCriticality",
                    "resource": "EquipmentCriticality",
                    "titleKey": "Criticality Analysis"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "CriticalityAssessment",
                    "resource": "CriticalityAssessment",
                    "titleKey": "Criticality Assessment"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Reliability",
                    "resource": "Reliability",
                    "titleKey": "Reliability"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Inspection",
                    "resource": "Inspection",
                    "titleKey": "Inspections"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Kpi",
                    "resource": "Reliability",
                    "titleKey": "KPI Dashboard"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Permit",
                    "resource": "Permit",
                    "titleKey": "Permits"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "FunctionalLocation",
                    "resource": "FunctionalLocation",
                    "titleKey": "Functional Locations"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "Barcode",
                    "resource": "Barcode",
                    "titleKey": "Barcode"
                  },
                  {
                    "module": "CmmsIntegration",
                    "key": "CmmsReadiness",
                    "resource": "MaintenanceMasterData",
                    "titleKey": "CMMS Readiness"
                  }
                ]
              }
            }
            """),
    ];
}
