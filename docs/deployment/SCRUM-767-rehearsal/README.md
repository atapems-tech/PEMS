# SCRUM-767: release rehearsal by migrator package only

Goal (plan row 767): a recorded run on demo where a form and a page are changed, a menu entry is added and a permission is
granted, **all by migrator package, from the UI, with no build and no deploy**, and then rolled back the same way.
Everything here is synthetic (keys `rehearsal-767*`, module `Rehearsal`); fa and en texts throughout.

## What is in this folder

| File | What it is |
|---|---|
| `source/step1/*.json` | Baseline: form `rehearsal-767-note` (field label "Rehearsal note") and page `rehearsal-767` (heading "Release rehearsal"). |
| `source/step2/*.json` | The rehearsal: the same form with the label changed, the same page with the heading changed, a new menu `rehearsal-767-menu` (one link under Administration, rule `Perm:Rehearsal.View`), a new permission set `rehearsal-767` (permission `Rehearsal.View`, role `Rehearsal.Viewer`, grant of the permission to the role). |
| `source/step3/*.json` | The roll back: the form and the page with their step 1 content again, and the menu item with the rule `Flag:Rehearsal767RolledBack` (a flag no setting turns on, so nobody sees the item). |
| `rehearsal-767-step1/2/3.pems-definitions.json` | The same definitions as definition import files (`pems.definitions/1`, with content hashes). These are what you upload. |
| `make_import_files.py` | Writes the three import files from `source/` (`python make_import_files.py`, standard library only). Run it again after any change to `source/`. |
| `check_rehearsal.py` | Checks the import files with the rules the server applies (content hash, key patterns, menu / form / permission-set rules, fa+en labels, no collision with product keys, step 3 really rolls back). `python check_rehearsal.py` prints `all checks passed`. |

No signed zip is in the repository: a migrator package is signed with the update key, which never leaves the computer of the
owner. So the package is built from these files on the vendor instance, signed with the vendor tool and then run on demo.

## Before you start

- **Check the files** (no build): `python docs/deployment/SCRUM-767-rehearsal/check_rehearsal.py` prints `all checks passed`.
- **Vendor instance**: any installation of ours with the product's definitions. Sign in as **SystemAdmin** (the package builder runs for that role only; the forms also need
  `Definitions.Create`, and publishing in the workbench needs `Definitions.Approve`).
  No menu shows these forms, because they are for us only: `/f/packager-definitions`, `/f/packager-feed`,
  `/f/packager-feed-preview`, `/f/packager-install` and `/f/packager-update`.
- **Demo**: its build holds the public update key (`trusted-update-keys.json`); you are signed in as SystemAdmin.
- **Signing**: each downloaded `*.unsigned.zip` is signed once with `PemsVendorTool sign <file> --key <key file>`
  ([vendor tool](../../../tools/PemsVendorTool/README.md)); the signed `*.zip` is the file for demo.
- **No version is named**: the packages are built with `/f/packager-definitions` (SCRUM-1224), a signed feed with only
  definitions. It changes no schema, fits any installed site, and can be run again.
