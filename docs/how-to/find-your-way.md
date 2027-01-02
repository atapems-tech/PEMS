# Find your way in the code

For who starts a task and does not know yet where a thing is. Do not search the folders again: ask, then read the two or three files the answer names.

| You want to know | Ask |
|---|---|
| Which file does something, by words | `python tools/definitions/where.py row access` |
| Which file runs an action, source or effect a definition names | `python tools/definitions/where.py record.save` |
| Who uses a class, its tests, its last changes, its links in the graph | `python tools/definitions/where.py RecordLookups` |
| How two parts are connected over several steps | `graphify path "<A>" "<B>"` (large tasks: update the graph first, see `AGENTS.md`) |
| What stands in a file or definition, with its lines | `python tools/definitions/outline.py correspondence.letter` |
| What a definition or component can say | `python tools/definitions/inputs.py record.save` |
| What an engine part is for, by need | [read rows](read-rows.md), [write records](write-records.md), [workflows](flows.md), [files and import](files-and-import.md) |
| What went wrong here before | [known pitfalls](../guidelines/13-known-pitfalls.md) |
| What is open in the whole system, per column of the score table | `python tools/definitions/score.py --open` |
| Which faults stand in the shipped definitions | `python tools/definitions/faults.py` (33 classes; `--class 5` for one) |
| Which faults stand in the engines and components | `python tools/definitions/code_faults.py` (7 classes) |

The finder reads the first line each file says about itself. A file it finds badly has a bad first line: correct that line in the same task, and the next one finds it.

## The way of a request

| Address | Way |
|---|---|
| `/p/<key>` a page | `PageHostController.cs` -> `DefinitionPipeline.cs` (find it, may this person open it, fill in the expressions) -> `PageRenderer.cs` -> components of `PEMS.UI` |
| `/d/<key>` rows | `DataHostController.cs` -> `DataSourceExecutor` in `DefinitionActions.cs` -> the source; `record` is `RecordGrid.cs`, stages are `RowsPipeline.cs` |
| `/f/<key>` a form | `FormHostController.cs` -> the pipeline -> `FormEngine.cs` (conditions, checks) -> its action |
| `/a/<key>` an action | `ActionHostController.cs` -> `ActionExecutor` in `DefinitionActions.cs` -> the action; a save is `RecordChangeActions.cs`, several steps are `StepActions.cs` |
| a step of a workflow | the action `workflow.transition` in `ModelWorkflowProvider.cs` -> `ModelWorkflowRuntime.cs` (role, right, guard) -> `ModelFlowEffects.cs` |

What no file says is derived from the model: lists, forms and pages by `ModelDefaults.cs`, the usual actions by `ActionConventions.cs`, served by `DerivedModelStore.cs`.

## The way of a definition

1. A file in `PEMS.Persistence/Definitions/System/{model,module}/core/` is a seed; `SystemDefinitionSeeder.cs` writes it into the database at the start and keeps what a customer changed.
2. The short forms are written out by `DefinitionSections.cs` with `ModelSections.cs`, `StepShapes.cs`, `PartShapes.cs`, `SharedPieces.cs` and `StandardTexts.cs`. An engine reads only the full form.
3. `ModelRecords.cs` makes of a model what the record engine reads; `ModelSchema.cs` makes its table.
4. The editor is one page, `core.definition-studio` in `module/core/core.json`; its forms stand in `model/core/core.definition.json`. Its strips and cards are `DefinitionSectionsProvider.cs`, `DefinitionCardsProvider.cs` and `DefinitionLinesProvider.cs` over `StudioView.cs`.
   - Any part opens in one form, `designer-part`: its inputs come from the line in `definition-catalog.json` (`DefinitionPartSchema.cs`, `DefinitionPartFields.cs`), so a new input needs a catalog line, no code. The words of a line: guideline 14, last section.
   - A save goes through `DefinitionDesigner*.cs` into the draft of the stored row; `ServedDefinitions.cs` finds the row, `NestedDefinitions.cs` a workflow in its model and a screen in its module. `core:model:x@stored` is the whole row.
   - Problems are `DefinitionEditorProblems` in `DefinitionEditorProviders.cs`; what publishing refuses is `DraftErrorsAsync` in `DefinitionService.cs`, then `DefinitionPublishGuard.cs`.

## Where a rule belongs

