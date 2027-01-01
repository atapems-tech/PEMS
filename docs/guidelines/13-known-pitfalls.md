# 13. Known pitfalls

Read it before every push. Each fault happened here. **The numbers stay**; a missing number is a rule that has its home in another chapter now. A new fault gets the next free number, at the end of its group ([chapter 06](06-knowledge-and-guideline-maintenance.md)); better is a check that finds it.

## Code and merge

- **1.** A name written from memory does not compile. `git grep` the type, method or constructor and read its real signature and namespace first (the folder `Servises` has the namespace `PEMS.Persistence.Services`).
- **2.** A pattern or `out` variable of an `if` stays in scope for the rest of the block. Do not use its name again.
- **3.** An edit in a shared list lost its closing brackets and broke `main`. Read each edited line of a list or registry again, also after a merge.
- **4.** Two jobs edited one method. Only one job changes a shared method ([chapter 12](12-redesign-working-method.md) section 1).
- **5.** `Program.cs` only lists the start steps and `PEMSDbContext.cs` gets no table of a module. A public handler or provider registers itself; another service gets its line in `EngineRegistrations*.cs` or `Configuration/Start*.cs`.
- **33.** A script that changes line ends rewrites the whole file: many files are CRLF, some with a BOM. Read and write with `newline=""` and look at `git diff --stat`.
- **117.** A search for `Name(` does not prove that a method is dead: `Select(X.Of)` calls it without brackets. Compile before you hand over deletions, or say that you did not.
- **119.** A required member left out, or a changed signature, breaks its callers. Set every required member, search code and tests for callers, and give a new parameter a default.
- **120.** A second enum or constant for one meaning splits it. Search before you add one.
- **121.** A dump or temporary file came into a commit. Stage only your paths after `git status`; in a worktree with other helpers write the names yourself, a list taken from `git status` holds their files too. A script with quotes or `$` is a file, not an inline text.
- **132.** A new component came into `main` with a red check: its sample named a module. The pull requests after it failed on that one line too (29 December 2026). Read the first `FILE-AUDIT` or `MODULE-CODE` line of the log: it names the file. If you did not touch it, repair `main` first.

## Access and security

- **6.** A broad `catch` in an access or workflow check lets people in. Catch only "not made yet" (SqlException 207, 208); everything else fails the action.
- **7.** A copied rule drifts. A gate calls the same check as the run, and a test does not work the rule out again.
- **8.** Wider access is a loss: a new role, a page without a permission, a role name that does not exist (`Admin`; it is `SystemAdmin`).
- **9.** Names of roles and permissions compare with case in memory and without in SQL Server. Write the exact spelling.
- **10.** A table that an administrator edits and a right depends on is a security gap. Name it in the pull request.
- **11.** Another order of checks changes who sees which refusal. Keep it: section, life cycle, status, discipline, actor, dates, deny, guards, check, write; keep the log of refusals.
- **47.** `record.measure` asks no right of its own. An action with only a measure step gets its own `permission`; a text of only spaces counts as filled.
- **49.** Changing or removing a grant of a permission set does not reach an installed copy: the start only adds a grant the role has no row for, so what an administrator switched off stays. Tell the customer, or change it on the page. A permission that replaces another names it in `replaces`; then the grants follow.
- **52.** `allRows` leaves out the row rules. Bind the source with `param:` or `$user`, and give it the right of its reader.
- **54.** `resolve` with `create` makes the lookup row before the record is saved. Use it inside `action.steps` (one transaction), with the create right of that table as `permission`.
- **56.** `IRecordRows` asks no right and no row rule. Use it only where the reader needs none; its `where` names field slugs, and a wrong one fails at the first call.
- **58.** A count over a model (`counts[].model`) leaves out its row rules. Give the source its own permission.
- **59.** A status that a workflow drives cannot be written through the rows. Take the step of the workflow.

## Models and tables

