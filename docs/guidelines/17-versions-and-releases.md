# 17. Versions and releases

Which number goes up when, how a release is made, and how a repair reaches a version that is already in use. The forms and names behind it (signed list, update file, folders, states): [ADR-0018](../../plan/adr/0018-versions-and-one-file-update.md).

## 1. The two numbers

| Number | Form | Its one place |
|---|---|---|
| **Product** | `YYYY.M.PATCH`, for example `2027.1.0`, no leading zeros | `Version` in `Directory.Build.props`; the program reads it with `ProductBuild` |
| **Module** | three numbers, for example `1.4.2` | `release.version` in `module/core/<module>.json` |

The product is the core with all modules in the versions that were released together. A module has its own number, because a client may have a part of them.

**When which number goes up**

| Number | Goes up when | The numbers after it |
|---|---|---|
| product `YYYY.M` | a new line is released; it is the year and the month of the release | `PATCH` starts at 0 |
| product `PATCH` | the line gets repairs, never something new | |
| module, first | it no longer fits the core versions it fitted before, or a client has to do something by hand | both start at 0 |
| module, second | something new: a field, page, report, action or right | the third starts at 0 |
| module, third | only repairs and texts | |

- A module goes up **once for each release**, however many changes it has, by the largest of them. `python tools/definitions/module_versions.py` names the modules that changed since the last tag and did not go up; `score.py --ready` runs it.
- `release.fits` says from which core version the module works, and up to which when that is known. A module outside its range is refused, with the range in the message.
- `release.changes` says in fa and en, in one or two sentences, what a user of the module notices.
- A version is never changed or used again after its release, also not when it is faulty. The repair is the next number.

## 2. A release

1. Everything that goes in is in `main`, and the checks of [chapter 05](05-environment-and-commands.md) are green.
2. Set `Version`, and `release` of the changed modules, in one pull request.
3. For a new line make the branch `release/YYYY.M` from that commit.
4. Bring that commit to the branch `production`, only when the owner says so. The push makes the release (`.github/workflows/release.yml`): it sets the tag `vYYYY.M.PATCH`, builds, and keeps the result as a draft that only people with write access to the repository see. Nothing is deployed. A version whose tag stands on another commit is refused: take the next number.
5. `tools/release/Release.ps1 -Version <version>` builds it **once**: program, unsigned list, symbols, notices, and an installer to try. The same script works without GitHub, on an own computer: set the tag by hand first; without a tag it is a trial. A repair of an older line (section 3) is built this way, because `production` goes only forward. It stops at a red check, at a file nobody expects (`ALLOWED` in `release_list.py`) and at a find of the scan (`scan.py`): a secret, an internal address, the name of a computer, account or server.
6. The owner takes the result into the library with the vendor tool, which signs the list with the signing key. The key is on the owner's computer only, never in GitHub; how it is made and kept: [the signing key](../process/KEY_MANAGEMENT.md). The installer that is handed out is made after that (`Release.ps1 -Version <version> -SetupOnly`), because it carries the signed list, and is added to the version there. The steps: [vendor tool](../../tools/PemsVendorTool/README.md#library-of-versions).
7. Add the release with its `version` to `deploy/db/supported-releases.json`, so that the upgrade from it is tested from now on.

**A client with Docker** gets an image of the same tag instead of the installer, and an update is the next image: [DOCKER_INSTALL.md](../deployment/DOCKER_INSTALL.md). An update by one file is for Windows only.

Installers and update files are put together from the library. A version is not built a second time, not for a client and not for a pair of versions.

**The list of changes** of a release is made from the subjects of the commits since the last tag, grouped by issue (`python tools/release/changes.py`). Nobody writes it by hand, so a subject says what a user or developer notices.

**Components of others**: [the table](../process/THIRD_PARTY_COMPONENTS.md) with licence and decision, and `THIRD-PARTY-NOTICES.txt`, which ships with the program. Both are written by `python tools/release/notices.py`; run it after a package or a library of the browser changed. `score.py --ready` and the release check it. A licence nobody decided about stops it.

Staging and demo are not part of this: they are merged only when the owner says so.

## 3. Repairs of a version in use

- **First in `main`, then back.** The repair is made and merged in `main`; the same commit is brought to the release branch with `git cherry-pick -x`. Only a fault that is no longer in `main` is repaired on the branch alone, and the commit says so.
- **Only repairs** go on `release/YYYY.M`: no new function, no new setting, no clean-up. A migration only if the repair cannot do without it; it is written so that it does nothing where `main` already brought it.
- It is released as the next `PATCH` of its line, by the same steps as above.
- **No branch, file or condition for one client.** What a client has of their own is definitions in their database and settings in their data folder; both survive an update. A wish of one client becomes a setting or a definition for all.

## 4. The end of a version

- The newest three lines get repairs. An older one gets none: its clients update.
- A version stays in the library for ever, and in its second copy, so that an installation can be repaired and a way back exists.
- `oldestOrigin` in the list is the oldest version that may go to this one in one step. It is the oldest `version` in `deploy/db/supported-releases.json`, so it goes up only when the upgrade from it is no longer tested. An older installation goes over the version in between.
- An older version over a newer one is refused. Only the way back of an update goes back, with the backup.

## 5. What an update may bring, and how it ends

- **Program, definitions and rows of the product's own lists, nothing else.** The list is `shipped-content.json`; a new list of the product is added there, a table of users never. The release stops when a file has more.
- **A migration only adds** ([chapter 01](01-engineering-standards.md)), so that the version before still opens the database. Taking away comes one version later at the earliest.
- **Nothing is ignored or settled by itself.** A failed check or a conflict stops the update before anything changed, and the client sends the `.pemsreport`. Choose in the vendor tool (*Reports*), make the file for this installation (*Updates*); its version stays. A fault of the program needs the next `PATCH`.
- **The way back stays open 72 hours** (`Updates:WayBackHours`) on the page of the update. Ask a client to work with the new version in that time.

## 6. Parts that come later

A list names its parts with a kind. Today these are `core` and `module`. A separate front end (`front`), files on a network of their own (`static`) or an interface (`api`) is one more kind in the same list: own version, the core versions it fits, own files. The rules of this page hold for it unchanged, so nothing here assumes that all parts lie in one folder or are updated on one day.