| It is about | Place |
|---|---|
| Who may read which row | `RecordRowAccess.cs`, said in `access` of the model |
| Who may do what | `ModelPermissions.cs`; a page, form or action names a permission |
| Not there, or only switched off | `SwitchedOff.cs` (`store.IsOff...`): both read as null from the store |
| A value that is refused | `rules` of the model, read by `RecordRules.cs` |
| Two limits of one model that must stand in order | the piece `core.in-order`; a new pair is one more use of it |
| A code typed in one model and looked up in another | a rule that counts the rows of the other model, asked only when the code changed (`text(values.x) != text(row.x)`), so an old row can still be saved |
| An action that writes nothing (row gone, already there, value not found) | `refuse` or `missing` of the step, with the reason in words: 0 changed rows is a success otherwise |
| The text of a stored value | `RecordLookups.Texts.cs` for rows (`WordsAsync` for one value outside a list), `StandardTexts.cs` for a common word |
| The words of a kept change ("Name: old -> new") | `RecordChangeTexts.cs`: column `changesText` of `record-audit`, `changesOf` on a text field; `changes` stays as kept, definitions read it |
| What a message calls a field | `RecordFields.Label`, or `Named()` of the field: its title in both languages, never the slug |
| A day without a time in a filter ("to" counts the whole day) | `WhereDays.Whole` |
| The order of two values of any type in rows worked out in memory | `GridRows.ByValue` |
| A source whose rows are ready in memory: search, header filters, order and page | `GridRows.Answer` |
| A list that is not read, with the reason for the user | `new GridQueryException(text, forUser: true)`: the list shows it, a step refuses with it |
| Why an uploaded file was refused | `FileUploadAction.Reason` |
| A text of a definition in the language of the reader | `TextIn` of `JsonText.cs`, known everywhere without a prefix, as `Str` and `Word` are |
| A stored text read as a definition (null when it is none) | `ServedDefinitions.Parse` |
| A place inside a definition | `JsonPointer` |
| A record as the conditions and values of a flow read it | `RecordValues.InFlow` |
| The approval of a record as rows | `WorkflowRows.cs`: a condition compares `status`, a page shows `statusText` |
| What a list says about a column | `ModelFieldLines.cs`, from the field |
| Rows a module ships once and the customer keeps | a list and a form of their model, linked from the page of the module: the pieces `maintenance.catalogue-list` and `part-catalogue.reference-list` show how; `faults.py --class 14` finds one without |
| A request of a script | `PemsFetch` in `pems-errors.js`; `getJson` and `postJson` of `pems-dom.js` go through it |
| A day, a time or a number in a script; copying a text; the focus after a part is drawn again | `day`, `moment`, `number`, `digits`, `copy`, `focusIn` and `focusAgain` of `pems-dom.js` |
| What a server needs (the page `server-checks`, `PEMS.Web check`) | one class per group in `PEMS.Web/Checks`, shown by `ServerChecksProvider.cs`; the database in `DatabaseChecks.cs`; the texts `environment.*` in `default-texts.json` |
| The start: what runs before the program opens, and the page shown until then | `StartWork.cs` (order), `DatabaseStart.cs` (the database), `StartGate.cs` (the page `admin.start`, `/health/ready`); a hosted service starts after the database |
| The first administrator of a new installation | `SetupCode.cs` (who may make it: the licence file, or a code where no licence is checked), `SetupGate.cs` (every page leads to `/setup`), `FirstAdministrator.cs` (licence and account, both or neither), `FirstRun.cs` (the steps after it, `/first-run`); with `Seed__Admin__Password` `IdentitySeeder.cs` makes it instead |
| Installing, repairing and removing on a server | `deploy/installer` (the pages, NSIS) asks; `PEMS.Web/Installing` does it: `InstallAnswers.cs` (the answers), `Installation.cs` (the steps and the way back), `WindowsMachine.cs` (service, rights, firewall) |
| Updating an installed program | `UpdateState.cs` in `PEMS.Shared/Updates` (the stages, the file both sides speak through), `UpdateFile.cs` in `PEMS.Licensing/Formats` (the signed file), `UpdaterWork.cs` in `PEMS.Updater` (folder, service, the way back), `PEMS.Web/Updates` (upload, `UpdateChecks.cs` with every check, trial, backup, the start of both versions, `WayBackOffer.cs` with `WayBackPass.cs` of the persistence: back to the version before), `UpdatesController.cs` with the screen `admin.updates` (the page `/updates`) and the form `update-start`, `UpdateBeginAction.cs` (begin it, after the passkey); `/p/installed-versions` shows the versions and what was installed (`InstalledVersionsProvider.cs`, `UpdateHistoryProvider.cs`) and gives the report for the supplier (`VersionReportAction.cs`, `VersionReport.cs` in `PEMS.Licensing`, taken in by `ReportLedger.cs` of the vendor tool) |
| A setting a person changes on the page `/server-settings` or in the installer | `OwnSettings.cs`: `installation.env` in the data folder, read last and from the next start on |
| The licence state every request is decided by | `LicenceChecker.cs` sets it (start, timed check, upload), `LicenseGateMiddleware.cs` reads it |
| What an update file may bring | `shipped-content.json` and `ShippedContent.cs` in `PEMS.Licensing/Formats`, asked by the vendor tool, `tools/release` and the client |
| A part that the client and the product both changed | `DefinitionConflicts.cs` (finds them), `ShipDecisions.cs` (the choices of the supplier, what is still open), `UpdateConflict.cs` in `PEMS.Licensing/Formats` (the form in the report and in the signed list) |
| A later change of a shipped definition, as a file | `DefinitionMigration.cs` (form), `DefinitionMigrations.cs` (folder and record), `KeptDefinitions.cs` (what an update left as the customer's) |
| The path of a file of the installation (upload, log, key, seal, backup) | `DataFolders.cs`; no other class joins such a path |
| Backup and restore: the update, the page `/p/backups`, the daily job, a copy of the database to try something on | `BackupStore.cs` in `PEMS.Persistence/Recovery` does it all; `StartBackup.cs` says what belongs to one and plans it, `BackupHandlers.cs` feeds the page, `StartWork.cs` closes the program for a restore |
| A test of a script that needs elements | `tools/js-tests/small-dom.js`: a small page with the real script templates |
| A screen part in the browser | one script `PEMS.UI/wwwroot/pems-<part>.js` beside its component |

## Before you say it is done

- The same fault may stand elsewhere: search all definitions, not the file you had open. A wide fault gets one check over all of them, so it cannot come back.
- What you had to find out and the next one will need goes in one line to the place it was missed: the first line of the file, this page, a how-to page or the pitfalls. Nothing to add is fine.
