# Installing PEMS at a client

What the server and the database need, where the files lie, and how an older installation moves into the one data folder.
Without the installer, the steps of [DEPLOYMENT_README.md](DEPLOYMENT_README.md) put the program in its place.

## With the installer

`PEMS-Setup-<version>.exe` shows the licence agreement first; it can be accepted when it was read to its end. Then it asks, in Persian or English, for the program folder, the data folder, the database, the address and the certificate. **Test** tries
the database at once, and before anything is changed the whole server is checked. Then it copies the program to `versions\<version>`, makes the Windows service
`PEMS` with an account of its own (`NT SERVICE\PEMS`), gives this account the data folder and the key of the installation and nobody else, opens the port when you want it, starts the program
and waits until it is ready. A second, small service, `PEMS-Updater`, runs as Windows itself: it alone may write the program folder, puts a signed new version
beside the running one, changes over, and changes back when the new one does not start. It knows no database. Each step is shown with its number while it works, and the last page is a report: the address, the folders, the log and the licence key to send to the supplier, or, when it stopped, the reason, how the server stands and what to do next. When a step fails, the steps before it are taken back.

| Question | Good to know |
|---|---|
| Database | With the Windows account of the service, whoever installs needs the right to make a login and a database on that SQL Server. A SQL Server on another machine sees the account of this machine (`DOMAIN\MACHINE$`); without a domain take an account of SQL Server. |
| Certificate | Your own file (`.pfx`), or one made here for five years. Install the public part of a made one, `settings\server.cer`, as a trusted root on the computers of the users; passkeys work only then. |
| Port | 443, or another one, which then belongs to the address people type. |

Started again, the installer of the same version **repairs**: files, service and rights, not your settings and data. **Remove** is in the list of programs of
Windows; it leaves the data folder and the database and says where they are. The log is `logs\install.log` in the data folder.

### A test installation beside the real one

On a server that has PEMS, the installer lists the installations and asks: repair one of them, or make one more with its own name (`PEMS-Test` is proposed). The
new one has its own folders, service, database (`PEMSDB_Test`), licence key and a free port from 8443 on; the port and the database can be changed on their pages,
but nothing another installation has is taken. One that is **for tests only** says so in its service, in the start menu and in the title of every page. It is licensed
by itself. A new version is never installed here: each installation is updated on its own page. In an answers file the lines are `Install__Instance=PEMS-Test` and
`Install__Test=yes`, and the call has `/INSTANCE=PEMS-Test`.

## Updating an installed program

The supplier sends one file, `pems-<from>-<to>.pemsupdate`. The system administrator opens **Checks of the server > Update of PEMS** (`/updates`) and

1. sends the file. The new version is put beside the running one and tries itself on a copy of the database. Everybody goes on working. One table shows every check with yes or no and, for a no, what to do.
   **Check again** repeats them.
2. when every line is right, reads what the version brings and begins: now, or at a time, confirmed with the own passkey as for a restore
   (without one: My Account, add a passkey first). All users get a notice.
3. waits. PEMS closes, makes a backup, changes over and opens again by itself. If the new version does not open, the version before it and its data come back, and the page says why.

The page names the day up to which the licence covers new versions, before a file is sent. After that day PEMS runs on as it is, but takes no newer version, except
a security repair the supplier marked as free.

Afterwards open **Versions and updates** and send the supplier the **Report for the supplier** (`.pemsreport`): it says what runs here and how the update ended, and
names no person. The page lists the version of every module and everything that was installed.

**When a line is not right,** nothing was changed. Download the **Report for the supplier** on the same page and send it. It names every fault, and every form or list that you and the supplier both changed. The
supplier sends a corrected file; upload it like the first. An installation that stops writes the same report beside its log and names it on its last page.

**Back to the version before.** For 72 hours after an update (`Updates__WayBackHours`; 0 offers none) the page has this button, confirmed with the passkey. Usually everything entered since stays. When the trial showed that the
version before cannot open the changed database, the page says so first and names how many records would be lost; a backup of now is made in any case. Afterwards the next update is possible as before.

Only the file from the installed version is taken; another one is refused with the version that comes first. Two versions stay on the disk.

