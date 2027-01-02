# PEMS with Docker on a Linux server

For a client who wants containers. On Windows take the installer ([INSTALL_GUIDE.md](INSTALL_GUIDE.md)). The VM that runs since 2026 has a kit of its own
([LINUX_VM_DEPLOYMENT.md](LINUX_VM_DEPLOYMENT.md)). The kit is the folder `deploy/docker/production`:

| File | Holds |
|---|---|
| `compose.yml` | the program and SQL Server; the same for every client |
| `.env.example` | what belongs to this server: image, name, folder, port, password of `sa` |
| `pems.secrets.env.example` | the connection to the database |

What the kit sees to: the program runs without root (account 1654), cannot change its own files, has no rights it does not need, and is reached only from the
server itself; SQL Server has no port at all; Docker asks both whether they are well and starts them again. `python tools/release/docker_rules.py` checks
that it stays so.

**Needs:** Linux on x64 with Docker Engine and its Compose plugin (2.24 or newer), 4 GB of memory, an address with a certificate. No internet is needed when
both images are brought as files.

## The image of a version (at the vendor)

From the tag of the version, once:

```bash
git checkout v2027.1.0
docker build --build-arg RELEASE=true --build-arg SOURCE_COMMIT=$(git rev-parse HEAD) \
  --build-arg BUILD_DATE=$(TZ=UTC git log -1 --format=%cd --date=short-local) -t pems-web:2027.1.0 .
docker save pems-web:2027.1.0 | gzip > pems-web-2027.1.0.tar.gz
sha256sum pems-web-2027.1.0.tar.gz > pems-web-2027.1.0.tar.gz.sha256
```

`RELEASE=true` makes the version for clients: it always checks its licence, and holds no settings of another place. Hand out the two files and the kit.

## Installing

1. The folders. What must stay lies here and not in Docker:

   ```bash
   sudo mkdir -p /opt/pems
   sudo install -d -o 1654 -g 1654 -m 700 /opt/pems/data        # settings, uploads, keys, seal of the licence, logs
   sudo install -d -o 10001 -g 0 -m 770 /opt/pems/sql           # the files of SQL Server
   sudo install -d -o 10001 -g 1654 -m 2770 /opt/pems/backups   # both write here
   ```

2. Put `compose.yml` and the two examples into `/opt/pems`, and copy the examples to `.env` and `pems.secrets.env`. Close both (`chmod 600`) and fill them in.
   Two different passwords: one for `sa`, one for the login `pems`. `PEMS_SERVER_NAME` stays the same for ever.
3. `sha256sum -c pems-web-2027.1.0.tar.gz.sha256 && docker load -i pems-web-2027.1.0.tar.gz`
4. In `/opt/pems`: `docker compose up -d --wait sqlserver`, then the login of the program. The line asks for the password of `sa`:

   ```bash
   docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C
   ```

   ```sql
   CREATE LOGIN pems WITH PASSWORD = N'<the password in pems.secrets.env>';
   ALTER SERVER ROLE dbcreator ADD MEMBER pems;
   GO
   EXIT
   ```

   With `dbcreator` the program makes its database, and restores a backup from its page.