- **34.** A month bucket made from the text of a date groups nothing. A group that needs the raw value says so in `QueryAsync`.
- **35.** A count over child rows without the filters of the parent is another number. Filter through the path (`parent.field`).
- **36.** A wrong column name of an adopted table fails at the first read, not at the start. After a change of `columns` open one record and create one. Never let a migration drop an adopted table: its rows are the module's data.
- **57.** A table that a model adopted may have lost its own class. Read its rows through the model, not through the class of the base table.
- **65.** A table without a class has no default values. A create names every column that must be filled, in `defaults`; run each create once. With several running mains on one database the last start wins: start yours again before you test.
- **110.** A number typed or imported above the counter was given again. `RecordNumbers.ComposeAsync` is the one place that gives numbers and lifts the counter; never build a number beside it.
- **39.** A counter that continues an old one starts at its highest number, brought over once. The `unique` rule of the field refuses a number typed twice.
- **41.** A misspelt counter type starts a new counter at 1, silently. Copy the type from the model that uses it.
- **112.** A slow or outside call, or `SaveChanges` of the request, inside the user's save writes half a row. Queue the work (`RecordIndexQueue`) and do it after the commit. A number for each parent is `numberingScope`, never a count.
- **113.** A second module on one table opened or lost rows. It adds its own row rule and named gates to the one model that adopts the table, and uses the same steps.
- **114.** A write without a user left the actor empty. Every stamp goes through `ActorName.Resolve` (`system` when there is no user); map the actor columns the table has. Hours are added with `addHours`; `addDays` keeps only the date.

## Definitions

- **60.** A model key equal to a module and one of its actions (`vdr.hold` and `VDR.Hold`) is the same permission name. Choose another slug.
- **38.** `takes` drops a value the user may not set, without a word. Show the field only to who may set it.
- **40.** A `fill` or `addMissing` list retires no row, and a unique column may refuse one: it is named as a problem of the list, not as a crash.
- **42.** A field of a lookup in a search (`lookup.property`) that the reader may not read finds nothing, silently. Name a field of a lookup of the same model and open one hit.
- **43.** `search.weights` needs one number above 0 (up to 10) for each search field; else nothing is weighted. Change both together.
- **44.** The search finds only the words in its fields, and only rows the user may see. Put the words into the field list.
- **45.** A raw `{field}` in an address can lead to another site. Write `{field|url}`, after a fixed first part.
- **46.** A badge counts only for a menu entry that names exactly that key. After a rename correct the entry an administrator changed.
- **50.** Two modules that give one type in `settings.linkTargets` keep only the first address, silently. One type has one target; a new type needs its entry.
- **53.** A wrong entity or property in `settings.codeMatchers` is not refused at load: the pattern says "not set up", an import finds nothing. Try it once; never point it at a large table.
- **55.** `paletteActions` always stand after the built-in ones.
- **64.** An action that only makes a text from a row needs no code: `values` of a row action take `{raw.field}`.
- **111.** A key that changes without a block in `moved-keys.json` leaves the customer's change under the old name.
- **118.** A property a kind no longer takes still stands in what a customer changed, and the next save is refused. Give it a block in `moved-words.json` and check the update rule for its place (`DefinitionMembers.Upgrade`).
- **115.** A new section of a model is read in five places; change all in one commit: `DefinitionSections` (`Sections`, `Heads`, `Unread`), `ModelDefinitionKind`, `tools/unify/convert.py` (`SECTION_ORDER`, `HEAD_MAP`), `definition-catalog.json` with chapter 14, and a test. A generator takes the model from `model.module` and `model.slug`, never from the key.
- **37.** The knowledge-base entry (`index`) comes after the write and never fails it. A missing entry is no fault of the write.
- **123.** A line of a form written short posts the slug (`valid-from`); one with `field` posts `validFrom`. A step that still reads `field:validFrom` then gets nothing, and its check passes in silence. Run `python tools/definitions/faults.py --class 6` after a change of a form line.
- **124.** `notExists` in a gate refuses everybody under row access. Read the record in a step (`optional`) and refuse on what it found.
- **125.** `optionsArgs` takes only what the address gives when the form opens. Choices that follow another field use `dependsOn` and `dependsArg`.
- **126.** A stored word (`{status}`) or an inner number in a message is English for every reader. Say the rule in words, or give the step `texts`.
- **127.** Choices of roles by `record-options` on the role model are empty for everybody but the system administrator. Use the provider `role-options`.
- **128.** A lookup from a model to itself takes a loop (a location under itself) unless the field says `"tree": true`. A chain of versions needs none: a step writes it.
- **129.** An action with written `steps` no longer has what a conventional create or update brings by itself: write `success`, `redirect` and the `map` too, also for a value a step gives.
- **130.** The rows of a totals source hold only its groups, measures and lookups. A column is named after the measure, not after the field that is added up; else it is empty. `faults.py --class 9` finds it.