**When the page stays closed** and says that the state before is not back either: nothing is lost, the backup `BeforeUpdate` is in the folder `backups`. The reason is the field
`detail` in `updates\state.json` of the data folder, and the log of the program names it too. Put it right and start the service `PEMS` again: it brings the backup back once more.
Most often a drive is full: the way back makes a backup of its own first, so it needs free space as large as the database. Make room, but not by deleting in `backups`. The other usual
reason is that the service account does not own the database. By hand it goes as in [Backup and restore](BACKUP_AND_RESTORE.md). `PEMS-Updater` writes its log to the event log of Windows.

### Without pages

Write the answers in a file, one per line, then start the installer as an administrator. What you leave out has the value of the pages; only the first line has to be there: it says that you accept the licence agreement.

```
Install__Agreement=accepted
Data__Directory=D:\PEMS-data
Install__Address=https://pems.example.com
Install__Port=443
Install__Certificate=own
Install__CertificateFile=D:\cert\pems.pfx
Install__CertificatePassword=<password>
Install__Firewall=yes
Install__DatabaseServer=.\SQLEXPRESS
Install__DatabaseName=PEMSDB
```

```powershell
Start-Process -Wait .\PEMS-Setup-1.2.3.exe -ArgumentList '/S', '/ANSWERS=C:\answers.env', '/D=D:\PEMS'
```

Add `Install__DatabaseUser` and `Install__DatabasePassword` for an account of SQL Server. Delete the file afterwards: it can hold passwords. The program does the
same without the installer: `PEMS.Web.exe install --answers C:\answers.env`, also with `repair` and `remove`.

### Making the installer

`deploy/installer/Build-Installer.ps1 -Version 1.2.3 -ProgramFolder <finished program> -OutFile <folder>\PEMS-Setup-1.2.3.exe` needs NSIS 3 on the machine that
builds. The licence agreement is `agreement.fa.txt` and `agreement.en.txt` in
`PEMS.Web/wwwroot/agreement`; change both together and raise the version in their first lines. An installation keeps which version was accepted and when in its settings,
and the page *Licence* shows it. It is a note for the people there: nothing checks it and it is sent to nobody.

## The two folders

| Folder | Who writes it | Holds |
|---|---|---|
| program folder | the installer and the updater only | the program, replaced as a whole by an update |
| data folder, `Data__Directory` | the program | `settings`, `secrets`, `uploads`, `keys`, `seal`, `logs`, `backups`, `updates` ([env/README.md](../../env/README.md)) |

Nothing of the client stands in the program folder. Back up the data folder and the database together. Only the account of the program and the administrators of
the server may read `secrets`, `keys` and `seal`.

## The database

| Point | Needed | Below it |
|---|---|---|
| Version | SQL Server 2019 (15.x) or newer, any edition | the install and the update are refused, nothing is changed |
| Collation | `Persian_100_CI_AS` | another one without regard to case works, but does not sort Persian letters in their order; one that regards case is refused |
| Compatibility level | 130 or higher | refused |
| Login | owner of its own database, and nothing else on the server; `db_owner` is enough for the work itself, but not for a restore | each missing right is named before the first table |
| A second database | `<name>_update_trial`, owned by the same login. It is empty, but while an update is tried or a backup is read back | no update by file begins, and no backup is restored from the page ([BACKUP_AND_RESTORE.md](BACKUP_AND_RESTORE.md)) |

**Why this collation.** It knows the order of the Persian letters, takes `Admin` and `admin` for one name as the program does, and sorts English as usual. The
program uses it when it makes the database itself. The collation of a database that holds data is not changed.

**The login.** Best is the Windows account of the service: no password stands in a file. Second is a login of the SQL Server, with its password in `secrets`.

```sql
CREATE DATABASE [pems] COLLATE Persian_100_CI_AS;
CREATE DATABASE [pems_update_trial];
CREATE LOGIN [NT SERVICE\PEMS] FROM WINDOWS;        -- or: CREATE LOGIN [pems] WITH PASSWORD = '...';
ALTER AUTHORIZATION ON DATABASE::[pems] TO [NT SERVICE\PEMS];
ALTER AUTHORIZATION ON DATABASE::[pems_update_trial] TO [NT SERVICE\PEMS];
```

An owner may restore into its database, and only into that one. So the program can go back after an update that failed, and try the next one in the second
database first, without a right on the other databases of the server. The installer does all this when the service signs in to the database itself. The name
of the second one is the name of the first one with `_update_trial`; its drive needs room for the rows once more.