5. `docker compose up -d --wait`. The first start installs the database and takes some minutes; `docker compose logs -f pems-web` shows it.
6. Let the proxy with the certificate send its address to `127.0.0.1:8080`, such as for Caddy: `reverse_proxy 127.0.0.1:8080`. Sign-in works only over https.
7. Open the address. The page asks for the setup code: `sudo cat /opt/pems/data/secrets/setup-code.txt`. Then the steps of
   [the first administrator](INSTALL_GUIDE.md#the-first-administrator), the licence among them.

The local AI (Ollama) is not in the kit. To use one, write `Ollama__Url=http://<server>:11434` into `/opt/pems/data/settings/site.env` and start the program again.

## The licence

- It belongs to **this server**, known by `/etc/machine-id`, which the container may read and not change. An empty or missing file stops the start
  (`systemd-machine-id-setup` makes one).
- Its seal and the key of the installation lie in `/opt/pems/data/seal`. A new container, a new image and a restart of the server keep the licence.
- Without that folder, or on another server, the page *Licence* shows a key for a new licence. Send it to the vendor and upload the file that comes back.
- Keep the account 1654. Another one sees other parts of the machine, and the licence may ask to be made again.
- **Never put an old copy of `seal` back**; it is in no backup on purpose. A second server gets its own folders and its own licence.
- For the support of the vendor: `tools/PemsLinuxProbe signals /host/etc/machine-id`, run in the image, names what it sees of the machine, without a value.
- Docker Desktop (Windows, macOS) is for developers: there is no machine to know, so it is not for a client.

## Backups

The page *System administration > Backups*, as everywhere ([BACKUP_AND_RESTORE.md](BACKUP_AND_RESTORE.md)). The database file lies in `/opt/pems/backups`, the
rest in a folder beside it. Copy `/opt/pems/backups` to another machine every day, with `.env` and `pems.secrets.env` once: a backup holds neither.
A restore from the page ends the program; Docker starts it again.

## An update

The update by one file on the page of PEMS is for Windows only. With Docker **an update is a new image**; the version before stays on the server.

1. On the page *Backups* make one, and wait until it is good. Copy `/opt/pems/backups` away.
2. `sha256sum -c pems-web-2027.2.0.tar.gz.sha256 && docker load -i pems-web-2027.2.0.tar.gz`
3. In `.env` set `PEMS_IMAGE=pems-web:2027.2.0`.
4. `docker compose up -d --wait pems-web`. The program closes, makes a backup by itself, brings the database to the new version and opens.
5. Look at the version on the start page of the administration, one record, one uploaded file, and the page *Licence*.

If step 4 ends with *unhealthy*, `docker compose logs --tail 50 pems-web` names the reason. A start can always be repeated: `docker compose restart pems-web`.

### The way back

The old program refuses a newer database, so both go back. What was entered since the update is lost.

1. `docker compose stop pems-web`
2. The database file from before the update. The names carry the time (UTC); after a repeated start take the first one of this update, not the last:

   ```bash
   sudo ls /opt/pems/backups | grep _preupdate_
   ```

3. Restore it **as `pems`**, so that the database belongs to the program again. The line asks for its password:

   ```bash
   docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U pems -C
   ```

   ```sql
   ALTER DATABASE [PEMSDB] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
   RESTORE DATABASE [PEMSDB] FROM DISK = N'/data/backups/<file>' WITH REPLACE, CHECKSUM;
   ALTER DATABASE [PEMSDB] SET MULTI_USER;
   GO
   EXIT
   ```

4. In `.env` set `PEMS_IMAGE` to the old version, then `docker compose up -d --wait pems-web`.
5. Open the page *Licence*. It notices the older database and says what to do; the program goes on for the grace time
   ([BACKUP_AND_RESTORE.md](BACKUP_AND_RESTORE.md#restoring-from-the-page)).

The uploaded files stay as they are: an update does not touch them. Keep the image of the version before until the next update
(`docker image rm` takes away older ones).

**SQL Server** gets its repairs by a new version in the `image` line of `compose.yml`, which comes with a version of PEMS: backup first, then
`docker compose up -d --wait`. Its files cannot go back to an older one.

## When something is wrong

| You see | Do |
|---|---|
| `set it in .env` | a value in `.env` is missing; the message names it |
| `bind source path does not exist` | a folder of step 1, or `/etc/machine-id`, is missing |
| the page says the program may not change a folder | the owner of `/opt/pems/data` or `/opt/pems/backups` is not as in step 1 |
| `sqlserver` is unhealthy | `docker compose logs sqlserver`: most often the password of `sa` is too simple, the terms are not accepted, or `/opt/pems/sql` has another owner |
| sign-in leads back to the sign-in | the address is not https |
