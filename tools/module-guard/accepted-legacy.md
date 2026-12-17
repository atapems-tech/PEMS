# Accepted old code (generated 2026-12-17, from main 761d374d)

This is the old hard-coded module C# that existed before the lock. It is accepted as it is, but it may only shrink: when a module is converted, its entries disappear. Nothing new may be added (module_code.py refuses it). Every entry has its pattern-based replacement. Regenerate: see README.md "Accepted old code".

    MODULE_PLACES (refused to grow):
      home: PEMS.Web/Functions/<M>/ and any file whose namespace is PEMS.Web.Functions.<M> (the module home, closed to new code)
      operation: a class with [PemsOperation] members or that implements an interface with them, and that interface (module services and contracts), anywhere outside the tests; one place per operation model ('operations of MOC'), so module code cannot move from one module to another; the platform's own models (PLATFORM_OPERATIONS) are open
      module-named: a product code file outside the engines whose folder (below its project and CONTAINERS) or file name starts with a module key or one of its MODULE_WORDS: PEMS.Web/Services/OrganizationPageService.cs, PEMS.Persistence/Seed/MOCWorkflowSeeder.cs, PEMS.Web/Controllers/MocController.cs, PEMS.Web/Views/Moc/, PEMS.Web/Helpers/VdrUi.cs; WORD_KEYS match a new file only by a whole folder name
    OPEN_PLACES (grow freely):
      PEMS.Web/Functions/EngineRegistrations  (the engine scan of the module home)
      PEMS.Web/Definitions/  (engines)
      PEMS.Application/Definitions/  (engines)
      PEMS.Persistence/Definitions/  (engines)
      PEMS.UI/  (components)
      PEMS.UI.Abstractions/  (components)
      PEMS.Domain/  (platform: domain)
      PEMS.Shared/  (platform)
      PEMS.Licensing/  (platform: licensing)
      PEMS.Infrastructure/  (platform: infrastructure)
      PEMS.AI/  (platform: AI)
      PEMS.WorkflowPlatform/  (platform: workflow engine)
      PEMS.Migrations/  (platform: migrations)
      PEMS.Persistence/Context/  (platform: persistence context)
      PEMS.Persistence/Configurations/  (platform: persistence configuration)
      PEMS.Persistence/Identity/  (platform: identity)
      PEMS.Application/Common/  (platform)
      PEMS.Application/Expressions/  (engines)
      PEMS.Application/Grids/  (engines)
      PEMS.Application/Imports/  (engines: staged import)
      PEMS.Application/Numbering/  (engines: numbering)
      PEMS.Application/Uploads/  (engines: uploads)
      PEMS.Application/Validation/  (engines: validation)
      PEMS.Application/Migration/  (platform: migrator)
      PEMS.Application/ActorResolution/  (engines: actors)
      PEMS.Application/Exceptions/  (platform)
      PEMS.Web/Program.cs  (platform: start)
      PEMS.Web/Api/  (platform: API)
      PEMS.Web/Hubs/  (platform: notifications hub)
      PEMS.Web/wwwroot/lib/  (vendor library)
      PEMS.Web/wwwroot/dist/  (vendor bundle)
      PEMS.Application/Organization/IOrganizationSubordinateResolver.cs  (platform: actor resolution)
      PEMS.Application/Organization/OrganizationResolverContracts.cs  (platform: actor resolution)
      PEMS.Persistence/Servises/OrganizationResolver.cs  (platform: actor resolution)
      PEMS.Persistence/Servises/OrganizationSubordinateResolver.cs  (platform: actor resolution)
      PEMS.Persistence/Servises/OrganizationManagerChain.cs  (platform: actor resolution)
      */Security/  (platform: security)
      */Navigation/  (platform: navigation)
      */Helpers/  (platform: helpers)
      */Configuration/  (platform: configuration)
      */Localization/  (platform: localization)
      */Diagnostics/  (platform: diagnostics)
      */Licensing/  (platform: licensing)
      */DTOs/  (platform: DTOs)
      */Dtos/  (platform: DTOs)
    module places now (code tokens / lines):
      Functions/Ai: 14805 / 1641
      Functions/Assets: 36964 / 3637
      Functions/Barcode: 5499 / 465
      Functions/Correspondence: 62947 / 4839
      Functions/Documents: 40601 / 3547
      Functions/Help: 10915 / 1101
      Functions/Imports: 16288 / 1697
      Functions/Indicators: 6525 / 479
      Functions/Maintenance: 29451 / 2290
      Functions/Moc: 2725 / 231
      Functions/Organization: 12452 / 820
      Functions/PartCatalogue: 37907 / 2318
      Functions/Permits: 16491 / 1553
      Functions/Production: 14727 / 1383
      Functions/Quality: 5616 / 397
      Functions/Reliability: 43907 / 4328
      Functions/Supply: 47535 / 4131
      Functions/Tasks: 26550 / 1742
      Functions/Vdr: 8894 / 790
      Functions/Warehouse: 36884 / 3078
      Functions/Work: 44146 / 3822
      Functions/Workspace: 36937 / 3364
      ai code in PEMS.Application/DTOs: 240 / 27
      ai code in PEMS.Application/Interfaces: 291 / 20
      barcode code in PEMS.Application/DTOs: 319 / 38
      barcode code in PEMS.Application/Interfaces: 350 / 31
      correspondence code in PEMS.Application/DTOs: 3409 / 377
      correspondence code in PEMS.Application/Interfaces: 3738 / 271
      correspondence code in PEMS.Persistence/Seed: 39 / 6
      correspondence code in PEMS.Persistence/Servises: 9865 / 768
      correspondence code in PEMS.Web/BackgroundJobs: 757 / 131
      correspondence code in PEMS.Web/Helpers: 603 / 53
      documents code in PEMS.Application/DTOs: 1248 / 140
      documents code in PEMS.Application/Interfaces: 225 / 26
      documents code in PEMS.Persistence/Servises: 569 / 82
      help code in PEMS.Application/DTOs: 1553 / 168
      help code in PEMS.Application/Interfaces: 677 / 66
      help code in PEMS.Persistence/Seed: 611 / 52
      maintenance code in PEMS.Application/DTOs: 2711 / 312
      maintenance code in PEMS.Application/Interfaces: 726 / 89
      maintenance code in PEMS.Persistence/Seed: 5083 / 375
      maintenance code in PEMS.Persistence/Servises: 1351 / 126
      moc code in PEMS.Persistence/Seed: 665 / 110
      operations of Contract: 621 / 38
      operations of ContractApprovalRule: 183 / 15
      operations of Crew: 79 / 8
      operations of DocumentWorkflow: 559 / 96
      operations of EngineeringIntelligence: 315 / 25
      operations of GasTest: 130 / 13
      operations of Help: 939 / 50
      operations of Inspection: 126 / 12
      operations of Irn: 210 / 15
      operations of Irn+PurchaseOrder: 532 / 78
      operations of Isolation: 161 / 14
      operations of JobPlan: 245 / 18
      operations of KnowledgeBase: 74 / 9
      operations of MOC: 374 / 35
      operations of MaterialStock: 2641 / 333
      operations of Mdb: 284 / 22
      operations of Organization: 8201 / 515
      operations of OrganizationImport: 824 / 67
      operations of Permit: 357 / 27
      operations of PoAuthority+PurchaseOrder: 943 / 66
      operations of PreProcurement: 446 / 51
      operations of ProductionOrder: 439 / 28
      operations of ProductionRun: 828 / 51
      operations of PurchaseOrder: 111 / 12
      operations of RoutingRule: 133 / 14
      operations of ShiftHandover: 218 / 16
      operations of Simops: 187 / 13
      operations of TechnicalQuery: 1177 / 144
      operations of Transmittal: 278 / 22
      operations of VdrWorkflow: 300 / 32
      operations of WorkOrder: 435 / 26
      operations of WorkOrderMaterial+WorkOrderSkill+WorkOrderSpare: 287 / 16
      operations of WorkOrderReview: 149 / 15
      operations of WorkRequest: 6356 / 602
      organization code in PEMS.Application/DTOs: 511 / 57
      organization code in PEMS.Application/Interfaces: 243 / 21
      organization code in PEMS.Application/Organization: 326 / 41
      organization code in PEMS.Persistence/Servises: 10511 / 861
      part-catalogue code in PEMS.Application/DTOs: 4021 / 453
      part-catalogue code in PEMS.Application/Interfaces: 2240 / 204
      part-catalogue code in PEMS.Application/PartCatalogue: 5477 / 448
      part-catalogue code in PEMS.Persistence/Seed: 3197 / 252
      part-catalogue code in PEMS.Persistence/Servises: 6664 / 486
      part-catalogue code in PEMS.Persistence/Workflow: 976 / 90
      part-catalogue code in PEMS.Web/Helpers: 3142 / 241
      permits code in PEMS.Application/DTOs: 1302 / 147
      permits code in PEMS.Application/Interfaces: 96 / 11
      permits code in PEMS.Persistence/Seed: 1152 / 148
      production code in PEMS.Application/DTOs: 1559 / 170
      production code in PEMS.Application/Interfaces: 807 / 149
      production code in PEMS.Persistence/Servises: 1662 / 193
      quality code in PEMS.Application/DTOs: 173 / 19
      quality code in PEMS.Application/Interfaces: 19 / 2
      quality code in PEMS.Persistence/Seed: 139 / 20
      reliability code in PEMS.Application/DTOs: 5145 / 598
      reliability code in PEMS.Application/Interfaces: 814 / 93
      reliability code in PEMS.Persistence/DataMigrations: 329 / 60
      reliability code in PEMS.Web/Helpers: 282 / 39
      supply code in PEMS.Application/DTOs: 914 / 97
      supply code in PEMS.Application/Interfaces: 200 / 19
      supply code in PEMS.Persistence/Seed: 617 / 63
      tasks code in PEMS.Application/DTOs: 2404 / 270
      tasks code in PEMS.Application/Interfaces: 1425 / 71
      tasks code in PEMS.Persistence/Servises: 1178 / 85
      tasks code in PEMS.Web/Helpers: 445 / 43
      vdr code in PEMS.Application/DTOs: 1958 / 213
      vdr code in PEMS.Application/Interfaces: 895 / 62
      vdr code in PEMS.Persistence/Seed: 682 / 109
      vdr code in PEMS.Persistence/Servises: 1170 / 111
      vdr code in PEMS.Web/Helpers: 982 / 109
      warehouse code in PEMS.Application/DTOs: 550 / 61
      warehouse code in PEMS.Application/Interfaces: 1251 / 135
      warehouse code in PEMS.Application/Inventory: 2656 / 354
      warehouse code in PEMS.Application/Replenishment: 1835 / 136
      warehouse code in PEMS.Persistence/Seed: 546 / 79
      warehouse code in PEMS.Persistence/Servises: 5412 / 481
      warehouse code in PEMS.Web/Areas: 767 / 66
      warehouse code in PEMS.Web/Helpers: 91 / 11
      warehouse code in PEMS.Web/Security: 163 / 28
      work code in PEMS.Application/DTOs: 1030 / 114
      work code in PEMS.Application/Interfaces: 369 / 35
      work code in PEMS.Persistence/Seed: 6191 / 454
      work code in PEMS.Persistence/Servises: 1921 / 161
      work code in PEMS.Persistence/Workflow: 2033 / 197
    unsure, treated as open (280 files):
      PEMS.Application/Interfaces: 99
      PEMS.Persistence/Initialization: 2
      PEMS.Persistence/Seed: 27
      PEMS.Persistence/Servises: 43
      PEMS.Persistence/Workflow: 7
      PEMS.Web/Areas: 2
      PEMS.Web/Controllers: 17
      PEMS.Web/DATA: 2
      PEMS.Web/Models: 8
      PEMS.Web/Repositories: 2
      PEMS.Web/Resources: 2
      PEMS.Web/Services: 4
      PEMS.Web/Views: 21
      PEMS.Web/wwwroot: 44

