# Licence acceptance

Done once before the first sale, and again when a version changed the licence. Everything is done on the two pages people use: *Licence* in PEMS, and the
[vendor tool](../../tools/PemsVendorTool/README.md). It needs a built version, two test servers (or virtual machines), and the signing key
([KEY_MANAGEMENT.md](KEY_MANAGEMENT.md)). Copy the table into the Jira issue and write the day and *yes* or what was seen behind each line.

The last column names the test that proves the same without people (`PEMS.Tests/Licensing`). Run them first:
`dotnet test PEMS.Tests --filter "FullyQualifiedName~PEMS.Tests.Licensing"`. They use hardware and a clock that are played; only this table shows the real ones.

| # | Do | Must be seen | Proven by |
|---|---|---|---|
| 1 | Install PEMS new and open its address | The last page of the installer and the setup page show the same licence key, with a button to copy it. Every other page leads back to the setup page; no code is asked | `FirstAdministratorTests` |
| 2 | Vendor tool, *Issue*: paste the key, name the client, *term*, last day in 20 days, make the file | The file is offered. *Ledger* has one row with the same installation and machine as the page of PEMS | `LicenceLifeTests` |
| 3 | On the setup page give the file of another installation, then the own file with one sign changed, then the own file, with a user name and a password | The first two are refused with a reason and no user is there. With the third the program opens at once, and the setup page is not found any more. On *Licence* kind, last day and days left are right, and the agreement with its day | `FirstAdministratorTests`, `UploadOpensTests`, `LicenceLifeTests` |
| 4 | Paste the same key into *Issue* again | The same file is offered again; *Ledger* still has one row | `LicenceLifeTests`, `VendorToolTests` |
| 5 | Upload a file of the second server, then the own file with one sign changed in a text editor | Both are refused with a reason; the licence in use stays | `ActivationFlowTests` |
| 6 | Sign in as an administrator now that fewer than 30 days are left | A message names the last day | `LicenceReminderTests` |
| 7 | Wait until the last day is over (take a licence that ends today) | Everything can be read, nothing saved; *Licence* stays open | `ActivationFlowTests`, `SurfaceAndPackageTests` |
| 8 | Copy the key that stands there now, make a licence with a later day, upload it | The form in *Issue* began with the last licence. PEMS works again; the old row says *superseded* | `LicenceLifeTests` |
| 9 | Start the program again, then the server. With Docker also `docker compose up -d --force-recreate pems-web` | The licence is there as before | `SealTests`; the container only here |
| 10 | Make a licence without one module, upload it | That module is gone from the menu, and back with a licence that names it | `LicensedModulesTests` |
| 11 | Restore a backup from the page *Backups* | The licence stays as it is | `SealTests` |
| 12 | Restore an older database by hand | *Licence* says that an older one came back; the program goes on for 72 hours. A licence for the new key ends the message | `ActivationFlowTests` |
| 13 | On a test server set the clock back by 30 days and start the program | The last day does not move, and *Licence* names the clock | `ActivationFlowTests` |
| 14 | Bring the installation to the second server | Only reading. The key asks for a move; with its licence the program opens, and *Ledger* counts one transfer. Switch the old server off | `LicenceLifeTests`; real hardware only here |
| 15 | On a virtual machine take away or add a network card | The program goes on, at most with a note | `FingerprintTests`, `ActivationFlowTests` |
| 16 | *Ledger*: withdraw the licence, with a reason | The row says *revoked*, *Audit* has the reason, and a key that follows this licence gets no new one | `LicenceLifeTests`, `VendorToolTests` |
| 17 | *Import*: take in a licence that was made before the ledger, then paste a renewal key of that installation | The row says it was imported, and *Issue* begins with its values | `LicenceLifeTests`, `VendorToolTests` |

**Accepted** when every line says *yes* for one server with Windows, and for one with Docker when a client uses it. Version, servers, day and name stand below the
table in Jira. What was seen otherwise becomes a bug there, and the line is done again after its repair.