## Imports

- **31.** An import that makes a missing lookup row writes another table: only with the import's own commit right, and only the writable properties.
- **32.** A refused line must take its new rows with it: a savepoint for each line, and the cache forgets them (`StagedImportRows.Forget`).
- **66.** A migration that would drop unfinished work of users stops and says so, and carries a record of it.
- **67.** Repeated or blank headers and a key column in the middle of a block break a layout that passed a simple test. Use `header.fillBlank`, `header.repeated: "last"`, `bounds: "midpoint"`, `pick: "nearest"`, and test with a real layout.
- **68.** Rows of a block are written only for the revision that was made (`ifMade`), and the chain to the older one once (`chain`). A known document with a new revision counts as changed.
- **69.** A cell is text: a derived value needs a case for every spelling, one for blank and an `else`, or the old value stays.
- **70.** Repairing old data in a migration is safe only where the old words belong to the old writer alone; never do it at every start.
- **72.** A column that only rules read is `transient`, or it is dropped before the rules run. A value of a block never falls back to a field of the row with the same name.

## Pages and texts

- **13.** A text in one language stops the start ([chapter 10](10-module-development-pattern.md) section 7a). When old code goes, take its texts word for word.
- **14.** `/f/{key}` belongs to forms. Files of records use `/rf/`; look at the existing addresses first.
- **17.** Markup built in a script (`createElement`, `innerHTML`) is refused by `AdoptionRatchetTests`. Use a server template and `PemsTemplate.clone`.
- **62.** A style class without a user is dead. A rule for one component belongs to that component.

## Conversion and tests

- **12.** A rule of the engine written a second time lost a condition. Find the engine's rule and use it.
- **15.** Rows carried over from an old life cycle must not change what new rows do; they are marked `legacy`.
- **16.** A test in memory leaves out the start steps that need SQL Server. Name each with its reason; never mark a step as run that did not run.
- **18.** A new handler or provider without its line in `ShippedKinds` and the ratchet baselines turns the tests red. Change them in the same commit.
- **19.** A test loosened to become green hides the fault. A test of the past is removed on purpose, with its reason.
- **21.** A test that builds the expected value with the code under test proves nothing. Give an input and compare the outcome.
- **22.** About 30 engine inputs came without a user and stayed unused. An input comes with the definition that uses it.
- **23.** Module code moved to another place is no progress. It counts when it is deleted.
- **24.** A definition that names module C# is module code in JSON. The lock refuses it.
- **25.** A list kept in C#, or a fifth kind, splits the truth. Everything stands in one of the four kinds.
- **27.** One engine file was reworked again and again. Plan its changes once for the batch.
- **28.** A snapshot recorded without reading it hid 36 write actions shown to every role. Read each changed line: it is meant, or it is a fault.
- **29.** A deleted service took checks with it. List every check, filter, limit and refusal before, and map each to a rule or an input.
- **30.** Deleting the tests of a service took the tests of its rights with it. The refusal without a right and the hidden row are checked over all definitions; make sure the new definition is among them.
- **48.** The name of a module in an engine is refused (`engine-names`). Examples in comments and tests are `shop.*` or `example.*`.
- **61.** A test that skips a name it cannot find is green for nothing. An unknown name fails.
- **63.** The key of a definition as a literal in a service breaks when the module is switched off. The definition gives it as an input.
- **116.** `ShippedDefinitions.Payload("model", key)` gives only the head. For another section read the container, for a generated action ask `Payload("action", key)`.
- **122.** An assertion that compares other types (`int` with `long`, a bare `null`) is red or proves nothing. Compare the same types; `with` works on records only.
- **131.** The store sorts the names of an object, so their order says nothing. Values that read each other (`figures`, `compute`, `add`) go through `RecordSets.InOrder`; a step that needs the old value of a column it also writes is two steps. Tests read the shipped files as the store keeps them (`ShippedDefinitions.AsStored`).
- **133.** A page that looks right on your screen, in your language and with your account proves only that. Such faults stood in `main` for days: a card cut off, a filter box outside the phone, a count closed for a role, an empty chart. The six steps: [chapter 02](02-ui-and-components.md) section 9.

How to run tests: [chapter 05](05-environment-and-commands.md), "Tests".