**The free edition (Express)** is enough for a small installation. Its limits: one database of at most 10 GB up to SQL Server 2022 and 50 GB from SQL Server
2025, about 1.4 GB of memory for data, 4 cores. Uploaded files are not in the database. Source: Microsoft, "Editions and supported features of SQL Server",
[2022](https://learn.microsoft.com/sql/sql-server/editions-and-components-of-sql-server-2022) and
[2025](https://learn.microsoft.com/sql/sql-server/editions-and-components-of-sql-server-2025), read on 2027-01-01.

## Check the server first

This looks at the server, the database, the folders, the network and the clocks, and changes nothing. The answers file holds settings, one per line, as the
settings files do; without one the settings that are there are checked.

```powershell
@'
Data__Directory=D:\PEMS-data
ConnectionStrings__PEMSConnection=Server=.;Database=pems;Integrated Security=true;TrustServerCertificate=true
urls=https://*:443
Fido2__Origins__0=https://pems.example.com
'@ | Set-Content answers.env -Encoding utf8
.\PEMS.Web.exe check answers.env
.\PEMS.Web.exe check --json answers.env   # the same for a program, in both languages
```

Each line is good, a note (it works, but you should know) or a stop, with what to do. The program ends with 0 when nothing stops, with 1 when something does, and
with 2 when it cannot read the answers. Delete the file afterwards when it holds a password. Later the same list stands in the program: System Monitoring, Checks
of the server; it can be printed.

## The first start

Start the program and open its address: the page shows how far it is and opens by itself. A first start makes the tables and the definitions; this takes a few
minutes. When the page says that PEMS could not start, the reason stands in the newest file of `logs`, and on the server itself in:

```powershell
curl.exe http://localhost:<port>/health/ready
```

### The first administrator

There is no default password. While the database has no user, every address leads to `/setup`, one page with one button:

1. Copy the licence key it shows (the last page of the installer shows the same one) and send it to your supplier. The key stays the same, so the page can be closed.
2. With the licence file you get back, open the page again. Give the file, a user name, an e-mail address and a password.

Both are made together or not at all: a refused file says why and leaves no account. Afterwards the page does not exist any more. After five refused files it waits
ten minutes. Each attempt stands in Security Events.

A program that checks no licence (development, demo, staging) asks for a setup code in place of the file. Each start makes a new one in `secrets\setup-code.txt` of the
data folder (`App_Data\setup-code.txt` of the program without one); only administrators of the server can read it.

With `Seed__Admin__Password` in the secrets file the program makes the administrator itself and asks for a new password at the first sign-in.

### The steps after it

The administrator is signed in and led on: the general settings, and a passkey and recovery codes for the own account.
Each step can be left for later; the home page leads back to the first one that is left, also after a new start.

The general settings are the address people type, which passkeys need, and the mail server. They are saved in `settings\installation.env` and
`secrets\installation.secrets.env` of the data folder and count from the next start of the service on. Later they are on **Checks of the server >
Settings of the server**. Dates and times follow the time zone of Windows.

### After an error

Put the reason right and start the program again; every step can be repeated. Windows can run it as a service: `PEMS.Web.exe` tells Windows when it runs and when
it has stopped.

## Moving an older installation into a data folder

One step, with the program stopped. Put in your own three values; the old files stay where they are until you delete them yourself.

```powershell
$program = 'D:\PEMS\app'; $data = 'D:\PEMS-data'; $name = 'production'   # $name is the value of PEMS_ENV
New-Item -ItemType Directory -Force "$data\settings", "$data\secrets" | Out-Null
Copy-Item "$program\env\$name.env" "$data\settings\"
if (Test-Path "$program\env\$name.secrets.env") { Copy-Item "$program\env\$name.secrets.env" "$data\secrets\" }
foreach ($move in @("$program\filestore", 'uploads'), @("$program\wwwroot\uploads", 'uploads'), @("$program\logs", 'logs'), @("$env:ProgramData\PEMS\seal", 'seal')) {
    if (Test-Path $move[0]) { robocopy $move[0] "$data\$($move[1])" /E /NFL /NDL /NJH }
}
```

Then:

1. Give the account of the program the right to change the data folder.
2. Set the environment variable `Data__Directory` to the folder (on IIS in `web.config`, for a service in its settings) and start the program.
3. Open a document, a profile photo and a drawn signature that were uploaded before.

Everybody signs in once more, because the keys of the cookies are new. If `Uploads__Store`, `Serilog__File__Path` or `Licensing__SealDirectory` held a full
path before, it still holds: copy from there, or leave it.
