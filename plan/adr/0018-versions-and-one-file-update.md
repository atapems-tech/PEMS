# ADR-0018: A version is built once; installing and updating take built files, checked, tried on a copy and able to go back

- **Status:** Accepted
- **Date:** 2027-01-01
- **Decided by:** Hamid Maleki (owner), 1 January 2027, in the plan of Sprint 3 (SCRUM-1573); the forms and names below follow from it. 2 January 2027: what a file may bring, one list of checks, one report, the way back after an update (SCRUM-1592 to 1594)
- **Plan rows:** SCRUM-1585; used by SCRUM-1579, 276, 287, 278, 300, 1576, 1577, 1578, 1584, 189
- **Sources:** SCRUM-1573 (decisions), SCRUM-1585 (tools), ADR-0003 (code-first database), ADR-0005 (licensing)

## Context

A client installs and updates PEMS without us, without a build and without internet. Today no version number exists, the release script signs nothing, and an update replaces files by hand. The data of the client must never be lost.

## Decision

We build a version **once**, at its release, and keep it unchanged in the **library**. An installer or an update file is only put together from the library. An update is **one signed file**, uploaded in the admin area, tried on a copy of the database first; it runs completely or not at all.

### The flow

```text
 our side                                                 client, no internet
 tag vYYYY.M.PATCH -> one build -> version + signed list  installer -> licence file + administrator, one page
                         |                                      |
                         v                                      v
                      library --- origin + target ---> update file -> upload in the admin area
                                  (no build)                    |
   1 check the file   2 unpack beside   3 try on a copy of the database   4 backup   5 switch   6 check
                         any fault in 1 to 3: nothing was changed            any fault in 4 to 6: the old
                                                                              version and the backup come back
```

### Versions

- **Product:** `YYYY.M.PATCH`, for example `2027.1.0`, without leading zeros, so that it compares as numbers. One place holds it, `Version` in `Directory.Build.props`; the tag is `v` and the same text.
- **Commit and date** are written into the program by the build. The date is the date of the commit: the same source gives the same program, and a later build of an old source does not become newer. One class reads them, `ProductBuild`.
- **Part:** name, kind, own version of three numbers, and the core versions it fits. Kinds are `core` and `module`; a separate front end (`front`), static files (`static`) or interface (`api`) is later one more kind, not a new form.

### The signed list, one form for version, installer, update file and installed program

`pems-list.json` is the envelope of the licence files (`SignedFile`: Ed25519, key name, prefix of its own `PEMS-LIST-V1`). Its content, form number 2:

| Field | Meaning |
|---|---|
| `kind` | what it is: `version` (a release), or a package: `install`, `update`, `feed`, `definitions` |
| `product`, `tag`, `commit`, `buildDate` | what it is and where it came from |
| `parts` | name, kind, version, `fits` (core from, core to) |
| `files` | path, size, SHA-256, part |
| `migrations` | the ordered names |
| `oldestOrigin` | the oldest version that may go to this one in one step |
| `changes` | short text in fa and en; the Jira keys |
| `from` | only in an update file: the origin version and the SHA-256 of its list |
| `decisions` | only in an update file made for one installation: what was chosen for each conflict it reported |
| `definitions`, `dataSets` | only in a package of definitions or rows: what it brings |

- The signature covers the whole list, never single files. A file that is missing, changed or not listed refuses the whole.
- **The update file** `pems-<from>-<to>.pemsupdate` is a zip: the list of the target with `from`, and below `files/` only the files that are new or changed, whole. The list names **all** files of the target, so the new folder is checked completely.
- A package that only brings rows or definitions is the same zip without program files.
- **No data of users travels in a file.** An update brings the program, definitions and the rows of the product's own lists, nothing else: no row of another table, no upload, setting, secret or person. One list names what is the product's (`shipped-content.json`, read by `ShippedContent`); the tool of the supplier, the release and the client each refuse a file that has more.
- One key of the supplier signs licences, versions, updates and packages (SCRUM-1596; until 2 January 2027 there were two). Each kind of file has its own prefix in what is signed, so none stands in for another. The trusted keys have names: an update signed with the old key may bring a new one.
- An older version than the installed one is refused; only the way back goes back.

### Folders

```text
program folder   versions\2027.1.0\...   versions\2027.2.0\...   (written by the updater only)
data folder      settings  secrets  uploads  keys  seal  logs  backups  updates
```

One setting names the data folder (`Data__Directory`); the single paths follow from it. No file of the client stands in the program folder.

### Who does what

- **The program** (Windows service, own account without rights on the server) checks the upload, runs the trial, makes the backup and brings it back. It alone knows the database.
- **The updater** (small second Windows service, allowed to write the program folder) checks the signature itself again, unpacks beside the old version, points the service to the other folder, waits for the answer and points back. It takes no command but the name of a file in `updates`, and knows no database.
- They speak through one state file in `updates`, so a cut of the power is taken up where it stopped.

### States of an update