- **Which build demo runs**: one that contains SCRUM-1223, 1224 and 1273 (a package brings titles, and its definitions stay the
  product's when they are published). The menu entry and the grant take effect with the publish, without a restart.
  This rehearsal does not ask for a deploy: run it when demo next gets main by the normal release.

## Step 1: baseline package

On the **vendor instance**:

1. Open `/f/definition-import`, choose `rehearsal-767-step1.pems-definitions.json`, submit. Expect "Imported as drafts: 2 new, 0 with a new draft; nothing is published."
2. Open `/p/definition-workbench`, find `rehearsal-767-note` (form) and `rehearsal-767` (page); on each, **Validate** then
   **Publish** the draft.
3. Open `/f/packager-definitions`, definitions = `core:form:rehearsal-767-note, core:page:rehearsal-767`. Submit; the browser
   downloads `pems-definitions-<version>.unsigned.zip`. Sign it.

On **demo**:

4. Open `/f/migrator-inspect`, choose the zip. Expect: `Feed: Data feed into the installed database. Package Feed to version <version>, 2 files,
   2 definitions.` and that the definitions become drafts.
5. Open `/f/migrator-run`, choose the zip, switch on the confirmation, submit. You land on `/p/migrator-history`; the new row
   is succeeded, with "Imported as drafts: 2 new, 0 with a new draft; nothing is published."
6. In `/p/definition-workbench`, validate and publish the two drafts.
7. Check: `/p/rehearsal-767` shows the heading "Release rehearsal" / "تمرین انتشار"; `/f/rehearsal-767-note` shows the
   field "Rehearsal note" / "یادداشت تمرین". No menu entry yet.

## Step 2: the rehearsal package

On the **vendor instance**:

1. `/f/definition-import` with `rehearsal-767-step2.pems-definitions.json`. Expect "Imported as drafts: 2 new, 2 with a new draft; ...".
2. In the workbench, validate and publish the four drafts: form `rehearsal-767-note`, page `rehearsal-767`, menu
   `rehearsal-767-menu`, permission set `rehearsal-767`.
3. `/f/packager-definitions`, definitions = `core:form:rehearsal-767-note, core:page:rehearsal-767, core:menu:rehearsal-767-menu, core:permission-set:rehearsal-767`.

On **demo**:

4. `/f/migrator-inspect`: expect `... 4 files, 4 definitions.`
5. `/f/migrator-run` with the confirmation. The history row: "Imported as drafts: 2 new, 2 with a new draft; ...". Then
   validate and publish the four drafts in the workbench, the permission set before the menu.
6. Check, in en and fa (switch the language):
   - **Form**: `/f/rehearsal-767-note` shows "Rehearsal note (changed by package)" / "یادداشت تمرین (تغییر با بسته)".
   - **Page**: `/p/rehearsal-767` shows the heading "Release rehearsal (changed by package)" / "تمرین انتشار (تغییر با بسته)".
   - **Permission**: `/p/roles` lists the role `Rehearsal.Viewer`; its details show `Rehearsal.View` granted.
   - **Menu**: add a synthetic test user (or your own) to `Rehearsal.Viewer`, sign out and in (the roles are read at sign-in):
     Administration shows "Release rehearsal" / "تمرین انتشار", which opens `/p/rehearsal-767`. A user without the permission
     does not see it.
7. Record the run: a screenshot of the `/p/migrator-history` rows and of each check above, attached to SCRUM-767.

## Step 3: roll back by package

On the **vendor instance**:

1. `/f/definition-import` with `rehearsal-767-step3.pems-definitions.json`. Expect "Imported as drafts: 0 new, 3 with a new draft; ...".
2. In the workbench, validate and publish the three drafts (form, page, menu).
3. `/f/packager-definitions`, definitions = `core:form:rehearsal-767-note, core:page:rehearsal-767, core:menu:rehearsal-767-menu`.

On **demo**:

4. `/f/migrator-inspect` (`... 3 files, 3 definitions.`), then `/f/migrator-run` with the confirmation. The history row:
   "Imported as drafts: 0 new, 3 with a new draft; ...". Validate and publish the three drafts in the workbench.
5. Check: the form label and the page heading are the step 1 texts again; the menu entry is gone for every user.
6. The grant: `/p/roles`, role `Rehearsal.Viewer`, switch `Rehearsal.View` off, and take the test user out of the role.
   A package cannot remove a permission or a grant (permission sets are additive by design), and a grant an administrator
   switched off stays off at every start and every later package (the set has no `keepActive`).

### Other ways to roll back (no package)

- **Form and page**: in the demo workbench, open each definition and **Roll back** to the step 1 version. This marks them as
  customised on demo, so a later package keeps the demo version; use it only when the package way is not possible.
- **Menu entry**: `/p/navigation-menu`, hide the item `rehearsal-767`. A shipped item an administrator switched off stays off.
- **Everything at once**: a package of definitions takes no backup, since it changes no schema. Take one before the run when a full
  rollback must be possible.

Packages never delete: the permission, the role and the definitions stay in the tables after a rollback (inactive, hidden or
back to their first content as above). They are synthetic and harmless.

## Known gaps found by the rehearsal

- **Fixed in the SCRUM-767 PR**: (1) a feed package that shipped definitions dropped them (Detect accepts a feed with
  definitions only, but only the data sets were applied); (2) permission sets, record tables, reference data, workflows,
  help articles and the sidebar items of menu definitions were applied only at application start, so a package's grant
  or menu entry needed a restart.
- **Fixed later**: a title comes with the package and applies when its draft is published (SCRUM-1223); a package of definitions
  needs no version (SCRUM-1224, `/f/packager-definitions`); since SCRUM-1272 the definitions arrive as drafts, and what the
  vendor signed stays the product's when they are published (SCRUM-1273).
