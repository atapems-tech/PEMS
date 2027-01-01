# Installing PEMS at a client

What the server and the database need, where the files lie, and how an older installation moves into the one data folder.
The installer itself is not ready yet (SCRUM-186); until then the steps of [DEPLOYMENT_README.md](DEPLOYMENT_README.md) put the program in its place.

## The two folders

| Folder | Who writes it | Holds |
|---|---|---|
| program folder | the installer and the updater only | the program, replaced as a whole by an update |
| data folder, `Data__Directory` | the program | `settings`, `secrets`, `uploads`, `keys`, `seal`, `logs`, `backups`, `updates` ([env/README.md](../../env/README.md)) |

Nothing of the client stands in the program folder. Back up the data folder and the database together. Only the account of the program and the administrators of
the server may read `secrets`, `keys` and `seal`.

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