| State | Meaning | Next |
|---|---|---|
| `uploaded` | the file is there | `checked`, `refused` |
| `checked` | signature, origin, licence, parts, room on the disk are right | `tried`, `refused` |
| `tried` | the new version ran on a restored copy; rows and values compared, nothing lost | `saved`, `refused` |
| `saved` | nobody works in the program, the backup was written and read back | `switched` |
| `switched` | the service starts the new version, closed for users | `done`, `goingBack` |
| `done` | tables, definitions, rows and version answer as expected; open for users | |
| `goingBack` | old folder and backup together, never one of them alone | `wentBack`, `needsHelp` |
| `refused`, `wentBack` | nothing of the update is left; the reason in plain words | |
| `needsHelp` | the way back failed too: closed, with the steps to follow | |

Users come in only after `done`, so a way back by itself never loses their work.

### Every check first, then one report

- **All checks stand on one list and all of them run to the end**; a fault never hides the next. What could not be looked at because of another fault says so. An update begins only when every line is right.
- **A conflict is a fault.** What only the client or only the product changed is merged as always. A part that both changed is a conflict: nothing is chosen for the client, nothing is left out in silence.
- **The client sends one file**, the `.pemsreport`, also after an update that went back and after an installation that stopped. It holds versions, checks, faults with their technical lines, and each conflict with its three sides; no records, no values of them, no people, no passwords. Of rows only the names of the fields are told.
- **The supplier answers with a file for this installation.** For each conflict the client's part, the product's or an edited one is chosen in the vendor tool; the choices stand in the signed list, and the version stays the same. A fault of the program is repaired in the next `PATCH`.
- At the client all checks run again. A choice counts only while the client's part is still the one that was reported.

### The way back after an update

The page offers **Back to the version before** for 72 hours (`Updates:WayBackHours`), with the passkey and a notice to all users.

- **Without a loss, the usual case.** A new version only adds to the database, so the version before opens it as it is. The trial proves it: after the new version ran on the copy, the version before starts on the same copy, and the result is kept. What was entered since the update stays.
- **With a loss, only when that was not proved.** The page names how many records of each kind were added and changed since, asks clearly, makes a backup of now and brings back the one from before the update.
- An older program opens a newer database only with the pass of this way back (`WayBackPass`), never by itself. It writes down which migrations stand; the next update runs none of them twice.
- The backup from before, the folder of the version before and the backup of now stay at least as long as the button, whatever the rule for cleaning says.

### Safe database

Migrations run at the start, once each, and never delete data: a table or column that goes is kept under another name or as a copy. **A migration only adds**; a new column may be empty or has a default of the database, and what is no longer used goes one version later at the earliest. `tools/definitions/migrations.py` refuses anything else, or takes the reason in the file, and then that version has no easy way back. An older program on a newer database changes nothing.

### Tools, all free for commercial use

| Purpose | Chosen | Licence | Not chosen |
|---|---|---|---|
| First installation, repair, removal | NSIS, tried first with Persian text | zlib | Inno Setup: its makers ask companies to buy. WiX: yearly fee for companies |
| Update | own small updater | | Velopack: for desktop programs, no services |
| Windows service | Microsoft.Extensions.Hosting.WindowsServices | MIT | |
| Version in the program | one property and one build step | | Nerdbank.GitVersioning: works out the number from the history, needs the whole history in each build and does not fit `YYYY.M.PATCH` with one typed place |
| Signature | BouncyCastle, Ed25519, as for licences | MIT | a second method beside it; the ECDSA key of today's packages goes |
| Smaller files | only changed files, whole | | Octodiff (Apache 2.0): later, when a file gets too large |
| Tables of the platform | EF Core migrations | MIT | |

**Libraries in the product** (from their packages, 2027-01-01; the full list is SCRUM-141): MIT, Apache 2.0, BSD or MS-PL, all free. Two to know:

- **QuestPDF** is free (MIT) only for a company with less than 1 million USD revenue in a year, by its makers' text; above that it has to be bought. The one place that uses it is the PDF engine.
- **Hangfire** Core is LGPL 3: free also in a sold product; its notice ships and its files stay separate files.

## Alternatives considered

| Option | Why it was not chosen |
|---|---|
| A build for each client or each pair of versions | the same version would not be the same bytes twice |
| Unpack over the running folder | a cut leaves half an installation; settings of the client are overwritten |
| The program updates its own folder | its account could then write programs: one fault in the web part would own the server |
| A way back of the files only | the older program does not fit the newer tables |
| The older one of two conflicting parts wins by a rule | the client would lose work, or a repair, without being told |
| Down migrations as the way back | they are not tried with real data; the backup is |

## Consequences

- Good: what runs at a client is byte for byte what was tested; each state is known after a cut.
- Cost: a conflict needs an answer of the supplier before the update runs; room for two versions and two copies of the database; the program is closed from `saved` to `done`.
- A signature of the Windows kind is not bought now: Windows shows "unknown publisher" at the installer.
- In Docker the image is the version; the same list, trial, backup and way back of the database apply (SCRUM-191).
- It replaces the text about the form of packages in guideline 04 section 7 and the steps of the release in `deploy/Build-Package.ps1` as they are rebuilt by SCRUM-287, 279 and 16.