## Ai

    module ai: 34 C# operations and 0 named functions/queries in PEMS.Web/Functions/Ai (14 files, 2088 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/ai.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other ai code outside PEMS.Web/Functions (10 files, 276 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: AIReliabilityInsightDto.cs (34)
        PEMS.Application/Interfaces: AiExtractionRows.cs (11), AiInsightsRows.cs (10), AiSearchRows.cs (7), IAIReliabilityInsightService.cs (19)
        PEMS.Domain/Entities: AIConfidenceSettings.cs (19), AIDocumentClassification.cs (55), AIExtractedSpecification.cs (28), AIExtractedTag.cs (39), AIReliabilityInsight.cs (54)
    - AiExtraction.ApproveSpec (ApproveSpecAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - AiExtraction.ApproveTag (ApproveTagAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - AiExtraction.Files (FilesAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - AiExtraction.RejectSpec (RejectSpecAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - AiExtraction.RejectTag (RejectTagAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - AiExtraction.Review (ReviewAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction-review.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - AiExtraction.Specs (SpecsAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - AiExtraction.Tags (TagsAsync, PEMS.Web/Functions/Ai/AiExtraction.cs)
        called by: screen/core/core.ai-extraction-review.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - AiInsights.DelayByDiscipline (DelayByDisciplineAsync, PEMS.Web/Functions/Ai/AiInsights.cs)
        called by: screen/core/core.ai-insights.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - AiInsights.DelayByStage (DelayByStageAsync, PEMS.Web/Functions/Ai/AiInsights.cs)
        called by: screen/core/core.ai-insights.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - AiInsights.DelayByVendor (DelayByVendorAsync, PEMS.Web/Functions/Ai/AiInsights.cs)
        called by: screen/core/core.ai-insights.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - AiInsights.DelaySummary (DelaySummaryAsync, PEMS.Web/Functions/Ai/AiInsights.cs)
        called by: screen/core/core.ai-insights.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - AiInsights.NcrPatterns (NcrPatternsAsync, PEMS.Web/Functions/Ai/AiInsights.cs)
        called by: screen/core/core.ai-insights.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - AiSearch.Disciplines (DisciplinesAsync, PEMS.Web/Functions/Ai/AiSearch.cs)
        called by: screen/core/core.ai-search.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - AiSearch.DocumentTypes (DocumentTypesAsync, PEMS.Web/Functions/Ai/AiSearch.cs)
        called by: screen/core/core.ai-search.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - AiSearch.Search (SearchAsync, PEMS.Web/Functions/Ai/AiSearch.cs)
        called by: screen/core/core.ai-search.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - AiSearch.Statuses (StatusesAsync, PEMS.Web/Functions/Ai/AiSearch.cs)
        called by: screen/core/core.ai-search.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentUpload.Upload (UploadAsync, PEMS.Web/Functions/Ai/DocumentUpload.cs)
        called by: module/core/documents.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Intake.Detail (DetailAsync, PEMS.Web/Functions/Ai/Intake.cs)
        called by: screen/core/core.intake-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Intake.Disciplines (DisciplinesAsync, PEMS.Web/Functions/Ai/Intake.cs)
        called by: screen/core/core.intake-review.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Intake.Queue (QueueAsync, PEMS.Web/Functions/Ai/Intake.cs)
        called by: screen/core/core.intake.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Intake.Reject (RejectAsync, PEMS.Web/Functions/Ai/Intake.cs)
        called by: screen/core/core.intake-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Intake.Route (RouteAsync, PEMS.Web/Functions/Ai/Intake.cs)
        called by: screen/core/core.intake-review.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - KnowledgeBase.Search (SearchAsync, PEMS.Web/Functions/Ai/AiSearch.cs)
        called by: screen/core/core.knowledge-base.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - RoutingRule.Set (SetRuleAsync, PEMS.Web/Functions/Ai/RoutingRuleService.cs)
        called by: screen/core/core.routing-rules.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - RoutingRule.SetConfidence (UpdateConfidenceSettingsAsync, PEMS.Web/Functions/Ai/RoutingRuleService.cs)
        called by: screen/core/core.routing-confidence.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TableExtraction.BulkConfirm (BulkConfirmAsync, PEMS.Web/Functions/Ai/TableExtraction.cs)
        called by: screen/core/core.table-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TableExtraction.ConfirmRow (ConfirmRowAsync, PEMS.Web/Functions/Ai/TableExtraction.cs)
        called by: screen/core/core.table-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TableExtraction.ConfirmRowManual (ConfirmRowManualAsync, PEMS.Web/Functions/Ai/TableExtraction.cs)
        called by: screen/core/core.table-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TableExtraction.RejectRow (RejectRowAsync, PEMS.Web/Functions/Ai/TableExtraction.cs)
        called by: screen/core/core.table-extraction-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TableExtraction.StageForReview (StageForReviewAsync, PEMS.Web/Functions/Ai/TableExtraction.cs)
        called by: screen/core/core.table-extraction-result.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TablePage.Analysis (AnalysisAsync, PEMS.Web/Functions/Ai/TableExtractionPages.cs)
        called by: screen/core/core.table-extraction-result.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TablePage.AnalysisRows (AnalysisRowsAsync, PEMS.Web/Functions/Ai/TableExtractionPages.cs)
        called by: screen/core/core.table-extraction-result.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TablePage.AnalysisWarnings (AnalysisWarningsAsync, PEMS.Web/Functions/Ai/TableExtractionPages.cs)
        called by: screen/core/core.table-extraction-result.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Assets

    Traceback (most recent call last):
      File "C:\titan-wt\wt-lock2\tools\module-guard\plan_check.py", line 325, in <module>
        sys.exit(main())
                 ^^^^^^
      File "C:\titan-wt\wt-lock2\tools\module-guard\plan_check.py", line 304, in main
        print("\n".join(module_report(root, module, patterns)))
                        ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\titan-wt\wt-lock2\tools\module-guard\plan_check.py", line 131, in module_report
        if re.search(rf"\binterface\s+{c}\b", text):
           ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\__init__.py", line 176, in search
        return _compile(pattern, flags).search(string)
               ^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\__init__.py", line 294, in _compile
        p = _compiler.compile(pattern, flags)
            ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\_compiler.py", line 743, in compile
        p = _parser.parse(p, flags)
            ^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\_parser.py", line 985, in parse
        raise source.error("unbalanced parenthesis")
    re.error: unbalanced parenthesis at position 67

## Barcode

    module barcode: 17 C# operations and 0 named functions/queries in PEMS.Web/Functions/Barcode (3 files, 612 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/barcode.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other barcode code outside PEMS.Web/Functions (5 files, 185 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: BarcodeDtos.cs (50)
        PEMS.Application/Interfaces: BarcodeFileResult.cs (5), IBarcodeRenderingService.cs (28), IBarcodeService.cs (42)
        PEMS.Domain/Entities: BarcodeIdentity.cs (60)
    - Barcode.Active (ActiveAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Barcode.BulkGenerate (BulkGenerateAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: screen/core/core.barcode-bulk.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Barcode.Candidates (CandidatesAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: screen/core/core.barcode-bulk.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Barcode.Disable (DisableAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Barcode.Disciplines (DisciplinesAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: screen/core/core.barcode-bulk.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Barcode.EquipmentTypes (EquipmentTypesAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: screen/core/core.barcode-bulk.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Barcode.Generate (GenerateAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Barcode.LabelPdf (LabelPdfAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (provider pdf)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - Barcode.LabelSheet (LabelSheetAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (provider pdf)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - Barcode.Png (PngAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Barcode.Print (PrintAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (handler operation.invoke)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - Barcode.Recent (RecentAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: screen/core/core.barcodes.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Barcode.Replace (ReplaceAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Barcode.Resolve (ResolveAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Barcode.ResolveJson (ResolveJsonAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Barcode.Revoke (RevokeAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Barcode.Svg (SvgAsync, PEMS.Web/Functions/Barcode/Barcodes.cs)
        called by: module/core/barcode.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Correspondence

    module correspondence: 96 C# operations and 6 named functions/queries in PEMS.Web/Functions/Correspondence (26 files, 5895 lines). Each becomes a part of a definition; then delete it and its caller.
    definitions: 1 model(s) (correspondence.letter.json), 0 flow(s). Put each piece below into them.
    other correspondence code outside PEMS.Web/Functions (47 files, 2976 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: CorrespondenceReportDto.cs (22), LetterAccessDtos.cs (25), LetterComposeDtos.cs (120), LetterDtos.cs (242), LetterTimelineEventDto.cs (13), LetterWorkspaceDtos.cs (79)
        PEMS.Application/Interfaces: ICorrespondenceReportService.cs (13), ILetterCartableService.cs (115), ILetterComplianceService.cs (45), ILetterComposeService.cs (52), ILetterNumberingService.cs (16), ILetterReferralService.cs (17), ILetterReminderService.cs (21), ILetterService.cs (140) ...
        PEMS.Domain/Entities: Letter.cs (180), LetterApprovalStep.cs (32), LetterContactGroup.cs (43), LetterDelegation.cs (33), LetterLink.cs (28), LetterNumberSequence.cs (23), LetterRecipient.cs (36), LetterReferral.cs (47) ...
        PEMS.Persistence/Seed: LetterTemplateSeeder.cs (14)
        PEMS.Persistence/Servises: LetterComposeService.cs (653), LetterFolderQuery.cs (102), LetterThreadQuery.cs (143), LetterVisibility.cs (53)
        PEMS.Web/BackgroundJobs: LetterPersonalReminderBackgroundService.cs (45), LetterReminderBackgroundService.cs (124)
        PEMS.Web/Helpers: LetterListExport.cs (70)
    - Cartable.AddReminder (AddReminderAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letters.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.Contacts (ContactsAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Cartable.CreateDelegation (CreateDelegationAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-delegations.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.Delegations (DelegationsAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-delegations.json (provider operation-options), screen/core/core.letter-delegations.json (provider operation), screen/core/core.letter-delegations.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Cartable.DeleteTag (DeleteTagAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-tags.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.Group (GroupAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-contact-groups.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Cartable.Groups (GroupsAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-contact-groups.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Cartable.Reminders (RemindersAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-reminders.json (provider operation)
        fits (notify): use a flow effect { kind: notify, roles, text } or a flow timer (afterHours, notify); the model's reminders section for dates (example PEMS.Web/Definitions/ModelWorkflowRuntime.cs; guideline 14 sections 2 (reminders) and 3 (timers, effects)). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Cartable.Rule (RuleAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-rules.json (call)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - Cartable.Rules (RulesAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-rules.json (provider operation)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - Cartable.SaveGroup (SaveGroupAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-contact-groups.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.SaveRule (SaveRuleAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-rules.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.SaveSettings (SaveSettingsAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-settings.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.SaveTag (SaveTagAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-tags.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.Settings (SettingsAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-settings.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Cartable.Tag (TagAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: screen/core/core.letter-tags.json (call)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Cartable.Tags (TagsAsync, PEMS.Web/Functions/Correspondence/LetterCartable.cs)
        called by: module/core/correspondence.json (provider operation), module/core/correspondence.json (provider operation-options)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Dcc.CheckDuplicate (CheckDuplicateAsync, PEMS.Web/Functions/Correspondence/Dcc.cs)
        called by: no definition (dead? delete it)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - Dcc.Links (LinksAsync, PEMS.Web/Functions/Correspondence/Dcc.cs)
        called by: no definition (dead? delete it)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Dcc.NextNumber (NextNumberAsync, PEMS.Web/Functions/Correspondence/Dcc.cs)
        called by: no definition (dead? delete it)
        fits (numbering): use the field's numbering pattern with tokens such as {jyyyy} and {seq:4} (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (numbering)). Missing an input? Extend PEMS.Application/Numbering generically: allowed
    - Dcc.OutgoingForReply (OutgoingForReplyAsync, PEMS.Web/Functions/Correspondence/Dcc.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Dcc.Parties (PartiesAsync, PEMS.Web/Functions/Correspondence/Dcc.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Dcc.PartyThread (PartyThreadAsync, PEMS.Web/Functions/Correspondence/Dcc.cs)
        called by: screen/core/core.dcc.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Dcc.People (PeopleAsync, PEMS.Web/Functions/Correspondence/Dcc.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - DccIncoming.Employees (EmployeesAsync, PEMS.Web/Functions/Correspondence/DccIncoming.cs)
        called by: screen/core/core.dcc.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DccIncoming.Parties (PartiesAsync, PEMS.Web/Functions/Correspondence/DccIncoming.cs)
        called by: screen/core/core.dcc.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DccIncoming.Register (RegisterAsync, PEMS.Web/Functions/Correspondence/DccIncoming.cs)
        called by: screen/core/core.dcc.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Letter.AddRecipient (AddRecipientAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Letter.Approve (ApproveAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.Archive (ArchiveAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.AttachTag (AttachTagAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Letter.Bulk (BulkAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letters.json (handler operation.invoke), screen/core/core.letters.json (handler operation.invoke), screen/core/core.letters.json (handler operation.invoke), screen/core/core.letters.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Letter.Close (CloseAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.CompleteReferral (CompleteReferralAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.DetachTag (DetachTagAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Letter.DiscardDraft (DiscardDraftAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Letter.EmployeePicker (EmployeePickerAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: module/core/correspondence.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Letter.EmptyTrash (EmptyTrashAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: module/core/correspondence.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Letter.Issue (IssueAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Letter.MarkRecipientRead (MarkRecipientReadAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.MarkReferralRead (MarkReferralReadAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.ReassignApprover (ReassignApproverAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.Refer (ReferAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: module/core/correspondence.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Letter.Reject (RejectAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.RemoveAttachment (RemoveAttachmentAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Letter.Resubmit (ResubmitAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: module/core/correspondence.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Letter.ReturnForRevision (ReturnForRevisionAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Letter.SaveDraft (SaveDraftAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: module/core/correspondence.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Letter.Send (SendAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (notify): use a flow effect { kind: notify, roles, text } or a flow timer (afterHours, notify); the model's reminders section for dates (example PEMS.Web/Definitions/ModelWorkflowRuntime.cs; guideline 14 sections 2 (reminders) and 3 (timers, effects)). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.SendReminders (SendRemindersAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-dashboard.json (handler operation.invoke)
        fits (notify): use a flow effect { kind: notify, roles, text } or a flow timer (afterHours, notify); the model's reminders section for dates (example PEMS.Web/Definitions/ModelWorkflowRuntime.cs; guideline 14 sections 2 (reminders) and 3 (timers, effects)). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.SetResponseDue (SetResponseDueAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Letter.Sign (SignAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.SubmitForReview (SubmitForReviewAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Letter.ThreadMembers (ThreadMembersAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: module/core/correspondence.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Letter.ToggleStar (ToggleStarAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: module/core/correspondence.json (handler operation.invoke), screen/core/core.letters.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Letter.UploadAttachment (UploadAttachmentAsync, PEMS.Web/Functions/Correspondence/Letter.cs)
        called by: screen/core/core.letter-details.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - LetterCompose.Approvers (ApproversAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: module/core/correspondence.json (provider operation-options)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - LetterCompose.Audit (AuditAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letter-history.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterCompose.ComplianceCsv (ComplianceCsvAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: module/core/correspondence.json (provider operation-file)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - LetterCompose.Documents (DocumentsAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letters.json (provider operation-options)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - LetterCompose.EditorImage (EditorImageAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letters.json (handler operation.invoke)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - LetterCompose.HistoryHead (HistoryHeadAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letter-history.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterCompose.IncomingRecord (IncomingRecordAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letters.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - LetterCompose.Record (RecordAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: module/core/correspondence.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - LetterCompose.RegisterIncoming (RegisterIncomingAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letters.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - LetterCompose.Save (SaveAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: module/core/correspondence.json (handler operation.invoke), module/core/correspondence.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - LetterCompose.Submit (SubmitAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: module/core/correspondence.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - LetterCompose.Versions (VersionsAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letter-history.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterCompose.Viewed (ViewedAsync, PEMS.Web/Functions/Correspondence/LetterComposeForm.cs)
        called by: screen/core/core.letter-history.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterDetail.Actions (ActionsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterDetail.Approvers (ApproversAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation-options)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - LetterDetail.Attachments (AttachmentsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - LetterDetail.Conversation (ConversationAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterDetail.Head (HeadAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterDetail.Recipients (RecipientsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (access): use the model's access: rights, permissions and rowAccess (roles, where with $user, $userDepartment, $userEmployee, everyone, exists) (example PEMS.Persistence/Definitions/System/model/core/correspondence.letter.json; guideline 10 section 2 (rowAccess); guideline 14 section 2 (access)). Missing an input? Extend PEMS.Web/Definitions/RecordRowAccess.cs generically: allowed
    - LetterDetail.Referrals (ReferralsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterDetail.Reviews (ReviewsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - LetterDetail.Steps (StepsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - LetterDetail.TagOptions (TagOptionsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterDetail.Tags (TagsAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - LetterDetail.Timeline (TimelineAsync, PEMS.Web/Functions/Correspondence/LetterDetails.cs)
        called by: screen/core/core.letter-details.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.Attention (AttentionAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-dashboard.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterPage.Counts (CountsAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letters.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - LetterPage.Dashboard (DashboardAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-dashboard.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.DashboardAging (DashboardAgingAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-dashboard.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.DashboardPriority (DashboardPriorityAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-dashboard.json (provider operation)
        fits (rank): use the rank handlers of the record engine (rank.up, rank.down, rank.reorder, rank.set-scope) over a rank field of the model (example PEMS.Web/Definitions/RecordRanks.cs; guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordRanks.cs generically: allowed
    - LetterPage.DashboardStatus (DashboardStatusAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-dashboard.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - LetterPage.DashboardType (DashboardTypeAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-dashboard.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.Export (ExportAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: module/core/correspondence.json (provider operation-file)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - LetterPage.List (ListAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letters.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterPage.MyReferrals (MyReferralsAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-my-referrals.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - LetterPage.Report (ReportAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-cartable-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.ReportDisciplines (ReportDisciplinesAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-cartable-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.ReportMonths (ReportMonthsAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-cartable-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.ReportSla (ReportSlaAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-cartable-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - LetterPage.ReportSubordinates (ReportSubordinatesAsync, PEMS.Web/Functions/Correspondence/LetterPages.cs)
        called by: screen/core/core.letter-cartable-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - named correspondence.check-template-tokens (PEMS.Web/Functions/Correspondence/LetterTemplate.cs)
        called by: module/core/correspondence.json (function), module/core/correspondence.json (function)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - named correspondence.create-tag (PEMS.Web/Functions/Correspondence/Tags.cs)
        called by: screen/core/core.tags.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named correspondence.delete-tag (PEMS.Web/Functions/Correspondence/Tags.cs)
        called by: screen/core/core.tags.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named correspondence.letter-pdf (PEMS.Web/Functions/Correspondence/LetterPdf.cs)
        called by: module/core/correspondence.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named correspondence.tags (PEMS.Web/Functions/Correspondence/Tags.cs)
        called by: screen/core/core.tags.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named correspondence.template-preview (PEMS.Web/Functions/Correspondence/LetterTemplate.cs)
        called by: screen/core/core.letter-template-preview.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Documents

    module documents: 113 C# operations and 19 named functions/queries in PEMS.Web/Functions/Documents (20 files, 4769 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/documents.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other documents code outside PEMS.Web/Functions (14 files, 693 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: MDRImportDtos.cs (120), TransmittalDto.cs (91)
        PEMS.Application/Interfaces: DccIncomingRows.cs (6), DccRows.cs (9), IMDRImportService.cs (30), ITransmittalNumberingService.cs (12), ITransmittalService.cs (54)
        PEMS.Domain/Entities: MDRImportBatch.cs (41), MDRImportRow.cs (36), Transmittal.cs (86), TransmittalItem.cs (47), TransmittalRecipient.cs (47)
        PEMS.Persistence/Servises: TransmittalLinker.cs (56), TransmittalNumberingService.cs (58)
    - DocumentPage.DccCounts (DccCountsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.dcc.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - DocumentPage.DccRecent (DccRecentAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.dcc.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.DccUnlinked (DccUnlinkedAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.dcc.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - DocumentPage.EngDocsCounts (EngDocsCountsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-docs.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - DocumentPage.EngDocsExport (EngDocsExportAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: module/core/documents.json (provider operation-file)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - DocumentPage.EngDocsList (EngDocsListAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-docs.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.EngDocsStatuses (EngDocsStatusesAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-docs.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.IntelligenceCounts (IntelligenceCountsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - DocumentPage.IntelligencePending (IntelligencePendingAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.IntelligenceStages (IntelligenceStagesAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.MdbDocumentOptions (MdbDocumentOptionsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.mdb.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.MdbDocuments (MdbDocumentsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.mdb.json (provider operation), screen/core/core.mdb.json (provider operation), screen/core/core.mdb.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - DocumentPage.MdbHead (MdbHeadAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.mdb.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.MdbList (MdbListAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.mdb.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.RegisterDisciplines (RegisterDisciplinesAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.document-register.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - DocumentPage.RegisterExport (RegisterExportAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: module/core/documents.json (provider operation-file)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - DocumentPage.RegisterExportSelected (RegisterExportSelectedAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: module/core/documents.json (provider operation-file)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.RegisterList (RegisterListAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.document-register.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.RegisterProjects (RegisterProjectsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.document-register.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - DocumentPage.RegisterStatuses (RegisterStatusesAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.document-register.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.ReviewClassifications (ReviewClassificationsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel-review.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.ReviewComments (ReviewCommentsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel-review.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.ReviewHead (ReviewHeadAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.ReviewStages (ReviewStagesAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel-review.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.ReviewTags (ReviewTagsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.eng-intel-review.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.TransmittalCreate (TransmittalCreateAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.transmittals.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - DocumentPage.TransmittalDocuments (TransmittalDocumentsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.transmittals.json (provider operation-options)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - DocumentPage.TransmittalHead (TransmittalHeadAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.transmittal-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.TransmittalItems (TransmittalItemsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.transmittal-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.TransmittalList (TransmittalListAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.dcc.json (provider operation-options), screen/core/core.transmittals.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.TransmittalRecipients (TransmittalRecipientsAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.transmittal-details.json (provider operation)
        fits (access): use the model's access: rights, permissions and rowAccess (roles, where with $user, $userDepartment, $userEmployee, everyone, exists) (example PEMS.Persistence/Definitions/System/model/core/correspondence.letter.json; guideline 10 section 2 (rowAccess); guideline 14 section 2 (access)). Missing an input? Extend PEMS.Web/Definitions/RecordRowAccess.cs generically: allowed
    - DocumentPage.VdrDashboard (VdrDashboardAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - DocumentPage.VdrExport (VdrExportAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: module/core/vdr.json (provider operation-file)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - DocumentPage.VdrList (VdrListAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentPage.VdrStatuses (VdrStatusesAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentPage.VdrVendorsAtRisk (VdrVendorsAtRiskAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocumentWorkflow.Approve (ApproveAsync, PEMS.Web/Functions/Documents/DocumentWorkflowService.cs)
        called by: screen/core/core.document-workflow.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - DocumentWorkflow.Check (CheckAsync, PEMS.Web/Functions/Documents/DocumentHoldService.cs)
        called by: screen/core/core.document-workflow.json (handler operation.invoke)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - DocumentWorkflow.Reject (RejectAsync, PEMS.Web/Functions/Documents/DocumentWorkflowService.cs)
        called by: screen/core/core.document-workflow.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngDocDetail.AddPin (AddPinAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngDocDetail.Comments (CommentsAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.Files (FilesAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - EngDocDetail.Head (HeadAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.History (HistoryAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.Holds (HoldsAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngDocDetail.Idc (IdcAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.IncomingLetters (IncomingLettersAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.Letters (LettersAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.OpenComments (OpenCommentsAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.Pins (PinsAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.Preview (PreviewAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - EngDocDetail.Revisions (RevisionsAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocDetail.Stages (StagesAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngDocDetail.SubmitDisciplines (SubmitDisciplinesAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation-options)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngDocDetail.Transmittals (TransmittalsAsync, PEMS.Web/Functions/Documents/EngDocDetails.cs)
        called by: screen/core/core.eng-doc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocForm.Contracts (ContractsAsync, PEMS.Web/Functions/Documents/EngineeringDocumentForm.cs)
        called by: screen/core/core.eng-docs.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocForm.Create (CreateAsync, PEMS.Web/Functions/Documents/EngineeringDocumentForm.cs)
        called by: screen/core/core.eng-docs.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngDocForm.Edit (EditAsync, PEMS.Web/Functions/Documents/EngineeringDocumentForm.cs)
        called by: module/core/documents.json (handler operation.invoke)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - EngDocForm.MaterialRequisitions (MaterialRequisitionsAsync, PEMS.Web/Functions/Documents/EngineeringDocumentForm.cs)
        called by: module/core/documents.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngDocForm.One (OneAsync, PEMS.Web/Functions/Documents/EngineeringDocumentForm.cs)
        called by: module/core/documents.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngDocForm.Revisions (RevisionsAsync, PEMS.Web/Functions/Documents/EngineeringDocumentForm.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngDocForm.UploadAttachment (UploadAttachmentAsync, PEMS.Web/Functions/Documents/EngineeringDocumentForm.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - EngineeringDashboard.AttentionQueue (AttentionQueueAsync, PEMS.Web/Functions/Documents/EngineeringDashboard.cs)
        called by: screen/core/core.engineering-dashboard.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngineeringDashboard.DisciplineRisk (DisciplineRiskAsync, PEMS.Web/Functions/Documents/EngineeringDashboard.cs)
        called by: screen/core/core.engineering-dashboard.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngineeringDashboard.Disciplines (DisciplinesAsync, PEMS.Web/Functions/Documents/EngineeringDashboard.cs)
        called by: screen/core/core.engineering-dashboard.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngineeringDashboard.MostRejected (MostRejectedAsync, PEMS.Web/Functions/Documents/EngineeringDashboard.cs)
        called by: screen/core/core.engineering-dashboard.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringDashboard.RevisionPressure (RevisionPressureAsync, PEMS.Web/Functions/Documents/EngineeringDashboard.cs)
        called by: screen/core/core.engineering-dashboard.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - EngineeringDashboard.Summary (SummaryAsync, PEMS.Web/Functions/Documents/EngineeringDashboard.cs)
        called by: screen/core/core.engineering-dashboard.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - EngineeringDocument.AnalyzeRelationships (AnalyzeRelationshipsAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringDocument.Approve (ApproveAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringDocument.Check (CheckAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - EngineeringDocument.CreateRevision (CreateRevisionAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringDocument.Delete (DeleteAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-docs.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringDocument.DeleteAttachment (DeleteAttachmentAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringDocument.Freeze (FreezeAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringDocument.Hold (HoldAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringDocument.IdcRespond (IdcRespondAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringDocument.Issue (IssueAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringDocument.RecordClientResponse (RecordClientResponseAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringDocument.Reject (RejectAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringDocument.ReleaseHold (ReleaseHoldAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringDocument.ReviseAndResubmit (ReviseAndResubmitAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringDocument.SetCommentAction (SetCommentActionAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringDocument.Submit (SubmitAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringDocument.Unfreeze (UnfreezeAsync, PEMS.Web/Functions/Documents/EngineeringDocument.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringDocumentFiles.AddComment (AddEngineeringCommentAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringDocumentFiles.RecordCommentResponse (RecordEngineeringResponseAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.eng-doc-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringIntelligence.AddComment (AddCommentAsync, PEMS.Web/Functions/Documents/DocumentCommentService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringIntelligence.AdvanceStage (AdvanceStageAsync, PEMS.Web/Functions/Documents/EngineeringDocumentIntelligenceService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringIntelligence.ApproveClassification (ApproveClassificationAsync, PEMS.Web/Functions/Documents/EngineeringDocumentIntelligenceService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringIntelligence.ApproveTagLink (ApproveTagLinkAsync, PEMS.Web/Functions/Documents/EngineeringDocumentIntelligenceService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringIntelligence.RecordCommentResponse (RecordCommentResponseAsync, PEMS.Web/Functions/Documents/EngineeringDocumentIntelligenceService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - EngineeringIntelligence.RejectClassification (RejectClassificationAsync, PEMS.Web/Functions/Documents/EngineeringDocumentIntelligenceService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - EngineeringIntelligence.RejectTagLink (RejectTagLinkAsync, PEMS.Web/Functions/Documents/EngineeringDocumentIntelligenceService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - EngineeringIntelligence.SetCommentAction (SetCommentActionStatusAsync, PEMS.Web/Functions/Documents/EngineeringDocumentIntelligenceService.cs)
        called by: screen/core/core.eng-intel-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Mdb.AddDocument (AddDocumentAsync, PEMS.Web/Functions/Documents/ManufacturerDataBookService.cs)
        called by: screen/core/core.mdb.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Mdb.Create (CreateAsync, PEMS.Web/Functions/Documents/DocumentPages.cs)
        called by: screen/core/core.mdb.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Mdb.MarkFinalIssued (MarkFinalIssuedAsync, PEMS.Web/Functions/Documents/ManufacturerDataBookService.cs)
        called by: screen/core/core.mdb.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Mdb.MarkHardCopyShipped (MarkHardCopyShippedAsync, PEMS.Web/Functions/Documents/ManufacturerDataBookService.cs)
        called by: screen/core/core.mdb.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Mdb.MarkIndexSubmitted (MarkIndexSubmittedAsync, PEMS.Web/Functions/Documents/ManufacturerDataBookService.cs)
        called by: screen/core/core.mdb.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Mdb.MarkSoftCopyDelivered (MarkSoftCopyDeliveredAsync, PEMS.Web/Functions/Documents/ManufacturerDataBookService.cs)
        called by: screen/core/core.mdb.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Mdb.RemoveDocument (RemoveDocumentAsync, PEMS.Web/Functions/Documents/ManufacturerDataBookService.cs)
        called by: screen/core/core.mdb.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Transmittal.Acknowledge (AcknowledgeAsync, PEMS.Web/Functions/Documents/TransmittalService.cs)
        called by: screen/core/core.transmittal-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Transmittal.Cancel (CancelAsync, PEMS.Web/Functions/Documents/TransmittalService.cs)
        called by: screen/core/core.transmittal-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Transmittal.MarkSent (MarkSentAsync, PEMS.Web/Functions/Documents/TransmittalService.cs)
        called by: screen/core/core.transmittal-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Transmittal.RecordResponse (RecordResponseAsync, PEMS.Web/Functions/Documents/DocumentCommentService.cs)
        called by: screen/core/core.transmittal-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Transmittal.Reissue (ReissueAsync, PEMS.Web/Functions/Documents/TransmittalService.cs)
        called by: screen/core/core.transmittal-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - VdrFiles.AddComment (AddVdrCommentAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - VdrFiles.RecordCommentResponse (RecordVdrResponseAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - VdrFiles.UploadCommentSheet (UploadVdrCommentSheetAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - VdrFiles.UploadReplySheet (UploadVdrReplySheetAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - VdrFiles.UploadSubmissionFile (UploadVdrSubmissionFileAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - VdrFiles.UploadToFtp (UploadVdrToFtpAsync, PEMS.Web/Functions/Documents/DocumentFile.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - named documents.discipline-workspace-summary (PEMS.Web/Functions/Documents/DisciplineWorkspace.cs)
        called by: screen/core/core.discipline-workspace.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.discipline-workspace-vdr-items (PEMS.Web/Functions/Documents/DisciplineWorkspace.cs)
        called by: screen/core/core.discipline-workspace.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.discipline-workspaces (PEMS.Web/Functions/Documents/DisciplineWorkspace.cs)
        called by: screen/core/core.discipline-workspaces.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.mdb-equipment (PEMS.Web/Functions/Documents/MdbOptions.cs)
        called by: module/core/documents.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.mdb-purchase-orders (PEMS.Web/Functions/Documents/MdbOptions.cs)
        called by: screen/core/core.mdb.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.mdb-vendors (PEMS.Web/Functions/Documents/MdbOptions.cs)
        called by: module/core/documents.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.ocr-counts (PEMS.Web/Functions/Documents/DocumentFlow.cs)
        called by: screen/core/core.ocr-processing.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.ocr-queue (PEMS.Web/Functions/Documents/DocumentFlow.cs)
        called by: screen/core/core.ocr-processing.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.pending (PEMS.Web/Functions/Documents/DocumentFlow.cs)
        called by: screen/core/core.document-workflow.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.retry-ocr (PEMS.Web/Functions/Documents/DocumentFlow.cs)
        called by: module/core/documents.json (function)
        fits (outside): use a part of an engine that a definition names: a generic handler or provider (allowed, no approval), its limits and keys as data or settings (example PEMS.Web/Definitions/EngineRegistrations.Platform.cs; guideline 10 section 0.2a rule 3; guideline 10 section 4). Missing an input? Extend PEMS.Web/Definitions/EngineRegistrations.cs generically: allowed
    - named documents.revision-documents (PEMS.Web/Functions/Documents/DocumentFlow.cs)
        called by: screen/core/core.document-revisions.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.revisions (PEMS.Web/Functions/Documents/DocumentFlow.cs)
        called by: screen/core/core.document-revisions.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.technical-queries (PEMS.Web/Functions/Documents/TechnicalQuery.cs)
        called by: screen/core/core.technical-queries.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.technical-query-attachments (PEMS.Web/Functions/Documents/TechnicalQuery.cs)
        called by: screen/core/core.technical-query-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.technical-query-counts (PEMS.Web/Functions/Documents/TechnicalQuery.cs)
        called by: screen/core/core.technical-queries.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.technical-query-disciplines (PEMS.Web/Functions/Documents/TechnicalQuery.cs)
        called by: screen/core/core.technical-queries.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.technical-query-head (PEMS.Web/Functions/Documents/TechnicalQuery.cs)
        called by: screen/core/core.technical-query-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.technical-query-upload (PEMS.Web/Functions/Documents/TechnicalQuery.cs)
        called by: screen/core/core.technical-query-details.json (function)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named documents.workflow-history (PEMS.Web/Functions/Documents/DocumentFlow.cs)
        called by: screen/core/core.document-workflow.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Help

    module help: 24 C# operations and 0 named functions/queries in PEMS.Web/Functions/Help (8 files, 1454 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/help.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other help code outside PEMS.Web/Functions (18 files, 824 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: HelpDtos.cs (67), HelpStandardReferenceDtos.cs (67), HelpVisualDtos.cs (96)
        PEMS.Application/Interfaces: HelpPagesRows.cs (13), HelpRows.cs (7), IHelpAiExplainerService.cs (18), IHelpPageService.cs (75), IHelpService.cs (43), IHelpStandardReferenceService.cs (26), IHelpVisualService.cs (25), IHelpWorkflowDiagramService.cs (25)
        PEMS.Domain/Entities: HelpArticle.cs (72), HelpArticleTranslation.cs (32), HelpCategory.cs (27), HelpRelatedArticle.cs (17), HelpStandardReference.cs (82), HelpVisual.cs (65)
        PEMS.Persistence/Seed: HelpKnowledgeSeeder.cs (67)
    - Help.AdminArticles (ArticlesAsync, PEMS.Web/Functions/Help/Help.cs)
        called by: screen/core/core.help-admin.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.Article (ArticleAsync, PEMS.Web/Functions/Help/HelpPages.cs)
        called by: module/core/help.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.ArticleOf (ArticleOfAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-admin.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Help.ArticleSetPublished (ArticleSetPublishedAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-admin.json (handler operation.invoke), screen/core/core.help-admin.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.Articles (ArticlesAsync, PEMS.Web/Functions/Help/Help.cs)
        called by: screen/core/core.help.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.Ask (AskAsync, PEMS.Web/Functions/Help/HelpPages.cs)
        called by: screen/core/core.help-article-view.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Help.Categories (CategoriesAsync, PEMS.Web/Functions/Help/Help.cs)
        called by: module/core/help.json (provider operation-options), screen/core/core.help.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.CategoryOptions (CategoryOptionsAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: no definition (dead? delete it)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.Context (ContextAsync, PEMS.Web/Functions/Help/HelpPages.cs)
        called by: module/core/help.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Help.DeleteArticle (DeleteArticleAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-admin.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.DeleteStandard (DeleteStandardAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-standards.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.DeleteVisual (DeleteVisualAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-visuals.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.History (HistoryAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-history.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.Related (RelatedAsync, PEMS.Web/Functions/Help/HelpPages.cs)
        called by: screen/core/core.help-article-view.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.SaveArticle (SaveArticleAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-admin.json (handler operation.invoke), screen/core/core.help-admin.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.SaveStandard (SaveStandardAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-standards.json (handler operation.invoke), screen/core/core.help-standards.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.SaveVisual (SaveVisualAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: module/core/help.json (handler operation.invoke), module/core/help.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.StandardMatrix (StandardMatrixAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-standards.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.StandardOf (StandardOfAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-standards.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Help.StandardSetPublished (StandardSetPublishedAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-standards.json (handler operation.invoke), screen/core/core.help-standards.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.VisualOf (VisualOfAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: module/core/help.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Help.VisualSetPublished (VisualSetPublishedAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-visuals.json (handler operation.invoke), screen/core/core.help-visuals.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Help.Visuals (VisualsAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: screen/core/core.help-visuals.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Help.WorkflowSourceOptions (WorkflowSourceOptionsAsync, PEMS.Web/Functions/Help/HelpPageService.cs)
        called by: module/core/help.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Imports

    module imports: 24 C# operations and 0 named functions/queries in PEMS.Web/Functions/Imports (6 files, 2224 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/imports.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    - DocImportPage.MdrBatch (MdrBatchAsync, PEMS.Web/Functions/Imports/DocImportPages.cs)
        called by: screen/core/core.mdr-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocImportPage.MdrBatches (MdrBatchesAsync, PEMS.Web/Functions/Imports/DocImportPages.cs)
        called by: screen/core/core.mdr-import.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocImportPage.MdrRows (MdrRowsAsync, PEMS.Web/Functions/Imports/DocImportPages.cs)
        called by: screen/core/core.mdr-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocImportPage.VdrBatch (VdrBatchAsync, PEMS.Web/Functions/Imports/DocImportPages.cs)
        called by: screen/core/core.vdr-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocImportPage.VdrBatches (VdrBatchesAsync, PEMS.Web/Functions/Imports/DocImportPages.cs)
        called by: screen/core/core.vdr-import.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DocImportPage.VdrRows (VdrRowsAsync, PEMS.Web/Functions/Imports/DocImportPages.cs)
        called by: screen/core/core.vdr-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ImportCenter.Entries (EntriesAsync, PEMS.Web/Functions/Imports/ImportCenter.cs)
        called by: screen/core/core.import-center.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ImportCenter.ImportEmployees (ImportEmployeesAsync, PEMS.Web/Functions/Imports/ImportCenter.cs)
        called by: screen/core/core.employees.json (handler operation.invoke)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - ImportCenter.ImportInstruments (ImportInstrumentsAsync, PEMS.Web/Functions/Imports/ImportCenter.cs)
        called by: module/core/assets.json (handler operation.invoke)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - ImportPreview.Commit (CommitAsync, PEMS.Web/Functions/Imports/ImportPreview.cs)
        called by: screen/core/core.import-preview.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ImportPreview.Errors (ErrorsAsync, PEMS.Web/Functions/Imports/ImportPreview.cs)
        called by: screen/core/core.import-preview.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ImportPreview.Rows (RowsAsync, PEMS.Web/Functions/Imports/ImportPreview.cs)
        called by: screen/core/core.import-preview.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ImportPreview.Summary (SummaryAsync, PEMS.Web/Functions/Imports/ImportPreview.cs)
        called by: screen/core/core.import-preview.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - ImportPreview.Validate (ValidateAsync, PEMS.Web/Functions/Imports/ImportPreview.cs)
        called by: screen/core/core.organization-import.json (handler operation.invoke), screen/core/core.strategy-import.json (handler operation.invoke), screen/core/core.strategy-import.json (handler operation.invoke)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - MdrImport.Commit (CommitMdrAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.mdr-import-review.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MdrImport.Discard (DiscardMdrAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.mdr-import-review.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MdrImport.FixLegacyStatuses (FixMdrLegacyStatusesAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.mdr-import.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MdrImport.RematchDisciplines (RematchMdrDisciplinesAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.mdr-import.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MdrImport.ToggleRow (ToggleMdrRowAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: module/core/imports.json (handler operation.invoke), screen/core/core.mdr-import-review.json (handler operation.invoke), screen/core/core.mdr-import-review.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MdrImport.Upload (UploadMdrAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.mdr-import.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - VdrImport.Commit (CommitVdrAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.vdr-import-review.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - VdrImport.Discard (DiscardVdrAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.vdr-import-review.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - VdrImport.ToggleRow (ToggleVdrRowAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: module/core/imports.json (handler operation.invoke), screen/core/core.vdr-import-review.json (handler operation.invoke), screen/core/core.vdr-import-review.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrImport.Upload (UploadVdrAsync, PEMS.Web/Functions/Imports/ImportReview.cs)
        called by: screen/core/core.vdr-import.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Indicators

    module indicators: 7 C# operations and 0 named functions/queries in PEMS.Web/Functions/Indicators (4 files, 623 lines). Each becomes a part of a definition; then delete it and its caller.
    definitions: 2 model(s) (indicators.indicator.json, indicators.value.json), 0 flow(s). Put each piece below into them.
    - Kpi.Breakdown (BreakdownAsync, PEMS.Web/Functions/Indicators/Kpi.cs)
        called by: screen/core/core.kpi-executive.json (provider operation), screen/core/core.kpi-executive.json (provider operation), screen/core/core.kpi-executive.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Kpi.Dashboard (DashboardAsync, PEMS.Web/Functions/Indicators/Kpi.cs)
        called by: screen/core/core.kpi.json (provider operation), screen/core/core.kpi.json (provider operation), screen/core/core.kpi.json (provider operation), screen/core/core.kpi.json (provider operation) ...
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - Kpi.Overview (OverviewAsync, PEMS.Web/Functions/Indicators/Kpi.cs)
        called by: screen/core/core.kpi-executive.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - Kpi.SaveTarget (SaveTargetAsync, PEMS.Web/Functions/Indicators/Kpi.cs)
        called by: screen/core/core.kpi-executive.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Kpi.TargetChoices (TargetChoicesAsync, PEMS.Web/Functions/Indicators/Kpi.cs)
        called by: screen/core/core.kpi-executive.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Kpi.Targets (TargetsAsync, PEMS.Web/Functions/Indicators/Kpi.cs)
        called by: screen/core/core.kpi-executive.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Kpi.Tiles (TilesAsync, PEMS.Web/Functions/Indicators/Kpi.cs)
        called by: screen/core/core.kpi-executive.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Maintenance

    module maintenance: 57 C# operations and 0 named functions/queries in PEMS.Web/Functions/Maintenance (15 files, 2817 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/maintenance.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other maintenance code outside PEMS.Web/Functions (38 files, 2073 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: CmmsOperationsDashboardDto.cs (52), CmmsReportDto.cs (20), MaintenanceBacklogItemDto.cs (24), MaintenanceCalendarDtos.cs (58), MaintenanceHistoryImportDtos.cs (75), MaintenanceIntelligenceDto.cs (154), MaintenancePlanListDto.cs (37), MaintenanceStrategyListDto.cs (48)
        PEMS.Application/Interfaces: ICmmsCalendarService.cs (20), ICmmsOperationsService.cs (17), ICmmsReportService.cs (9), IMaintenanceHistoryImportService.cs (26), IMaintenanceIntelligenceService.cs (14), IMaintenancePlanCommandService.cs (36), IMaintenancePlanService.cs (13), IMaintenanceStrategyService.cs (46)
        PEMS.Domain/Entities: MaintenanceActivity.cs (85), MaintenanceDocument.cs (14), MaintenanceGroup.cs (41), MaintenanceHistory.cs (42), MaintenanceHistoryImportBatch.cs (26), MaintenanceHistoryImportRow.cs (48), MaintenancePlan.cs (86), MaintenanceRole.cs (27) ...
        PEMS.Persistence/Seed: MaintenanceActivitySeeder.cs (220), MaintenanceGroupSeeder.cs (116), MaintenanceRoleSeeder.cs (65), MaintenanceStrategyTypeSeeder.cs (55), MaintenanceStrategyWorkflowSeeder.cs (23), MaintenanceTypeSeeder.cs (15)
        PEMS.Persistence/Servises: CmmsOperationsService.cs (164)
    - CmmsReadiness.ClassBacklog (ClassBacklogAsync, PEMS.Web/Functions/Maintenance/CmmsReadinessReads.cs)
        called by: screen/core/core.cmms-readiness.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CmmsReadiness.Equipment (EquipmentAsync, PEMS.Web/Functions/Maintenance/CmmsReadinessReads.cs)
        called by: screen/core/core.cmms-readiness-equipment.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CmmsReadiness.Totals (TotalsAsync, PEMS.Web/Functions/Maintenance/CmmsReadinessReads.cs)
        called by: screen/core/core.cmms-readiness.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - FailureMode.Create (CreateAsync, PEMS.Web/Functions/Maintenance/FailureModeCatalog.cs)
        called by: screen/core/core.failure-mode-catalog.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - FailureMode.Edit (EditAsync, PEMS.Web/Functions/Maintenance/FailureModeCatalog.cs)
        called by: screen/core/core.failure-mode-catalog.json (handler operation.invoke)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - FailureModePage.List (ListAsync, PEMS.Web/Functions/Maintenance/FailureModeCatalog.cs)
        called by: screen/core/core.failure-mode-catalog.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - FailureModePage.One (OneAsync, PEMS.Web/Functions/Maintenance/FailureModeCatalog.cs)
        called by: screen/core/core.failure-mode-catalog.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MaintenanceMasterData.AddEvaluationLimit (AddEvaluationLimitAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenanceMasterData.CreateEvaluationProfile (CreateEvaluationProfileAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenanceMasterData.CreateMaintenanceActivity (CreateMaintenanceActivityAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenanceMasterData.CreateSubGroup (CreateSubGroupAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenanceMasterData.MoveGroup (MoveGroupAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenanceMasterDataPage.Certifications (CertificationsAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceMasterDataPage.DisciplinesChoices (DisciplinesChoicesAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceMasterDataPage.FailureModes (FailureModesAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceMasterDataPage.Groups (GroupsAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceMasterDataPage.Qualifications (QualificationsAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceMasterDataPage.Skills (SkillsAsync, PEMS.Web/Functions/Maintenance/MaintenanceMasterData.cs)
        called by: screen/core/core.maintenance-master-data.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceStrategy.Activate (ActivateAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: screen/core/core.strategy-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MaintenanceStrategy.Assign (AssignAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: no definition (dead? delete it)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenanceStrategy.DecideOverride (DecideOverrideAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: module/core/maintenance.json (handler operation.invoke), screen/core/core.strategy-details.json (handler operation.invoke), screen/core/core.strategy-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MaintenanceStrategy.RequestOverride (RequestOverrideAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: screen/core/core.strategy-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MaintenanceStrategy.Retire (RetireAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: screen/core/core.strategy-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MaintenanceStrategy.Review (ReviewAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: module/core/maintenance.json (handler operation.invoke), screen/core/core.strategy-details.json (handler operation.invoke), screen/core/core.strategy-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MaintenanceStrategy.Submit (SubmitAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: screen/core/core.strategy-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MaintenanceStrategy.Unassign (UnassignAsync, PEMS.Web/Functions/Maintenance/MaintenanceStrategy.cs)
        called by: screen/core/core.strategy-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - StrategyForm.Areas (AreasAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: screen/core/core.strategy-bulk-assign.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyForm.Assign (AssignAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: module/core/maintenance.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StrategyForm.Candidates (CandidatesAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: screen/core/core.strategy-bulk-assign.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyForm.Causes (CausesAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: module/core/maintenance.json (provider operation), module/core/maintenance.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyForm.EquipmentTypes (EquipmentTypesAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: screen/core/core.strategy-bulk-assign.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyForm.Modes (ModesAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: module/core/maintenance.json (provider operation), module/core/maintenance.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyForm.One (OneAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: module/core/maintenance.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - StrategyForm.Plants (PlantsAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: screen/core/core.strategy-bulk-assign.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyForm.Save (SaveAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: module/core/maintenance.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StrategyForm.Strategies (StrategiesAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: module/core/maintenance.json (provider operation-options), screen/core/core.strategy-bulk-assign.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyForm.Units (UnitsAsync, PEMS.Web/Functions/Maintenance/StrategyForm.cs)
        called by: screen/core/core.strategy-bulk-assign.json (provider operation)
        fits (access): use the model's access: rights, permissions and rowAccess (roles, where with $user, $userDepartment, $userEmployee, everyone, exists) (example PEMS.Persistence/Definitions/System/model/core/correspondence.letter.json; guideline 10 section 2 (rowAccess); guideline 14 section 2 (access)). Missing an input? Extend PEMS.Web/Definitions/RecordRowAccess.cs generically: allowed
    - StrategyImport.AssignmentTemplate (AssignmentTemplateAsync, PEMS.Web/Functions/Maintenance/StrategyImport.cs)
        called by: screen/core/core.strategy-import.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyImport.ImportAssignments (ImportAssignmentsAsync, PEMS.Web/Functions/Maintenance/StrategyImport.cs)
        called by: no definition (dead? delete it)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - StrategyImport.ImportStrategies (ImportStrategiesAsync, PEMS.Web/Functions/Maintenance/StrategyImport.cs)
        called by: no definition (dead? delete it)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - StrategyImport.StrategyTemplate (StrategyTemplateAsync, PEMS.Web/Functions/Maintenance/StrategyImport.cs)
        called by: screen/core/core.strategy-import.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.Assignments (AssignmentsAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.CoverageByClass (CoverageByClassAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-coverage.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.CoverageByCriticality (CoverageByCriticalityAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-coverage.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.CoverageSummary (CoverageSummaryAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-coverage.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - StrategyPage.FailureModes (FailureModesAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: module/core/maintenance.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - StrategyPage.Head (HeadAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.History (HistoryAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.List (ListAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-list.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.Plans (PlansAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.TagAssignments (TagAssignmentsAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-tag.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StrategyPage.TagIdentity (TagIdentityAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-tag.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StrategyPage.TagPlans (TagPlansAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-tag.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StrategyPage.TagWorkOrders (TagWorkOrdersAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-tag.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StrategyPage.UncoveredCritical (UncoveredCriticalAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-coverage.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StrategyPage.UncoveredCsv (UncoveredCsvAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: module/core/maintenance.json (provider operation-file)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - StrategyPage.Versions (VersionsAsync, PEMS.Web/Functions/Maintenance/StrategyPages.cs)
        called by: screen/core/core.strategy-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Moc

    module moc: 14 C# operations and 0 named functions/queries in PEMS.Web/Functions/Moc (2 files, 323 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/moc.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other moc code outside PEMS.Web/Functions (3 files, 272 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/Interfaces: IMOCService.cs (49)
        PEMS.Domain/Entities: MOC.cs (83)
        PEMS.Persistence/Seed: MOCWorkflowSeeder.cs (140)
    - MOC.Approve (ApproveAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MOC.AssessRisk (AssessRiskAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MOC.Close (CloseAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MOC.MarkDocumentsUpdated (MarkDocumentsUpdatedAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MOC.MarkTrainingCompleted (MarkTrainingCompletedAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MOC.Raise (RaiseAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.mocs.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MOC.RecordImplementation (RecordImplementationAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MOC.Reject (RejectAsync, PEMS.Web/Functions/Moc/MOCService.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MocPage.Attachments (AttachmentsAsync, PEMS.Web/Functions/Moc/Moc.cs)
        called by: screen/core/core.moc-details.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - MocPage.Counts (CountsAsync, PEMS.Web/Functions/Moc/Moc.cs)
        called by: screen/core/core.mocs.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - MocPage.DisciplineChoices (DisciplineChoicesAsync, PEMS.Web/Functions/Moc/Moc.cs)
        called by: screen/core/core.mocs.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MocPage.Head (HeadAsync, PEMS.Web/Functions/Moc/Moc.cs)
        called by: screen/core/core.moc-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MocPage.List (ListAsync, PEMS.Web/Functions/Moc/Moc.cs)
        called by: screen/core/core.mocs.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MocPage.UploadAttachment (UploadAttachmentAsync, PEMS.Web/Functions/Moc/Moc.cs)
        called by: screen/core/core.moc-details.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Organization

    module organization: 51 C# operations and 0 named functions/queries in PEMS.Web/Functions/Organization (8 files, 1030 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/organization.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other organization code outside PEMS.Web/Functions (14 files, 2029 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: OrganizationStructureDtos.cs (78)
        PEMS.Application/Interfaces: IOrganizationStructureService.cs (67)
        PEMS.Application/Organization: IOrganizationImportPageService.cs (34), IOrganizationPageService.cs (66), OrganizationHierarchyContracts.cs (138), OrganizationModels.cs (61)
        PEMS.Domain/Common: OrganizationDomains.cs (18)
        PEMS.Persistence/Servises: OrganizationConsistencyService.cs (65), OrganizationHierarchyService.cs (383), OrganizationImportService.cs (339), OrganizationStructureService.cs (531), OrganizationValidationService.cs (130)
        PEMS.Web/Services: OrganizationImportPageService.cs (52), OrganizationPageService.cs (67)
    - Crew.Create (CreateAsync, PEMS.Web/Functions/Organization/Crew.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - CrewAdmin.AddMember (AddMemberAsync, PEMS.Web/Functions/Organization/Crew.cs)
        called by: screen/core/core.crews.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - CrewAdmin.CreateCrew (CreateCrewAsync, PEMS.Web/Functions/Organization/Crew.cs)
        called by: screen/core/core.crews.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - CrewAdmin.Crews (CrewsAsync, PEMS.Web/Functions/Organization/Crew.cs)
        called by: screen/core/core.crews.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CrewAdmin.Members (MembersAsync, PEMS.Web/Functions/Organization/Crew.cs)
        called by: screen/core/core.crews.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CrewAdmin.RemoveMember (RemoveMemberAsync, PEMS.Web/Functions/Organization/Crew.cs)
        called by: screen/core/core.crews.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Employee.AddCertification (AddCertificationAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Employee.AddQualification (AddQualificationAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Employee.AddSkill (AddSkillAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Employee.Certifications (CertificationsAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Employee.Create (CreateAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: module/core/organization.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Employee.Export (ExportAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employees.json (handler operation.invoke)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - Employee.LaborRates (LaborRatesAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - Employee.List (ListAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employees.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Employee.Profile (ProfileAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Employee.Qualifications (QualificationsAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Employee.RemoveCertification (RemoveCertificationAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Employee.RemoveQualification (RemoveQualificationAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Employee.RemoveSkill (RemoveSkillAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Employee.SetLaborRate (SetLaborRateAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - Employee.SetPosition (SetPositionAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Employee.Skills (SkillsAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Employee.TeamHistory (TeamHistoryAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Employee.ToggleActive (ToggleActiveAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employees.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Employee.VacantPositions (VacantPositionsAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: screen/core/core.employee-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Employee.ValidateEdit (ValidateEditAsync, PEMS.Web/Functions/Organization/Employee.cs)
        called by: module/core/organization.json (handler entity.update)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - Team.AddMember (AddMemberAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.AssignEmployee (AssignEmployeeAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.AssignmentHistory (AssignmentHistoryAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Team.ChartDisciplines (ChartDisciplinesAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: module/core/organization.json (provider operation-file)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - Team.CreatePosition (CreatePositionAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.CreateSubTeam (CreateSubTeamAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.CreateTeam (CreateTeamAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.teams.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.DeactivatePosition (DeactivatePositionAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Team.DeactivateTeamNode (DeactivateTeamNodeAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Team.List (ListAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.teams.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Team.Members (MembersAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Team.MembersOf (MembersOfAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: module/core/organization.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Team.MoveEmployee (MoveEmployeeAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.MoveMember (MoveMemberAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.MovePosition (MovePositionAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.MoveTeamNode (MoveTeamNodeAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.OrganizationTree (OrganizationTreeAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: module/core/organization.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Team.Positions (PositionsAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Team.Profile (ProfileAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Team.RemoveAssignment (RemoveAssignmentAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Team.RemoveMember (RemoveMemberAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Team.SubNodes (SubNodesAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Team.TeamNodeDetails (TeamNodeDetailsAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: no definition (dead? delete it)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Team.UpdatePosition (UpdatePositionAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Team.VacantPositions (VacantPositionsAsync, PEMS.Web/Functions/Organization/Team.cs)
        called by: screen/core/core.team-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## PartCatalogue

    module partcatalogue: 69 C# operations and 0 named functions/queries in PEMS.Web/Functions/Partcatalogue (9 files, 2856 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/partcatalogue.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other partcatalogue code outside PEMS.Web/Functions (22 files, 3426 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: PartCatalogueDtos.cs (347), PartCatalogueReportDtos.cs (221)
        PEMS.Application/Interfaces: IPartCatalogueDuplicateService.cs (21), IPartCatalogueServices.cs (234), IPartCatalogueSettingsService.cs (26)
        PEMS.Application/PartCatalogue: PartCatalogueRoutingPlanner.cs (142), PartCatalogueRules.cs (201), PartCatalogueValidator.cs (132), TechnicalClassMatcher.cs (170)
        PEMS.Domain/Entities/PartCatalogue: PartCatalogueReference.cs (150), PartCatalogueRequest.cs (280), PartCatalogueSettings.cs (38), PartCatalogueWorkflow.cs (94)
        PEMS.Persistence/Seed: PartCatalogueSeeder.cs (187), PartCatalogueWorkflowSeeder.cs (122)
        PEMS.Persistence/Servises: PartCatalogueAdminService.cs (528), PartCatalogueRequestScope.cs (47)
        PEMS.Persistence/Workflow: PartCatalogueWorkflow.cs (122)
        PEMS.Web/Areas/Warehouse/Models: PartCatalogueReportViewModels.cs (60), PartCatalogueViewModels.cs (25)
        PEMS.Web/Helpers: PartCataloguePrintExport.cs (82), PartCatalogueReportExport.cs (197)
    - PartCatalogueAdmin.AddApprover (AddApproverAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PartCatalogueAdmin.AddCommodityResponsible (AddCommodityResponsibleAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PartCatalogueAdmin.Approvers (ApproversAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PartCatalogueAdmin.CommodityGroups (CommodityGroupsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueAdmin.CommodityResponsibles (CommodityResponsiblesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueAdmin.Counts (CountsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - PartCatalogueAdmin.Employees (EmployeesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueAdmin.Findings (FindingsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueAdmin.Import (ImportAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (handler operation.invoke)
        fits (import): use the staged import of the engine (core.staged-import-batch and core.staged-import-row): target model and column map as data, the generic steps of StagedImportActions (example PEMS.Persistence/Definitions/System/model/core/core.staged-import-batch.json; guideline 14 section 2 (import); guideline 10 section 0.2a rule 3). Missing an input? Extend PEMS.Web/Definitions/StagedImportActions.cs generically: allowed
    - PartCatalogueAdmin.Preview (PreviewAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueAdmin.PreviewLines (PreviewLinesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin-diagnose.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PartCatalogueAdmin.RemoveCommodityResponsible (RemoveCommodityResponsibleAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PartCatalogueAdmin.Responsibilities (ResponsibilitiesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: module/core/part-catalogue.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueAdmin.SaveResponsibility (SaveResponsibilityAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PartCatalogueAdmin.SaveSettings (SaveSettingsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PartCatalogueAdmin.SectionGroups (SectionGroupsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueAdmin.Settings (SettingsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueAdmin.WorkflowStages (WorkflowStagesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueAdmin.cs)
        called by: screen/core/core.pc-admin.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PartCatalogueDedup.DuplicateCandidates (DuplicateCandidatesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - PartCatalogueDedup.DuplicateLines (DuplicateLinesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PartCatalogueDedup.ExistingParts (ExistingPartsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.CheckManufacturer (CheckManufacturerAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - PartCatalogueLookup.ClassSuggestions (ClassSuggestionsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueLookup.Equipment (EquipmentAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.Group1 (Group1Async, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.Group2 (Group2Async, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.ManufacturerMatches (ManufacturerMatchesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueLookup.Manufacturers (ManufacturersAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.ResolveTechnicalClass (ResolveTechnicalClassAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.Suppliers (SuppliersAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.TechnicalClass (TechnicalClassAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueLookup.TechnicalClasses (TechnicalClassesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueReport.Activity (ReportActivityAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.ByStatus (ReportByStatusAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PartCatalogueReport.ByStep (ReportByStepAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - PartCatalogueReport.Employees (ReportEmployeesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.Equipment (ReportEquipmentAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.Export (ReportExportAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.Months (ReportMonthsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.OpenAge (ReportOpenAgeAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.Parts (ReportPartsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.People (ReportPeopleAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - PartCatalogueReport.Summary (ReportSummaryAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogue.cs)
        called by: screen/core/core.pc-report.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - PartCatalogueRequest.AddNote (AddNoteAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PartCatalogueRequest.Approvals (ApprovalsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PartCatalogueRequest.Attachment (AttachmentAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueRequest.Attachments (AttachmentsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PartCatalogueRequest.Attributes (AttributesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueRequest.Equipment (EquipmentAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueRequest.Execute (ExecuteAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PartCatalogueRequest.ExportXlsx (ExportXlsxAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: module/core/part-catalogue.json (provider operation-file)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - PartCatalogueRequest.Head (HeadAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueRequest.List (ListAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-requests.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueRequest.NewDraft (NewDraftAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-requests.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PartCatalogueRequest.Notes (NotesAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PartCatalogueRequest.PrintRecord (PrintRecordAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: module/core/part-catalogue.json (provider pdf)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - PartCatalogueRequest.RetryRouting (RetryRoutingAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PartCatalogueRequest.Steps (StepsAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-request-details.json (provider operation)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - PartCatalogueRequest.Summary (SummaryAsync, PEMS.Web/Functions/Partcatalogue/PartCatalogueRequest.cs)
        called by: screen/core/core.pc-requests.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - PcForm.AddEquipment (AddEquipmentAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: screen/core/core.pc-request-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PcForm.GenerateNumber (GenerateNumberAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: screen/core/core.pc-request-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PcForm.Group1 (Group1Async, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: module/core/part-catalogue.json (provider operation), module/core/part-catalogue.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PcForm.Group2 (Group2Async, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: module/core/part-catalogue.json (provider operation), module/core/part-catalogue.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PcForm.LoadPart (LoadPartAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: screen/core/core.pc-request-details.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PcForm.One (OneAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: module/core/part-catalogue.json (call)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PcForm.RemoveAttachment (RemoveAttachmentAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: module/core/part-catalogue.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - PcForm.RemoveEquipment (RemoveEquipmentAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: module/core/part-catalogue.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PcForm.Save (SaveAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: module/core/part-catalogue.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PcForm.UploadAttachment (UploadAttachmentAsync, PEMS.Web/Functions/Partcatalogue/PcForm.cs)
        called by: screen/core/core.pc-request-details.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Permits

    module permits: 33 C# operations and 0 named functions/queries in PEMS.Web/Functions/Permits (10 files, 1936 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/permits.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other permits code outside PEMS.Web/Functions (21 files, 867 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: GasTestDto.cs (48), PermitDto.cs (61), SimopsDto.cs (59)
        PEMS.Application/Interfaces: IGasTestService.cs (17), IPermitAuthorityService.cs (28), IPermitService.cs (64), ISimopsService.cs (16)
        PEMS.Domain/Entities: GasTest.cs (51), GasTestStatusHistory.cs (23), GasTestValidityRule.cs (21), Permit.cs (69), PermitApprovalAuditRecord.cs (43), PermitApprovalCompetencyRequirement.cs (29), PermitExecutionRequirement.cs (23), PermitStatusHistory.cs (23) ...
        PEMS.Persistence/Seed: GasTestSeeder.cs (38), PermitApprovalWorkflowSeeder.cs (127), SimopsSeeder.cs (29)
    - ExecutionGate.EmergencyOverride (EmergencyOverrideAsync, PEMS.Web/Functions/Permits/PermitSafety.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ExecutionGate.StartWork (StartWorkAsync, PEMS.Web/Functions/Permits/PermitSafety.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - GasTest.Create (CreateGasTestAsync, PEMS.Web/Functions/Permits/PermitSafety.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - GasTest.Invalidate (InvalidateAsync, PEMS.Web/Functions/Permits/GasTestService.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Isolation.AdvanceStatus (AdvanceStatusAsync, PEMS.Web/Functions/Permits/ExecutionGateService.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke), screen/core/core.permit-details.json (handler operation.invoke), screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Isolation.Create (CreateAsync, PEMS.Web/Functions/Permits/GasTestService.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Isolation.Verify (VerifyIsolationAsync, PEMS.Web/Functions/Permits/PermitSafety.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Permit.AdvanceStatus (AdvanceStatusAsync, PEMS.Web/Functions/Permits/ExecutionGateService.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke), screen/core/core.permit-details.json (handler operation.invoke), screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Permit.ReturnForRework (ReturnForReworkAsync, PEMS.Web/Functions/Permits/PermitService.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Permit.SubmitForApproval (SubmitForApprovalAsync, PEMS.Web/Functions/Permits/PermitService.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PermitDetails.Approval (ApprovalAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PermitDetails.ApprovalHistory (ApprovalHistoryAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.CandidateWorkOrders (CandidateWorkOrdersAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.GasTests (GasTestsAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.GateChecks (GateChecksAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - PermitDetails.GateDecisions (GateDecisionsAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.Handovers (HandoversAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.Head (HeadAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.Isolation (IsolationAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.SimopsCandidates (SimopsCandidatesAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitDetails.SimopsConflicts (SimopsConflictsAsync, PEMS.Web/Functions/Permits/PermitDetails.cs)
        called by: screen/core/core.permit-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitPage.AdvanceStatus (AdvanceStatusAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PermitPage.Close (CloseAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PermitPage.Create (CreateAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permits.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PermitPage.List (PermitsAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permits.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitPage.LocationChoices (LocationChoicesAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permits.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitPage.ReceiverChoices (ReceiverChoicesAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permits.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PermitPage.RespondApproval (RespondApprovalAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PermitPage.TypeChoices (TypeChoicesAsync, PEMS.Web/Functions/Permits/Permit.cs)
        called by: screen/core/core.permits.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Simops.AcceptRisk (AcceptSimopsRiskAsync, PEMS.Web/Functions/Permits/PermitSafety.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Simops.Confirm (ConfirmSimopsAsync, PEMS.Web/Functions/Permits/PermitSafety.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Simops.Create (CreateAsync, PEMS.Web/Functions/Permits/GasTestService.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Simops.Resolve (ResolveSimopsAsync, PEMS.Web/Functions/Permits/PermitSafety.cs)
        called by: screen/core/core.permit-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Production

    module production: 37 C# operations and 0 named functions/queries in PEMS.Web/Functions/Production (5 files, 1658 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/production.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other production code outside PEMS.Web/Functions (22 files, 1273 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: ProductionDtos.cs (190)
        PEMS.Application/Interfaces: IProductionDowntimeService.cs (19), IProductionOrderService.cs (51), IProductionPlanningService.cs (73), IProductionRecipeService.cs (72), IProductionRunService.cs (98), IProductionTargetService.cs (18)
        PEMS.Domain/Entities: ProductionBatch.cs (64), ProductionDowntimeEvent.cs (44), ProductionEvent.cs (30), ProductionInput.cs (43), ProductionLoss.cs (30), ProductionOrder.cs (62), ProductionOutput.cs (40), ProductionProduct.cs (20) ...
        PEMS.Persistence/Servises: ProductionDowntimeService.cs (116), ProductionTargetService.cs (129)
    - Production.BatchHead (BatchHeadAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-batch-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.Oee (OeeAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-oee.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.OrderHead (OrderHeadAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.OrderRuns (OrderRunsAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.OrderShortageCheck (OrderShortageCheckAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-order-details.json (provider operation)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - Production.Orders (OrdersAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-orders.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.RunHead (RunHeadAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-run-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.RunVariance (RunVarianceAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-run-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.Schedule (ScheduleAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-schedule.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Production.Summary (SummaryAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-dashboard.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - Production.WorkCenterLoad (WorkCenterLoadAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-schedule.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ProductionOrder.Cancel (CancelAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionOrder.Close (CloseAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionOrder.Complete (CompleteAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionOrder.Create (CreateAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: module/core/production.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - ProductionOrder.Hold (HoldAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionOrder.Plan (PlanAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ProductionOrder.Release (ReleaseAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionOrder.Resume (ResumeAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ProductionRecipe.ValidateCreate (ValidateRecipeCreateAsync, PEMS.Web/Functions/Production/ProductionReads.cs)
        called by: screen/core/core.production-recipes.json (handler entity.create)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - ProductionRun.BlockBatch (BlockBatchAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-batch-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.Cancel (CancelAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.Complete (CompleteAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.Create (CreateAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - ProductionRun.Hold (HoldAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.Pause (PauseAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ProductionRun.PostInputToInventory (PostInputToInventoryAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - ProductionRun.PostOutputToInventory (PostOutputToInventoryAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - ProductionRun.RecordInput (RecordInputAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - ProductionRun.RecordLoss (RecordLossAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ProductionRun.RecordOutput (RecordOutputAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ProductionRun.RejectBatch (RejectBatchAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-batch-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.ReleaseBatch (ReleaseBatchAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-batch-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.Resume (ResumeAsync, PEMS.Web/Functions/Production/ProductionOrderService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ProductionRun.Start (StartAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-run-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.SubmitBatchForQc (SubmitBatchForQcAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-batch-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ProductionRun.UnblockBatch (UnblockBatchAsync, PEMS.Web/Functions/Production/ProductionRunService.cs)
        called by: screen/core/core.production-batch-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Quality

    module quality: 0 C# operations and 25 named functions/queries in PEMS.Web/Functions/Quality (2 files, 480 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/quality.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other quality code outside PEMS.Web/Functions (10 files, 326 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: InspectionDto.cs (32)
        PEMS.Application/Interfaces: IInspectionService.cs (26), QcOption.cs (4)
        PEMS.Domain/Entities: ITPLineItem.cs (50), InspectionChecklist.cs (31), InspectionRecord.cs (65), InspectionTestPlan.cs (57), QCDiscipline.cs (23)
        PEMS.Persistence/Seed: NcrApprovalWorkflowSeeder.cs (23), QCDisciplineSeeder.cs (15)
    - named quality.qc-contract-options (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: module/core/quality.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-equipment-options (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: module/core/quality.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-itp (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-itp-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-itp-add-line-item (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-itp-details.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named quality.qc-itp-approve (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-itp-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named quality.qc-itp-create (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: module/core/quality.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named quality.qc-itp-line-items (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-itp-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-itp-notify-hold-point (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-itp-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named quality.qc-itp-perform-inspection (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-itp-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named quality.qc-itps (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-itps.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-kpi (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-kpi.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-kpi-by-discipline (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-kpi.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-kpi-by-month (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-kpi.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-kpi-by-severity (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-kpi.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-ncr (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-ncr-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-ncr-approve (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-ncr-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named quality.qc-ncr-close (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-ncr-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named quality.qc-ncr-create (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: module/core/quality.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named quality.qc-ncr-disposition (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-ncr-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named quality.qc-ncrs (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc-ncrs.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-package-options (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: module/core/quality.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-project-options (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: module/core/quality.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-recent-itps (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-recent-ncrs (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named quality.qc-summary (PEMS.Web/Functions/Quality/QualityFunctions.cs)
        called by: screen/core/core.qc.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Reliability

    Traceback (most recent call last):
      File "C:\titan-wt\wt-lock2\tools\module-guard\plan_check.py", line 325, in <module>
        sys.exit(main())
                 ^^^^^^
      File "C:\titan-wt\wt-lock2\tools\module-guard\plan_check.py", line 304, in main
        print("\n".join(module_report(root, module, patterns)))
                        ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\titan-wt\wt-lock2\tools\module-guard\plan_check.py", line 131, in module_report
        if re.search(rf"\binterface\s+{c}\b", text):
           ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\__init__.py", line 176, in search
        return _compile(pattern, flags).search(string)
               ^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\__init__.py", line 294, in _compile
        p = _compiler.compile(pattern, flags)
            ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\_compiler.py", line 743, in compile
        p = _parser.parse(p, flags)
            ^^^^^^^^^^^^^^^^^^^^^^^
      File "C:\Python311\Lib\re\_parser.py", line 985, in parse
        raise source.error("unbalanced parenthesis")
    re.error: unbalanced parenthesis at position 29

## Supply

    module supply: 67 C# operations and 39 named functions/queries in PEMS.Web/Functions/Supply (24 files, 5240 lines). Each becomes a part of a definition; then delete it and its caller.
    definitions: 18 model(s) (supply.annual-plan.json, supply.audit-finding.json, supply.award.json, supply.blocked-supplier.json, supply.code.json, supply.deal-level.json ...), 6 flow(s). Put each piece below into them.
    other supply code outside PEMS.Web/Functions (18 files, 998 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: ProcurementPackageDtos.cs (54), ProcurementReportDto.cs (51), PurchaseOrderDto.cs (17)
        PEMS.Application/Interfaces: IPreProcurementService.cs (88), IProcurementReportService.cs (15), IPurchaseOrderApprovalService.cs (125), IPurchaseOrderReceivingService.cs (106), IPurchaseOrderService.cs (27), PurchaseOrderReceivingRow.cs (13)
        PEMS.Domain/Entities: ProcurementApproval.cs (24), ProcurementCommunication.cs (66), ProcurementCommunicationResponse.cs (27), ProcurementDemand.cs (78), ProcurementPackage.cs (55), PurchaseOrder.cs (149)
        PEMS.Persistence/Seed: PreProcurementWorkflowSeeder.cs (25), ProcurementReadViewSeeder.cs (55), PurchaseOrderApprovalWorkflowSeeder.cs (23)
    - Contract.Approve (ApproveAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.ApproveRevision (ApproveRevisionAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.Complete (CompleteAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.MarkEffective (MarkEffectiveAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.RecordDisciplineReview (RecordDisciplineReviewAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.Reject (RejectAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.RequestRevision (RequestRevisionAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Contract.Sign (SignAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.SubmitForReview (SubmitForReviewAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Contract.Terminate (TerminateAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ContractApprovalRule.Validate (ValidateRuleAsync, PEMS.Web/Functions/Supply/ContractApprovalAuthorityRuleService.cs)
        called by: screen/core/core.contract-approval-authority.json (handler entity.create), screen/core/core.contract-approval-authority.json (handler entity.update)
        fits (rules): use the model's rules: validation (when, message, field), unique combinations, deny, counts; thresholds in a settings model the customer edits (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.action.json; guideline 10 section 2 (save rules); guideline 14 section 2 (rules)). Missing an input? Extend PEMS.Web/Definitions/RecordRules.cs generically: allowed
    - ContractPage.AddDocument (AddDocumentAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - ContractPage.Create (CreateAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contracts.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - ContractPage.Documents (DocumentsAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: no definition (dead? delete it)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - ContractPage.Head (HeadAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ContractPage.IssueNtp (IssueNtpAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ContractPage.Itps (ItpsAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ContractPage.Kickoffs (KickoffsAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ContractPage.List (ContractsAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contracts.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ContractPage.Ntps (NtpsAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ContractPage.Reviews (ReviewsAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ContractPage.Revisions (RevisionsAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ContractPage.ScheduleKickoff (ScheduleKickoffAsync, PEMS.Web/Functions/Supply/ContractPages.cs)
        called by: screen/core/core.contract-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Irn.DecideRejection (DecideRejectionAsync, PEMS.Web/Functions/Supply/PurchaseOrderReceivingService.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Irn.ResolveHold (ResolveHoldAsync, PEMS.Web/Functions/Supply/PurchaseOrderReceivingService.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MaterialRequisition.AddQuotation (AddQuotationAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaterialRequisition.AllQuotations (AllQuotationsAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-quotations.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaterialRequisition.ChangeStatus (ChangeStatusAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MaterialRequisition.Create (CreateAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.material-requisitions.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaterialRequisition.Detail (DetailAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaterialRequisition.Items (ItemsAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaterialRequisition.Letters (LettersAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaterialRequisition.List (ListAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.material-requisitions.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaterialRequisition.PartLookup (PartLookupAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.material-requisitions.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaterialRequisition.Quotations (QuotationsAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaterialRequisition.UpdateQuotationEvaluation (UpdateQuotationEvaluationAsync, PEMS.Web/Functions/Supply/MaterialRequisition.cs)
        called by: screen/core/core.mr-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PoAuthority.ApproverRoles (GetApproverRolesAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: screen/core/core.po-authority.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PoAuthority.Rules (GetRulesAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: no definition (dead? delete it)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PoAuthority.Save (SaveRuleAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: screen/core/core.po-authority.json (handler operation.invoke), screen/core/core.po-authority.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PreProcurement.Accept (AcceptAsync, PEMS.Web/Functions/Supply/PreProcurementService.cs)
        called by: screen/core/core.pre-procurement.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PreProcurement.Convert (ConvertToRequisitionAsync, PEMS.Web/Functions/Supply/PreProcurementService.cs)
        called by: screen/core/core.pre-procurement.json (handler operation.invoke), screen/core/core.pre-procurement.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PreProcurement.Detail (DetailAsync, PEMS.Web/Functions/Supply/PreProcurementQueue.cs)
        called by: screen/core/core.pre-procurement.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PreProcurement.Disciplines (DisciplinesAsync, PEMS.Web/Functions/Supply/PreProcurementQueue.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PreProcurement.Dismiss (DismissAsync, PEMS.Web/Functions/Supply/PreProcurementService.cs)
        called by: screen/core/core.pre-procurement.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PreProcurement.DraftRequisitions (DraftRequisitionsAsync, PEMS.Web/Functions/Supply/PreProcurementQueue.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PreProcurement.Projects (ProjectsAsync, PEMS.Web/Functions/Supply/PreProcurementQueue.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PreProcurement.Queue (QueueAsync, PEMS.Web/Functions/Supply/PreProcurementQueue.cs)
        called by: screen/core/core.pre-procurement.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PreProcurement.SendRecommendation (SendRecommendationAsync, PEMS.Web/Functions/Supply/PreProcurementService.cs)
        called by: screen/core/core.replenishment.json (handler operation.invoke)
        fits (notify): use a flow effect { kind: notify, roles, text } or a flow timer (afterHours, notify); the model's reminders section for dates (example PEMS.Web/Definitions/ModelWorkflowRuntime.cs; guideline 14 sections 2 (reminders) and 3 (timers, effects)). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PurchaseOrder.AddLinesFromRequisition (AddLinesFromRequisitionAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PurchaseOrder.Approve (ApproveAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PurchaseOrder.Contracts (ContractsAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: screen/core/core.purchase-orders.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PurchaseOrder.Create (CreateAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: screen/core/core.purchase-orders.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PurchaseOrder.CreateFromRequisition (CreateFromRequisitionAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: screen/core/core.mr-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PurchaseOrder.Detail (DetailAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: screen/core/core.purchase-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PurchaseOrder.Issue (IssueAsync, PEMS.Web/Functions/Supply/PurchaseOrderService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PurchaseOrder.Lines (LinesAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: screen/core/core.purchase-order-details.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PurchaseOrder.List (ListAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: screen/core/core.purchase-orders.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PurchaseOrder.Projects (ProjectsAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PurchaseOrder.Receiving (ReceivingAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: screen/core/core.purchase-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PurchaseOrder.Reject (RejectAsync, PEMS.Web/Functions/Supply/ContractWorkflowService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PurchaseOrder.ReleaseInspection (ReleaseInspectionAsync, PEMS.Web/Functions/Supply/PurchaseOrderReceivingService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PurchaseOrder.RemoveLine (RemoveLineAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PurchaseOrder.Requisitions (RequisitionsAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: module/core/supply.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - PurchaseOrder.Route (RouteAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - PurchaseOrder.Submit (SubmitAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - PurchaseOrder.UpdateLine (UpdateLineAsync, PEMS.Web/Functions/Supply/PurchaseOrderApprovalService.cs)
        called by: screen/core/core.purchase-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - PurchaseOrder.Vendors (VendorsAsync, PEMS.Web/Functions/Supply/PurchaseOrders.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - named supply.check-po-approver-authority (PEMS.Web/Functions/Supply/PurchaseOrderAuthority.cs)
        called by: no definition (dead? delete it)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.procurement-package (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.procurement-package-add-approval (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.procurement-package-add-communication (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named supply.procurement-package-advance-stage (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.procurement-package-closeout (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.procurement-package-communication-status (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.procurement-package-communications (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.procurement-package-create (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-packages.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named supply.procurement-package-link-mr (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named supply.procurement-package-mrs (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.procurement-package-quotations (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.procurement-package-respond (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.procurement-package-stages (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.procurement-package-tenders (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.procurement-package-unlinked-mrs (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-package-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.procurement-packages (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.procurement-packages.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.tender (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (query), screen/core/core.tender-details.json (query), screen/core/core.tender-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.tender-approve-negotiation (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-bids (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.tender-clarifications (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.tender-close-bidding (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-create (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: module/core/supply.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named supply.tender-create-contract (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named supply.tender-invitation-log (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.tender-invite-vendor (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-open-for-bidding (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-pending-negotiation (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.tender-raise-clarification (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named supply.tender-record-evaluation (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-request-negotiation (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-respond-clarification (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-select-winner (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.tender-send-invitations (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (notify): use a flow effect { kind: notify, roles, text } or a flow timer (afterHours, notify); the model's reminders section for dates (example PEMS.Web/Definitions/ModelWorkflowRuntime.cs; guideline 14 sections 2 (reminders) and 3 (timers, effects)). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tender-submit-bid (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tender-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.tenders (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.tenders.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.vendor-qualification-history (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.vendor-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named supply.vendor-recalculate-risk (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.vendor-details.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - named supply.vendor-set-qualification (PEMS.Web/Functions/Supply/SupplyFunctions.cs)
        called by: screen/core/core.vendor-details.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Tasks

    module tasks: 61 C# operations and 5 named functions/queries in PEMS.Web/Functions/Tasks (6 files, 2028 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/tasks.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other tasks code outside PEMS.Web/Functions (7 files, 770 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: TaskManagerDtos.cs (312)
        PEMS.Application/Interfaces: ITaskManagerService.cs (72), TaskManagerPagesRows.cs (31), TaskManagerRows.cs (8)
        PEMS.Domain/Entities/TaskManager: WorkSpace.cs (182)
        PEMS.Persistence/Servises/TaskManager: TaskAccess.cs (108)
        PEMS.Web/Helpers: TaskManagerUi.cs (57)
    - TaskManager.AddLink (AddLinkAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.AddMember (AddMemberAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-admin-space.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.AddStatus (AddStatusAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-admin-space.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManager.AddType (AddTypeAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-admin-space.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.Archive (ArchiveAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManager.Assign (AssignAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.Bulk (BulkAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: module/core/tasks.json (handler operation.invoke), screen/core/core.task-all-work.json (handler operation.invoke), screen/core/core.task-all-work.json (handler operation.invoke), screen/core/core.task-all-work.json (handler operation.invoke) ...
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.Comment (CommentAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - TaskManager.CompleteSprint (CompleteSprintAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-backlog.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManager.CreateItem (CreateItemAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: module/core/tasks.json (handler operation.invoke), screen/core/core.task-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.CreateSprint (CreateSprintAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-backlog.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.DeleteComment (DeleteCommentAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.EditStatus (EditStatusAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-admin-space.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManager.Rank (RankAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: module/core/tasks.json (handler operation.invoke), screen/core/core.task-backlog.json (handler operation.invoke), screen/core/core.task-backlog.json (handler operation.invoke)
        fits (rank): use the rank handlers of the record engine (rank.up, rank.down, rank.reorder, rank.set-scope) over a rank field of the model (example PEMS.Web/Definitions/RecordRanks.cs; guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordRanks.cs generically: allowed
    - TaskManager.RemoveLink (RemoveLinkAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.Reorder (ReorderAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: module/core/tasks.json (handler operation.invoke)
        fits (rank): use the rank handlers of the record engine (rank.up, rank.down, rank.reorder, rank.set-scope) over a rank field of the model (example PEMS.Web/Definitions/RecordRanks.cs; guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordRanks.cs generically: allowed
    - TaskManager.SaveSpace (SaveSpaceAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-admin-space.json (handler operation.invoke), screen/core/core.task-admin.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.SetMember (SetMemberAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-admin-space.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.SetSprint (SetSprintAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-backlog.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.SetTransition (SetTransitionAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: module/core/tasks.json (handler operation.invoke), screen/core/core.task-admin-space.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManager.SetTypeActive (SetTypeActiveAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-admin-space.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.StartSprint (StartSprintAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-backlog.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManager.Transition (TransitionAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: module/core/tasks.json (handler operation.invoke), screen/core/core.task-board.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManager.UpdateItem (UpdateItemAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.UpdateSprint (UpdateSprintAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-backlog.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - TaskManager.Watch (WatchAsync, PEMS.Web/Functions/Tasks/TaskManager.cs)
        called by: screen/core/core.task-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - TaskManagerPage.AdminMembers (AdminMembersAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-admin-space.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AdminSpaceHead (AdminSpaceHeadAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-admin-space.json (call), screen/core/core.task-admin-space.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AdminSpaces (AdminSpacesAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-admin.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AdminStatuses (AdminStatusesAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-admin-space.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManagerPage.AdminTransitions (AdminTransitionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-admin-space.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - TaskManagerPage.AdminTypes (AdminTypesAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-admin-space.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AllWork (AllWorkAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-all-work.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AllWorkAssigneeOptions (AllWorkAssigneeOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-all-work.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AllWorkTypeOptions (AllWorkTypeOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-all-work.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AssigneeOptions (AssigneeOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.AssigneeOptionsByKey (AssigneeOptionsByKeyAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.BacklogHead (BacklogHeadAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-backlog.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.BacklogItems (BacklogItemsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-backlog.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.BacklogSprints (BacklogSprintsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-backlog.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.BoardCards (BoardCardsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-board.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - TaskManagerPage.BoardGroups (BoardGroupsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-board.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - TaskManagerPage.BoardHead (BoardHeadAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-board.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.DepartmentOptions (DepartmentOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.FutureSprintOptions (FutureSprintOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-backlog.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.Head (HeadAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-manager.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.NewMemberOptions (NewMemberOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-admin-space.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.SpaceOptions (SpaceOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-all-work.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.Spaces (SpacesAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-manager.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.SprintOptions (SprintOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.SprintOptionsByKey (SprintOptionsByKeyAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.StatusOptionsByKey (StatusOptionsByKeyAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskAssigneeOptions (TaskAssigneeOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskComments (TaskCommentsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskHead (TaskHeadAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskHistory (TaskHistoryAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskLinks (TaskLinksAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskSubtasks (TaskSubtasksAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskTransitionOptions (TaskTransitionOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TaskTypeOptions (TaskTypeOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: screen/core/core.task-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - TaskManagerPage.TypeOptions (TypeOptionsAsync, PEMS.Web/Functions/Tasks/TaskManagerPages.cs)
        called by: module/core/tasks.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named tasks.action-items (PEMS.Web/Functions/Tasks/TaskItems.cs)
        called by: screen/core/core.task-actions.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named tasks.assignee-options (PEMS.Web/Functions/Tasks/TaskItems.cs)
        called by: screen/core/core.task-actions.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named tasks.create-task (PEMS.Web/Functions/Tasks/TaskItems.cs)
        called by: screen/core/core.task-actions.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named tasks.follow-up (PEMS.Web/Functions/Tasks/TaskItems.cs)
        called by: screen/core/core.task-followup.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named tasks.update-task-status (PEMS.Web/Functions/Tasks/TaskItems.cs)
        called by: module/core/tasks.json (function)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Vdr

    module vdr: 22 C# operations and 0 named functions/queries in PEMS.Web/Functions/Vdr (4 files, 991 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/vdr.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other vdr code outside PEMS.Web/Functions (20 files, 1126 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: VDRCommentDto.cs (38), VDRDtos.cs (103), VDRImportDtos.cs (70), VDRListItemDto.cs (22), VDRReportDto.cs (19)
        PEMS.Application/Interfaces: IVDRImportService.cs (21), IVDRReportService.cs (12), IVDRService.cs (45), IVdrDocumentNumberingService.cs (19), IVdrWorkflowService.cs (59), VdrDetailsRows.cs (17)
        PEMS.Domain/Entities: VDRImportBatch.cs (40), VDRImportRow.cs (38), VDRItem.cs (80), VDRSubmission.cs (97)
        PEMS.Persistence/Seed: VdrWorkflowSeeder.cs (155)
        PEMS.Persistence/Servises: VdrDocumentNumberingService.cs (147)
        PEMS.Web/Helpers: VdrFiles.cs (46), VdrListExport.cs (43), VdrUi.cs (55)
    - VdrDetail.AddPin (AddPinAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - VdrDetail.Comments (CommentsAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrDetail.Files (FilesAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - VdrDetail.Head (HeadAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrDetail.History (HistoryAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrDetail.Letters (LettersAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrDetail.Pins (PinsAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrDetail.Preview (PreviewAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - VdrDetail.Review (ReviewAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - VdrDetail.Stages (StagesAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - VdrDetail.SubmissionOptions (SubmissionOptionsAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrDetail.Submissions (SubmissionsAsync, PEMS.Web/Functions/Vdr/VdrDetails.cs)
        called by: screen/core/core.vdr.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrItem.Create (CreateAsync, PEMS.Web/Functions/Vdr/Vdr.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - VdrItem.Deactivate (DeactivateAsync, PEMS.Web/Functions/Vdr/Vdr.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - VdrItem.Hold (HoldAsync, PEMS.Web/Functions/Vdr/Vdr.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - VdrItem.ReleaseHold (ReleaseHoldAsync, PEMS.Web/Functions/Vdr/Vdr.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - VdrItem.SetCommentAction (SetCommentActionAsync, PEMS.Web/Functions/Vdr/Vdr.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - VdrItem.UpdateDetails (UpdateDetailsAsync, PEMS.Web/Functions/Vdr/Vdr.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - VdrWorkflow.DisciplineRespond (DisciplineRespondAsync, PEMS.Web/Functions/Vdr/VDRService.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - VdrWorkflow.LeadReview (LeadReviewAsync, PEMS.Web/Functions/Vdr/VDRService.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - VdrWorkflow.ReturnToVendor (ReturnToVendorAsync, PEMS.Web/Functions/Vdr/VDRService.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - VdrWorkflow.SubmitForReview (SubmitForReviewAsync, PEMS.Web/Functions/Vdr/VDRService.cs)
        called by: screen/core/core.vdr.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Warehouse

    module warehouse: 50 C# operations and 7 named functions/queries in PEMS.Web/Functions/Warehouse (17 files, 3963 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/warehouse.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other warehouse code outside PEMS.Web/Functions (48 files, 3287 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: MaterialRequisitionDto.cs (50), SparePartListDto.cs (22)
        PEMS.Application/Interfaces: IInventoryTransactionService.cs (20), IIrnReceiptService.cs (33), IMaterialRequisitionService.cs (20), IMaterialStockService.cs (75), INetDemandServices.cs (41), IReplenishmentRecommendationService.cs (26), ISparePartService.cs (18), IStoreRequisitionLifecycleService.cs (49) ...
        PEMS.Application/Inventory: IncomingSupply.cs (111), NetDemandCalculator.cs (162), NetDemandModels.cs (225)
        PEMS.Application/Replenishment: ReplenishmentModels.cs (97), ReplenishmentRules.cs (86)
        PEMS.Domain/Entities: InventoryTransaction.cs (60), IrnDispositionRecord.cs (44), IrnReceipt.cs (52), IrnReceiptLine.cs (73), IrnReceiptStatusHistory.cs (21), MaterialRequisition.cs (55), MaterialRequisitionItem.cs (36), MaterialRequisitionQuotation.cs (47) ...
        PEMS.Persistence/Seed: IrnDispositionWorkflowSeeder.cs (30), IrnHoldResolutionWorkflowSeeder.cs (25), WarehouseIntakeWorkflowSeeder.cs (26), WarehouseSeeder.cs (50)
        PEMS.Persistence/Servises: InventoryTransactionService.cs (126), MaterialRequisitionLinker.cs (66), MaterialStockService.cs (361), NetDemandCollector.cs (277), SparePartService.cs (70), StockRowResolver.cs (112)
        PEMS.Web/Areas/Warehouse/Models: PartCatalogueReportViewModels.cs (60), PartCatalogueViewModels.cs (25)
        PEMS.Web/Areas/Warehouse/Views: _ViewImports.cshtml (7), _ViewStart.cshtml (3)
        PEMS.Web/Helpers: StoreRequisitionUi.cs (14)
        PEMS.Web/Security: ReplenishmentAvailability.cs (51)
    - Irn.AddLine (AddLineAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Irn.Approve (ApproveAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Irn.Cancel (CancelAsync, PEMS.Web/Functions/Warehouse/IrnReceiptService.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Irn.Create (CreateAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-receipts.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Irn.Detail (DetailAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: module/core/warehouse.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Irn.Disposition (DispositionAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Irn.DispositionLines (DispositionLinesAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Irn.Dispositions (DispositionsAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Irn.History (HistoryAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Irn.Lines (LinesAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Irn.List (ListAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-receipts.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Irn.Osd (OsdAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-osd.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Irn.PoLines (PoLinesAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Irn.PurchaseOrders (PurchaseOrdersAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: module/core/warehouse.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Irn.ReceiveFromPo (ReceiveFromPoAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Irn.StockMaterials (StockMaterialsAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: screen/core/core.irn-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Irn.Submit (SubmitAsync, PEMS.Web/Functions/Warehouse/IrnReceiptService.cs)
        called by: screen/core/core.irn-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Irn.Vendors (VendorsAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Irn.Warehouses (WarehousesAsync, PEMS.Web/Functions/Warehouse/IrnReceipt.cs)
        called by: no definition (dead? delete it)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MrsImport.Commit (CommitAsync, PEMS.Web/Functions/Warehouse/MrsImport.cs)
        called by: screen/core/core.mrs-import-review.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - MrsImport.CommitByStatus (CommitByStatusAsync, PEMS.Web/Functions/Warehouse/MrsImport.cs)
        called by: screen/core/core.mrs-import-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MrsImport.Reject (RejectAsync, PEMS.Web/Functions/Warehouse/MrsImport.cs)
        called by: screen/core/core.mrs-import-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MrsImport.RejectByStatus (RejectByStatusAsync, PEMS.Web/Functions/Warehouse/MrsImport.cs)
        called by: screen/core/core.mrs-import-review.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MrsImport.Upload (UploadAsync, PEMS.Web/Functions/Warehouse/MrsImport.cs)
        called by: screen/core/core.mrs-import.json (handler operation.invoke)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Replenishment.Detail (DetailAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Replenishment.Dismiss (DismissAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Replenishment.History (HistoryAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Replenishment.LastRun (LastRunAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Replenishment.List (ListAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Replenishment.Notes (NotesAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (provider operation), screen/core/core.replenishment.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Replenishment.Reopen (ReopenAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Replenishment.Run (RunAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Replenishment.Sources (SourcesAsync, PEMS.Web/Functions/Warehouse/Replenishment.cs)
        called by: screen/core/core.replenishment.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StoreRequisition.AddLine (AddLineAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StoreRequisition.Advance (AdvanceAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - StoreRequisition.Cancel (CancelAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - StoreRequisition.CloseShort (CloseShortAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - StoreRequisition.Create (CreateAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisitions.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StoreRequisition.Detail (DetailAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StoreRequisition.History (HistoryAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StoreRequisition.IssueAll (IssueAllAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - StoreRequisition.IssueLine (IssueLineAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StoreRequisition.Lines (LinesAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - StoreRequisition.List (ListAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisitions.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - StoreRequisition.Reject (RejectAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - StoreRequisition.SetApprovedQuantity (SetApprovedQuantityAsync, PEMS.Web/Functions/Warehouse/StoreRequisition.cs)
        called by: screen/core/core.store-requisition-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WarehouseIntake.Header (HeaderAsync, PEMS.Web/Functions/Warehouse/WarehouseIntake.cs)
        called by: screen/core/core.warehouse-intake.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WarehouseIntake.Lines (LinesAsync, PEMS.Web/Functions/Warehouse/WarehouseIntake.cs)
        called by: screen/core/core.warehouse-intake.json (provider operation)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WarehouseIntake.SourceAll (SourceAllAsync, PEMS.Web/Functions/Warehouse/WarehouseIntake.cs)
        called by: screen/core/core.warehouse-intake.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WarehouseIntake.SourceLine (SourceLineAsync, PEMS.Web/Functions/Warehouse/WarehouseIntake.cs)
        called by: screen/core/core.warehouse-intake.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - named warehouse.inventory-summary (PEMS.Web/Functions/Warehouse/WarehouseFunctions.cs)
        called by: screen/core/core.inventory.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named warehouse.material-item (PEMS.Web/Functions/Warehouse/WarehouseFunctions.cs)
        called by: screen/core/core.material-item-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named warehouse.material-item-imports (PEMS.Web/Functions/Warehouse/WarehouseFunctions.cs)
        called by: screen/core/core.material-item-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named warehouse.material-item-stocks (PEMS.Web/Functions/Warehouse/WarehouseFunctions.cs)
        called by: screen/core/core.material-item-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named warehouse.material-item-transactions (PEMS.Web/Functions/Warehouse/WarehouseFunctions.cs)
        called by: screen/core/core.material-item-details.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named warehouse.material-items (PEMS.Web/Functions/Warehouse/WarehouseFunctions.cs)
        called by: screen/core/core.material-items.json (query)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - named warehouse.post-inventory (PEMS.Web/Functions/Warehouse/WarehouseFunctions.cs)
        called by: screen/core/core.material-item-details.json (function), screen/core/core.material-item-details.json (function), screen/core/core.material-item-details.json (function)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Work

    module work: 93 C# operations and 0 named functions/queries in PEMS.Web/Functions/Work (24 files, 4907 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/work.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other work code outside PEMS.Web/Functions (31 files, 2916 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Application/DTOs: WorkOrderGovernanceDtos.cs (28), WorkOrderReleaseGateDto.cs (11), WorkRequestDto.cs (109)
        PEMS.Application/Interfaces: IWorkOrderChildService.cs (30), IWorkOrderLaborService.cs (22), IWorkOrderLifecycleService.cs (60), IWorkOrderReleaseGateService.cs (14), IWorkOrderReviewService.cs (23), IWorkOrderSectionGuard.cs (34), IWorkRequestService.cs (55)
        PEMS.Domain/Entities: WorkOrder.cs (154), WorkOrderChangeLog.cs (58), WorkOrderDisciplineFinding.cs (31), WorkOrderDisciplineReferral.cs (23), WorkOrderLabor.cs (43), WorkOrderMaterial.cs (44), WorkOrderStatusHistory.cs (24), WorkOrderTask.cs (29) ...
        PEMS.Domain/Entities/TaskManager: WorkSpace.cs (182)
        PEMS.Persistence/Seed: WorkOrderGovernanceSeeder.cs (129), WorkOrderLifecycleWorkflowSeeder.cs (122), WorkOrderLifecycleWorkflowV2Seeder.cs (133), WorkOrderReopenPermissionSeeder.cs (45), WorkOrderReviewWorkflowSeeder.cs (78), WorkRequestWorkflowSeeder.cs (111)
        PEMS.Persistence/Servises: WorkOrderSectionGuard.cs (125), WorkOrderSpareReturn.cs (86), WorkRequestService.cs (712)
        PEMS.Persistence/Workflow: WorkOrderWorkflow.cs (257)
    - CalendarPage.MyWork (MyWorkAsync, PEMS.Web/Functions/Work/Calendar.cs)
        called by: screen/core/core.calendar-my-work.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CmmsOperations.Backlog (BacklogAsync, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.maintenance-backlog.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CmmsOperations.PmCompliance (PmComplianceAsync, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.cmms-operations.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CmmsOperations.Totals (TotalsAsync, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.cmms-operations.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - CmmsOperations.TypeBreakdown (TypeBreakdownAsync, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.cmms-operations.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - CmmsOperations.TypeSummary (TypeSummaryAsync, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.cmms-operations.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - CmmsOperations.WorkOrdersByStatus (WorkOrdersByStatusAsync, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.cmms-operations.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - CmmsOperations.WorkRequestsByStatus (WorkRequestsByStatusAsync, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.cmms-operations.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ConditionReadingImport.Batch (ReadingBatchAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.reading-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ConditionReadingImport.Batches (ReadingBatchesAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.reading-import.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ConditionReadingImport.Commit (ReadingCommitAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.reading-import-review.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ConditionReadingImport.Rows (ReadingRowsAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.reading-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ConditionReadingImport.Upload (ReadingUploadAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.reading-import.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Finding.RaiseWorkRequest (RaiseWorkRequestAsync, PEMS.Web/Functions/Work/Finding.cs)
        called by: screen/core/core.findings.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Inspection.RaiseWorkRequest (RaiseWorkRequestAsync, PEMS.Web/Functions/Work/MeetingInspection.cs)
        called by: module/core/reliability.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - JobPlan.Create (CreateAsync, PEMS.Web/Functions/Work/Finding.cs)
        called by: module/core/work.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - JobPlan.One (GetFormRowAsync, PEMS.Web/Functions/Work/JobPlanService.cs)
        called by: module/core/work.json (call)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - JobPlan.Update (UpdateAsync, PEMS.Web/Functions/Work/JobPlanService.cs)
        called by: module/core/work.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenanceHistoryImport.Batch (HistoryBatchAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.history-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceHistoryImport.Batches (HistoryBatchesAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.history-import.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceHistoryImport.Commit (HistoryCommitAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.history-import-review.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceHistoryImport.Rows (HistoryRowsAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.history-import-review.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenanceHistoryImport.Upload (HistoryUploadAsync, PEMS.Web/Functions/Work/WorkImport.cs)
        called by: screen/core/core.history-import.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenancePlanPage.AssignmentChoices (AssignmentChoicesAsync, PEMS.Web/Functions/Work/MaintenancePlan.cs)
        called by: screen/core/core.maintenance-plan-assignments.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenancePlanPage.Create (CreateAsync, PEMS.Web/Functions/Work/MaintenancePlan.cs)
        called by: module/core/work.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenancePlanPage.FormOf (FormOfAsync, PEMS.Web/Functions/Work/MaintenancePlan.cs)
        called by: module/core/work.json (call)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - MaintenancePlanPage.GenerateDueWorkOrders (GenerateDueWorkOrdersAsync, PEMS.Web/Functions/Work/MaintenancePlan.cs)
        called by: screen/core/core.maintenance-plans.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenancePlanPage.GenerateWorkOrder (GenerateWorkOrderAsync, PEMS.Web/Functions/Work/MaintenancePlan.cs)
        called by: screen/core/core.maintenance-plans.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - MaintenancePlanPage.List (PlansAsync, PEMS.Web/Functions/Work/MaintenancePlan.cs)
        called by: screen/core/core.maintenance-plans.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MaintenancePlanPage.RecordMeterReading (RecordMeterReadingAsync, PEMS.Web/Functions/Work/MaintenancePlan.cs)
        called by: screen/core/core.maintenance-plans.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Meeting.ActionItems (MeetingActionItemsAsync, PEMS.Web/Functions/Work/MeetingInspection.cs)
        called by: screen/core/core.meeting-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Meeting.AddActionItem (AddMeetingActionItemAsync, PEMS.Web/Functions/Work/MeetingInspection.cs)
        called by: screen/core/core.meeting-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - Meeting.Attendees (MeetingAttendeesAsync, PEMS.Web/Functions/Work/MeetingInspection.cs)
        called by: screen/core/core.meeting-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ShiftHandover.Acknowledge (AcknowledgeAsync, PEMS.Web/Functions/Work/ShiftHandoverService.cs)
        called by: screen/core/core.shift-handover-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ShiftHandover.Complete (CompleteAsync, PEMS.Web/Functions/Work/ShiftHandoverService.cs)
        called by: screen/core/core.shift-handover-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - ShiftHandover.Create (CreateAsync, PEMS.Web/Functions/Work/Finding.cs)
        called by: screen/core/core.shift-handovers.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - ShiftHandover.Prepare (PrepareAsync, PEMS.Web/Functions/Work/ShiftHandoverService.cs)
        called by: screen/core/core.shift-handover-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WorkOrder.AdvanceStatus (AdvanceStatusAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke), screen/core/core.work-order-details.json (handler operation.invoke), screen/core/core.work-order-details.json (handler operation.invoke), screen/core/core.work-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrder.AssignExecutor (AssignExecutorAsync, PEMS.Web/Functions/Work/WorkOrderLaborService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrder.Reopen (ReopenAsync, PEMS.Web/Functions/Work/WorkOrderLifecycleService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrder.Schedule (ScheduleWorkOrderAsync, PEMS.Web/Functions/Work/WorkOrderLifecycleService.cs)
        called by: module/core/work.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WorkOrder.SetPlanning (SetPlanningAsync, PEMS.Web/Functions/Work/WorkOrderLifecycleService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrder.WorkflowAction (ExecuteWorkflowActionAsync, PEMS.Web/Functions/Work/WorkOrderLifecycleService.cs)
        called by: module/core/work.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrderDetail.Crews (CrewsAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.EmployeeOptions (EmployeeOptionsAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.FailureModeOptions (FailureModeOptionsAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: module/core/work.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.Head (HeadAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.Intake (IntakeAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.LegacyAdvance (LegacyAdvanceAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: module/core/work.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WorkOrderDetail.Materials (MaterialsAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.Review (ReviewAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrderDetail.Skills (SkillsAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.Spares (SparesAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.Stages (StagesAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrderDetail.StatusHistory (StatusHistoryAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.Tasks (TasksAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.TeamOptions (TeamOptionsAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderDetail.WorkflowActions (WorkflowActionsAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrderDetail.WorkflowHistory (WorkflowHistoryAsync, PEMS.Web/Functions/Work/WorkOrderDetails.cs)
        called by: screen/core/core.work-order-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderLabor.AddEntry (AddLaborEntryAsync, PEMS.Web/Functions/Work/WorkOrderTask.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrderMaterial.Add (AddRequiredMaterialAsync, PEMS.Web/Functions/Work/WorkOrderChildService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrderMaterial.Remove (row, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderPage.CalendarItems (CalendarItemsAsync, PEMS.Web/Functions/Work/WorkOrderPages.cs)
        called by: screen/core/core.maintenance-calendar.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderPage.CalendarUnscheduled (CalendarUnscheduledAsync, PEMS.Web/Functions/Work/WorkOrderPages.cs)
        called by: screen/core/core.maintenance-calendar.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - WorkOrderPage.Counts (CountsAsync, PEMS.Web/Functions/Work/WorkOrderPages.cs)
        called by: module/core/work.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - WorkOrderPage.Create (CreateAsync, PEMS.Web/Functions/Work/WorkOrderPages.cs)
        called by: module/core/work.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrderPage.List (ListAsync, PEMS.Web/Functions/Work/WorkOrderPages.cs)
        called by: screen/core/core.work-orders.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderPage.Mine (MineAsync, PEMS.Web/Functions/Work/WorkOrderPages.cs)
        called by: screen/core/core.work-orders-mine.json (provider operation)
        fits (access): use the model's access: rights, permissions and rowAccess (roles, where with $user, $userDepartment, $userEmployee, everyone, exists) (example PEMS.Persistence/Definitions/System/model/core/correspondence.letter.json; guideline 10 section 2 (rowAccess); guideline 14 section 2 (access)). Missing an input? Extend PEMS.Web/Definitions/RecordRowAccess.cs generically: allowed
    - WorkOrderPage.MoveDay (MoveDayAsync, PEMS.Web/Functions/Work/WorkOrderPages.cs)
        called by: screen/core/core.maintenance-calendar.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrderReview.Request (RequestDisciplineReviewAsync, PEMS.Web/Functions/Work/WorkOrderReviewService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrderReview.Respond (RespondAsync, PEMS.Web/Functions/Work/WorkOrderReviewService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WorkOrderSkill.Add (AddRequiredSkillAsync, PEMS.Web/Functions/Work/WorkOrderChildService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrderSkill.Remove (row, PEMS.Web/Functions/Work/CmmsOperationsReads.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkOrderSpare.AddUsage (AddSpareUsageAsync, PEMS.Web/Functions/Work/WorkOrderChildService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkOrderSpare.ReturnUsage (ReturnSpareUsageAsync, PEMS.Web/Functions/Work/WorkOrderChildService.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WorkOrderTask.Complete (CompleteTaskAsync, PEMS.Web/Functions/Work/WorkOrderTask.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrderTask.Reopen (ReopenTaskAsync, PEMS.Web/Functions/Work/WorkOrderTask.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkOrderWarehouse.RequestMaterials (RequestWarehouseMaterialsAsync, PEMS.Web/Functions/Work/WorkOrderTask.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WorkOrderWarehouse.SetSupplyCode (SetMaterialSupplyCodeAsync, PEMS.Web/Functions/Work/WorkOrderTask.cs)
        called by: screen/core/core.work-order-details.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkRequestDetails.Head (HeadAsync, PEMS.Web/Functions/Work/WorkRequestDetails.cs)
        called by: screen/core/core.work-request-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkRequestDetails.Stages (StagesAsync, PEMS.Web/Functions/Work/WorkRequestDetails.cs)
        called by: screen/core/core.work-request-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkRequestDetails.StatusHistory (StatusHistoryAsync, PEMS.Web/Functions/Work/WorkRequestDetails.cs)
        called by: screen/core/core.work-request-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkRequestDetails.WorkflowActions (WorkflowActionsAsync, PEMS.Web/Functions/Work/WorkRequestDetails.cs)
        called by: screen/core/core.work-request-details.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkRequestDetails.WorkflowHistory (WorkflowHistoryAsync, PEMS.Web/Functions/Work/WorkRequestDetails.cs)
        called by: screen/core/core.work-request-details.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkRequestPage.AdvanceStatus (AdvanceStatusAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: screen/core/core.work-request-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkRequestPage.Cancel (CancelAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: screen/core/core.work-request-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - WorkRequestPage.ConvertToWorkOrder (ConvertToWorkOrderAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: screen/core/core.work-request-details.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - WorkRequestPage.Create (CreateAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: module/core/work.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - WorkRequestPage.DisciplineChoices (DisciplineChoicesAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: module/core/work.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkRequestPage.FailureModeChoices (FailureModeChoicesAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: module/core/work.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkRequestPage.List (RequestsAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: screen/core/core.work-requests.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkRequestPage.LocationChoices (LocationChoicesAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: module/core/work.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - WorkRequestPage.Reject (RejectAsync, PEMS.Web/Functions/Work/WorkRequest.cs)
        called by: screen/core/core.work-request-details.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).

## Workspace

    module workspace: 37 C# operations and 0 named functions/queries in PEMS.Web/Functions/Workspace (45 files, 4322 lines). Each becomes a part of a definition; then delete it and its caller.
    no model definition yet: the first step is the model (PEMS.Persistence/Definitions/System/model/core/workspace.<entity>.json: fields, list, form, actions, rules; guideline 14 section 2), then its flow (flow/core/<same key>.json, section 3). Every piece below goes there.
    other workspace code outside PEMS.Web/Functions (1 files, 182 lines; module places, they only shrink: move each behaviour into the definitions, then delete the code):
        PEMS.Domain/Entities/TaskManager: WorkSpace.cs (182)
    - ChatAssistant.Ask (AskAsync, PEMS.Web/Functions/Workspace/DashboardAndChat.cs)
        called by: module/core/ai.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ChatAssistant.Clear (ClearAsync, PEMS.Web/Functions/Workspace/DashboardAndChat.cs)
        called by: module/core/ai.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - ChatAssistant.History (HistoryAsync, PEMS.Web/Functions/Workspace/DashboardAndChat.cs)
        called by: module/core/ai.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - DashboardSettings.Layout (LayoutAsync, PEMS.Web/Functions/Workspace/DashboardAndChat.cs)
        called by: screen/core/core.dashboard-settings.json (provider operation)
        fits (print): use the model's pdf section (template, paper, header and footer, sections of field slugs) or file.export (example PEMS.Persistence/Definitions/System/module/core/part-catalogue.json; guideline 14 section 2 (pdf)). Missing an input? Extend PEMS.Web/Definitions/PdfLayoutRenderer.cs generically: allowed
    - DashboardSettings.Reset (ResetAsync, PEMS.Web/Functions/Workspace/DashboardAndChat.cs)
        called by: screen/core/core.dashboard-settings.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - DashboardSettings.SaveWidget (SaveWidgetAsync, PEMS.Web/Functions/Workspace/DashboardAndChat.cs)
        called by: screen/core/core.dashboard-settings.json (handler operation.invoke)
        fits (write): use the model's actions over the record engine (record.save, record.create, record.update, record.delete, record.createFrom, action.steps) with unique, deny, required and defaults rules (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 10 section 2 (a write); guideline 14 section 2 (actions)). Missing an input? Extend PEMS.Web/Definitions/RecordActions.cs generically: allowed
    - DashboardSettings.WidgetChoices (WidgetChoicesAsync, PEMS.Web/Functions/Workspace/DashboardAndChat.cs)
        called by: screen/core/core.dashboard-settings.json (provider operation-options)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - ExecutiveDashboard.Data (DataAsync, PEMS.Web/Functions/Workspace/ExecutiveDashboard.cs)
        called by: module/core/workspace.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - GlobalSearch.Search (SearchAsync, PEMS.Web/Functions/Workspace/GlobalSearch.cs)
        called by: screen/core/core.global-search.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Home.Attention (AttentionAsync, PEMS.Web/Functions/Workspace/Home.cs)
        called by: screen/core/core.home.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Home.Disciplines (DisciplinesAsync, PEMS.Web/Functions/Workspace/Home.cs)
        called by: screen/core/core.home.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Home.DocumentsByStatus (DocumentsByStatusAsync, PEMS.Web/Functions/Workspace/Home.cs)
        called by: screen/core/core.home.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Home.Kpis (KpisAsync, PEMS.Web/Functions/Workspace/Home.cs)
        called by: screen/core/core.home.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - Home.Widgets (WidgetsAsync, PEMS.Web/Functions/Workspace/Home.cs)
        called by: screen/core/core.home.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MyProfile.Profile (ProfileAsync, PEMS.Web/Functions/Workspace/MyProfile.cs)
        called by: screen/core/core.my-profile.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - MyWork.Approvals (ApprovalsAsync, PEMS.Web/Functions/Workspace/MyWork.cs)
        called by: screen/core/core.my-work.json (provider operation)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - MyWork.Summary (SummaryAsync, PEMS.Web/Functions/Workspace/MyWork.cs)
        called by: screen/core/core.my-work.json (provider operation)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - Notification.Dismiss (DismissAsync, PEMS.Web/Functions/Workspace/Notification.cs)
        called by: screen/core/core.notifications.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Notification.DismissAll (DismissAllAsync, PEMS.Web/Functions/Workspace/Notification.cs)
        called by: screen/core/core.notifications.json (handler operation.invoke)
        needs engine extension: add a generic, optional input to the closest engine (PEMS.Web/Definitions); allowed, no approval (guideline 10 section 4; guideline 10 section 0.2a rule 4)
    - Notification.Inbox (InboxAsync, PEMS.Web/Functions/Workspace/Notification.cs)
        called by: screen/core/core.notifications.json (provider operation)
        fits (screen): use a screen definition that joins parts of several models (lists, measures, charts) and repeats none of them (example PEMS.Persistence/Definitions/System/screen/core/core.discipline-workspace.json; guideline 14 section 4; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ScreenViews.cs generically: allowed
    - Notification.MarkAllRead (MarkAllReadAsync, PEMS.Web/Functions/Workspace/Notification.cs)
        called by: screen/core/core.notifications.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Notification.MarkRead (MarkReadAsync, PEMS.Web/Functions/Workspace/Notification.cs)
        called by: screen/core/core.notifications.json (handler operation.invoke)
        fits (flow): use the model's flow: statuses, transitions (from, to, roles, condition, guards, check), actors (responsible, votes), timers, effects (set-field, create-record, update-records, clone-record, notify) (example PEMS.Persistence/Definitions/System/flow/core/corp-strategy.corrective-action.json; guideline 14 section 3; guideline 10 section 0.2a rule 1). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    - Notification.Recent (RecentAsync, PEMS.Web/Functions/Workspace/Notification.cs)
        called by: module/core/workspace.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Notification.UnreadCount (UnreadCountAsync, PEMS.Web/Functions/Workspace/Notification.cs)
        called by: module/core/workspace.json (provider operation-file)
        fits (computed): use a model field with a formula or a rollup; a measure over many records by a data source record-aggregate (example PEMS.Persistence/Definitions/System/model/core/corp-strategy.cycle.json; guideline 14 section 2 (fields: formula, rollup); guideline 10 section 2 (reports and KPIs)). Missing an input? Extend PEMS.Web/Definitions/RecordRollups.cs generically: allowed
    - QuickSetup.Steps (StepsAsync, PEMS.Web/Functions/Workspace/QuickSetup.cs)
        called by: screen/core/core.quick-setup.json (provider operation)
        fits (form): use the model's fields and form section (steps or sections listing field slugs); defaults; view/edit by roles and statuses on each field (example PEMS.Persistence/Definitions/System/model/core/core.avl-entry.json; guideline 14 section 2 (fields, form); guideline 10 section 0.4a). Missing an input? Extend PEMS.Web/Definitions/FormEngine.cs generically: allowed
    - Report.Cmms (CmmsAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-cmms.json (provider operation), screen/core/core.report-cmms.json (provider operation), screen/core/core.report-cmms.json (provider operation), screen/core/core.report-cmms.json (provider operation) ...
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.Correspondence (CorrespondenceAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-correspondence.json (provider operation), screen/core/core.report-correspondence.json (provider operation), screen/core/core.report-correspondence.json (provider operation), screen/core/core.report-correspondence.json (provider operation) ...
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.Disciplines (DisciplinesAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: module/core/workspace.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.Engineering (EngineeringAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-engineering.json (provider operation), screen/core/core.report-engineering.json (provider operation), screen/core/core.report-engineering.json (provider operation), screen/core/core.report-engineering.json (provider operation) ...
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.MaterialItems (MaterialItemsAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-operations.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.Operations (OperationsAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-operations.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.Procurement (ProcurementAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-procurement.json (provider operation), screen/core/core.report-procurement.json (provider operation), screen/core/core.report-procurement.json (provider operation), screen/core/core.report-procurement.json (provider operation) ...
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.ProcurementPipeline (ProcurementPipelineAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-procurement.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.Vdr (VdrAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-vdr.json (provider operation), screen/core/core.report-vdr.json (provider operation), screen/core/core.report-vdr.json (provider operation), screen/core/core.report-vdr.json (provider operation) ...
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Report.WorkCenters (WorkCentersAsync, PEMS.Web/Functions/Workspace/ReportReads.cs)
        called by: screen/core/core.report-operations.json (provider operation)
        fits (list): use the model's list section (columns, filters, sort, search) and a record data source (where, as, lookups); choices by record-options; the detail page by the model's detail section (example PEMS.Persistence/Definitions/System/model/core/erm.action.json; guideline 14 section 2 (list, detail); guideline 10 section 2 (a read)). Missing an input? Extend PEMS.Web/Definitions/RecordData.cs generically: allowed
    - Shell.OpenDocument (OpenDocumentAsync, PEMS.Web/Functions/Workspace/Shell.cs)
        called by: module/core/documents.json (provider operation-file)
        fits (files): use a file field of the model (file profile) and the file host: file.upload, file.export, pdf (example PEMS.Persistence/Definitions/System/model/core/core.avl-version.json; guideline 10 section 2 (attachments); guideline 14 section 2 (fields)). Missing an input? Extend PEMS.Web/Definitions/RecordFiles.cs generically: allowed
    - Shell.OpenNotification (OpenNotificationAsync, PEMS.Web/Functions/Workspace/Shell.cs)
        called by: module/core/workspace.json (provider operation-file)
        fits (notify): use a flow effect { kind: notify, roles, text } or a flow timer (afterHours, notify); the model's reminders section for dates (example PEMS.Web/Definitions/ModelWorkflowRuntime.cs; guideline 14 sections 2 (reminders) and 3 (timers, effects)). Missing an input? Extend PEMS.Web/Definitions/ModelWorkflowRuntime.cs generically: allowed
    Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. When an engine lacks an input, extend it generically (allowed, no approval).
