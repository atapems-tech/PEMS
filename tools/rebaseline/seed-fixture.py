"""Seeds the shared rebaselining fixture into an audit database (developer tool, SCRUM-900).

The reference (PEMS_AUDIT_OLD, schema of commit 1cb3670a) and the current (PEMS_AUDIT_REBASE, schema of main) databases
get the same records from tools/rebaseline/fixture/fixture.json, so a side-by-side comparison shows equal data.

- Only columns that exist in the target database are written; a required column the row does not name gets a neutral
  default for its type (text "Fixture", number 0, bit 0, date 2026-11-15). A foreign key the row does not name is an error.
- Re-running is safe: a row whose key already exists is skipped; nothing is updated or deleted except the listed updates.
- The fixture version is recorded as the database extended property RebaselineFixture.
- Uses sqlcmd with Windows authentication by default; never prints or stores credentials.

Usage:
    python tools/rebaseline/seed-fixture.py --database PEMS_AUDIT_OLD [--server localhost] [--dry-run]
    python tools/rebaseline/seed-fixture.py --database PEMS_AUDIT_REBASE
"""
import argparse
import base64
import hashlib
import json
import os
import subprocess
import sys
import tempfile
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
COLUMNS_QUERY = (
    "SET NOCOUNT ON; SELECT t.name, c.name, ty.name, c.is_nullable, c.is_identity, "
    "CASE WHEN dc.object_id IS NULL THEN 0 ELSE 1 END, CASE WHEN fk.parent_object_id IS NULL THEN 0 ELSE 1 END "
    "FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id JOIN sys.types ty ON ty.user_type_id = c.user_type_id "
    "LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = t.object_id AND dc.parent_column_id = c.column_id "
    "LEFT JOIN sys.foreign_key_columns fk ON fk.parent_object_id = t.object_id AND fk.parent_column_id = c.column_id "
    "ORDER BY t.name, c.column_id"
)
SAFE_DATABASES = ("PEMS_AUDIT_OLD", "PEMS_AUDIT_REBASE")


def sqlcmd(server, database, query=None, file=None):
    args = ["sqlcmd", "-S", server, "-E", "-d", database, "-b", "-I", "-W", "-h", "-1", "-s", "|"]
    args += ["-Q", query] if query else ["-i", file]
    result = subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if result.returncode != 0:
        raise SystemExit("sqlcmd failed:\n" + result.stdout[-3000:] + result.stderr[-2000:])
    return result.stdout


def load_columns(server, database):
    tables = {}
    for line in sqlcmd(server, database, COLUMNS_QUERY).splitlines():
        parts = line.split("|")
        if len(parts) < 7:
            continue
        table, column, typ, nullable, identity, has_default, is_fk = parts[:7]
        tables.setdefault(table, {})[column] = {
            "type": typ, "nullable": nullable == "1", "identity": identity == "1", "default": has_default == "1", "fk": is_fk == "1"}
    return tables


def literal(value):
    if value is None:
        return "NULL"
    if isinstance(value, bool):
        return "1" if value else "0"
    if isinstance(value, (int, float)):
        return str(value)
    return "N'" + str(value).replace("'", "''") + "'"


def neutral(column, meta):
    t = meta["type"]
    if t in ("nvarchar", "varchar", "nchar", "char", "ntext", "text"):
        return literal("Fixture")
    if t in ("int", "bigint", "smallint", "tinyint", "decimal", "numeric", "float", "real", "money"):
        return "0"
    if t == "bit":
        return "0"
    if t in ("datetime2", "datetime", "date", "smalldatetime", "datetimeoffset"):
        return "'2026-11-15'"
    if t == "uniqueidentifier":
        return "NEWID()"
    raise SystemExit(f"no neutral value for required column {column} of type {t}")


def identity_hash(password):
    """ASP.NET Core Identity v3 password hash: format 0x01, PBKDF2 HMAC-SHA512, 100000 iterations, 16-byte salt, 32-byte subkey."""
    salt = os.urandom(16)
    iterations = 100000
    subkey = hashlib.pbkdf2_hmac("sha512", password.encode("utf-8"), salt, iterations, 32)
    blob = bytes([1]) + (2).to_bytes(4, "big") + iterations.to_bytes(4, "big") + (16).to_bytes(4, "big") + salt + subkey
    return base64.b64encode(blob).decode("ascii")


def read_secret(path, key):
    if not path or not os.path.exists(path):
        return None
    for line in open(path, encoding="utf-8"):
        line = line.strip()
        if line.startswith(key + "="):
            value = line[len(key) + 1:].strip()
            return value or None
    return None


