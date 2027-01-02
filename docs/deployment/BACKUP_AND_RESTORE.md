# Backup and restore

For an installation with a data folder (`Data__Directory`, [env/README.md](../../env/README.md)). Without one only the backup before an update is made
([CODE_FIRST_DATABASE.md](CODE_FIRST_DATABASE.md), Rollback), and the backup of the database server is the work of its administrator.

## What a backup is

A folder below `backups` in the data folder, named by its moment (UTC). Everything in it is of one moment:

| File | Holds |
|---|---|
| `database.bak` | the database, a full copy that does not disturb the backup chain of the server |
| `data.zip` | `settings`, `secrets`, `uploads`, `keys` and `logs`, and the folder of `Uploads__Store` when it lies elsewhere |
| `backup.json` | version, time, who asked, sizes, checksums, and where the database file lies when it is not here |

Not in it: the seal of the licence, which belongs to the machine, and the folders `backups` and `updates`.

The zip holds the secrets of the installation. Only the administrators and the account of the program may read it; keep every copy as safely, or encrypt the
backups with a password.

**Where the database file goes.** SQL Server writes it with its own account. When `Database__BackupDirectory` is set, it goes there. Else it goes beside the
description if SQL Server runs on this machine and may write there, else to its own backup folder. The list shows the path. To keep everything in one
place, give the account of SQL Server the right to change `backups`:

```powershell
icacls D:\PEMS-data\backups /grant "NT SERVICE\MSSQLSERVER:(OI)(CI)M"
```

**When it counts as good.** SQL Server reads the file again (`RESTORE VERIFYONLY WITH CHECKSUM`), and the zip is compared with its checksum. A login without
the right to ask for that restores it into the trial database instead ([INSTALL_GUIDE.md](INSTALL_GUIDE.md), The database). Without one the state is "Not
read back".

## With a password

On the page press *Password of the backups*. From the next backup on both files are encrypted, and their names end with `.enc`. The administrator needs a
passkey for it.

- **A lost password makes these backups useless.** Nobody can open them, the maker of PEMS neither. Keep it in a safe place outside this server.
- Each backup opens with the password it was made with. A new password does not change the ones that are there, and without one they stay open.
- Nobody has to type it for the daily backup. It is asked for at a restore.
- The backups PEMS makes before an update and before a restore come back without it, but only on this server: their key lies beside the seal, which is in no
  backup. Elsewhere they need the password.
- The program has to read and delete what SQL Server wrote. When it may not, the backup fails and says so: give SQL Server the right to write into `backups`,
  as above.

How: a key of its own for each backup, AES-256 (CBC) with HMAC-SHA256 over the result. That key is kept encrypted with RSA (3072 bits, OAEP), and the private
half of the pair with the password (PKCS #8, PBKDF2 with SHA-256, 600,000 rounds). All of it is the cryptography of .NET. The password itself is stored
nowhere and stands in no log.

## Every day

The page **System administration > Backups** (`/p/backups`), only for the system administrator: make one now, the plan, the list, restore.

| Setting | Meaning |
|---|---|
| `Backup__DailyAt` | time of the server, such as `02:30`; empty: no backup by itself |
| `Backup__KeepCount`, `Backup__KeepDays` | at most so many are kept, none longer than so many days |

The newest good backup always stays. One made before an update stays until the next update is done, and one made before going back to the version before as long as that way back is offered (`Updates__WayBackHours`). A database file the program may not delete stays;
the log names it.

**Copy `backups` to another machine every day**, with the database files when they lie elsewhere. A backup on the same drive is lost with it.

## Restoring from the page

1. The login of the program must own its database; `db_owner` is not enough, and the page says so. The installer does it. By hand:
   [INSTALL_GUIDE.md](INSTALL_GUIDE.md), The database.
2. The administrator needs a passkey (page *Manage Passkeys*): it is asked for at the restore.
3. On the page press *Restore* in the row, confirm, and use the passkey. An encrypted backup also asks for its password.

The program then closes for everybody, makes a fresh backup of now, restores the database and the folders, and starts again. The log and the folders
`seal`, `backups` and `updates` stay as they are, and so do the connection to the database and the password of new backups. The page tells how it ended. If the restore fails, the fresh
backup comes back.

The service of Windows, IIS and Docker start the program again by themselves. Started in a console, start it yourself.

Afterwards: what was entered after the moment of the backup is only in the fresh one. The backup of an older version is brought to this version at the
start; one of a newer version is refused.

**The licence** stays as it is: the page tells it about the restore. After a restore by hand it notices that an older database came back, and the page
*Licence* says so. The program goes on for the grace time (`Licensing__RestoreGraceHours`, 72 hours). Within it send the key of that page to the vendor and
upload the licence file that comes back.

## "A backup was not restored to the end"

The start page says this when neither the chosen backup nor the fresh one could be put back. The log names the reason, and `backups\restore.json` names both.
Every start tries the fresh one again, so first put the reason right (space, right, SQL Server away) and start the program. If that does not help, restore by
hand and then delete `restore.json`.

## Restoring by hand

Also the way for a login that does not own the database, and the way to another server. An encrypted backup does not go by hand: install the same version,
copy its folder into `backups` of the new data folder, and restore it from the page.

1. Stop the program.
2. In SQL Server, as an administrator:

   ```sql
   ALTER DATABASE [pems] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;  -- only when it exists
   RESTORE DATABASE [pems] FROM DISK = N'D:\PEMS-data\backups\<backup>\database.bak' WITH REPLACE, CHECKSUM;
   ALTER DATABASE [pems] SET MULTI_USER;
   ```

3. Empty `settings`, `secrets`, `uploads` and `keys` in the data folder and unpack `data.zip` into it (without `logs`). Then close `secrets` and `keys` to
   everybody but the administrators and the account of the program ([INSTALL_GUIDE.md](INSTALL_GUIDE.md), The two folders).
4. Start the program.

## A new server

1. Install the same version, or a newer one, with the same path of the data folder ([INSTALL_GUIDE.md](INSTALL_GUIDE.md)).
2. Restore by hand as above. On another SQL Server add `MOVE` for each file, and make the login and its user again:
   `ALTER USER [name] WITH LOGIN = [name]`.
3. Put the connection of the new server into `secrets\installation.secrets.env`: the one of the backup names the old server.
4. Start the program. On Windows the keys of the sign-in cookies belong to the old machine: everybody signs in again.
5. Move the licence. It belongs to the old machine, so the page *Licence* asks for a new one:
   1. Copy the key that stands there.
   2. Send it to the vendor, and upload the licence that comes back on the same page.
   3. Switch the old server off for good: one licence counts for one installation.

## Try it

A backup nobody has restored is only a hope. Twice a year restore the newest one on a test server by the steps of *A new server*, without the licence part,
open it, and look at yesterday's records and one uploaded file.