def build(fixture, tables, audit_password=None):
    out = ["SET NOCOUNT ON;", "SET XACT_ABORT ON;", "BEGIN TRANSACTION;"]
    warnings = []
    for step in fixture["steps"]:
        if "update" in step:
            table = step["update"]
            cols = tables.get(table, {})
            sets = [f"[{k}] = {literal(v)}" for k, v in step["set"].items() if k in cols]
            if sets:
                out.append(f"UPDATE [{table}] SET {', '.join(sets)} WHERE {step['where']};")
            continue
        table, key = step["table"], step["key"]
        cols = tables.get(table)
        if cols is None:
            warnings.append(f"table {table} does not exist here: skipped")
            continue
        if key not in cols:
            raise SystemExit(f"key column {key} is not a column of {table}")
        identity = any(m["identity"] for m in cols.values())
        if identity:
            out.append(f"SET IDENTITY_INSERT [{table}] ON;")
        for row in step["rows"]:
            unknown = [c for c in row if c not in cols]
            if unknown:
                warnings.append(f"{table} {row[key]}: columns not in this schema skipped: {', '.join(unknown)}")
            names, values = [], []
            for c, v in row.items():
                if c in cols:
                    names.append(f"[{c}]"); values.append(literal(v))
            for c, m in cols.items():
                if c in row or m["nullable"] or m["default"] or (m["identity"] and c != key):
                    continue
                if m["fk"]:
                    raise SystemExit(f"{table} {row[key]}: required foreign key {c} is not named in the fixture")
                if c == "CreatedDate" or m["type"].startswith("datetime"):
                    names.append(f"[{c}]"); values.append("'2026-11-15'")
                else:
                    names.append(f"[{c}]"); values.append(neutral(c, m))
            out.append(f"IF NOT EXISTS (SELECT 1 FROM [{table}] WHERE [{key}] = {literal(row[key])}) "
                       f"INSERT INTO [{table}] ({', '.join(names)}) VALUES ({', '.join(values)});")
        if identity:
            out.append(f"SET IDENTITY_INSERT [{table}] OFF;")
    if audit_password:
        # the audit admin signs in with the password of env/local.secrets.env (Rebaseline__AuditPassword); audit databases only
        # applied only when the password changed (its fingerprint is kept as the extended property RebaselineAuditPassword),
        # so re-seeding does not rotate the security stamp and sign the audit sessions out
        fingerprint = literal(hashlib.sha256(("pems-rebaseline:" + audit_password).encode("utf-8")).hexdigest()[:32])
        out.append("IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = 'RebaselineAuditPassword' "
                   f"AND CAST(value AS nvarchar(64)) = {fingerprint}) BEGIN "
                   f"UPDATE [AspNetUsers] SET [PasswordHash] = {literal(identity_hash(audit_password))}, [SecurityStamp] = {literal(uuid.uuid4().hex.upper())}, "
                   "[AccessFailedCount] = 0, [LockoutEnd] = NULL WHERE [UserName] = 'admin'; "
                   "IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = 'RebaselineAuditPassword') "
                   f"EXEC sp_updateextendedproperty @name = N'RebaselineAuditPassword', @value = {fingerprint}; "
                   f"ELSE EXEC sp_addextendedproperty @name = N'RebaselineAuditPassword', @value = {fingerprint}; END")
    version = literal(fixture["version"])
    out.append("IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = 'RebaselineFixture') "
               f"EXEC sp_updateextendedproperty @name = N'RebaselineFixture', @value = {version}; "
               f"ELSE EXEC sp_addextendedproperty @name = N'RebaselineFixture', @value = {version};")
    out.append("COMMIT TRANSACTION;")
    return "\n".join(out), warnings


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--database", required=True)
    parser.add_argument("--server", default="localhost")
    parser.add_argument("--fixture", default=os.path.join(HERE, "fixture", "fixture.json"))
    parser.add_argument("--dry-run", action="store_true", help="print the SQL instead of running it")
    parser.add_argument("--any-database", action="store_true", help="allow a database other than the two audit databases")
    parser.add_argument("--secrets", default=os.path.join(HERE, "..", "..", "env", "local.secrets.env"),
                        help="secrets file with Rebaseline__AuditPassword (the password of the audit admin); never printed")
    a = parser.parse_args()
    # SCRUM-931: a session copy of the current database (PEMS_AUDIT_REBASE_<SESSION>) is an audit database too
    if a.database not in SAFE_DATABASES and not a.database.startswith("PEMS_AUDIT_REBASE_") and not a.any_database:
        raise SystemExit(f"refusing to seed {a.database}: only {', '.join(SAFE_DATABASES)} (use --any-database for another audit copy)")
    fixture = json.load(open(a.fixture, encoding="utf-8"))
    audit_password = os.environ.get("Rebaseline__AuditPassword") or read_secret(a.secrets, "Rebaseline__AuditPassword")
    sql, warnings = build(fixture, load_columns(a.server, a.database), audit_password)
    if not audit_password:
        print("note: no Rebaseline__AuditPassword in the secrets file; the admin password is left as it is", file=sys.stderr)
    for w in warnings:
        print("warning:", w, file=sys.stderr)
    if a.dry_run:
        print("\n".join(l for l in sql.splitlines() if "PasswordHash" not in l))
        return
    with tempfile.NamedTemporaryFile("w", suffix=".sql", delete=False, encoding="utf-8-sig") as f:
        f.write(sql)
        path = f.name
    try:
        sqlcmd(a.server, a.database, file=path)
    finally:
        os.remove(path)
    print(f"{a.database}: fixture {fixture['version']} applied ({sum(len(s.get('rows', [])) for s in fixture['steps'])} rows checked)")


if __name__ == "__main__":
    main()
