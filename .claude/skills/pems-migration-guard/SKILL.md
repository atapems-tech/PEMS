---
name: pems-migration-guard
description: Before touching the PEMS schema, a query, a transaction or a database service: the migration rules, the drift gate, and when a session without SQL Server must stop.
---

# PEMS schema and database changes (guideline 01 "Database", 05; AGENTS.md five rules)

- **The tables of a model come from its definition** (`storage`): the engine adds the table or column at the start; no entity, no migration for a module. **Platform tables change only by a new migration** in `PEMS.Migrations`; never edit an applied one, never run SQL by hand. An entity or configuration change without a migration fails the CI drift gate: `dotnet ef migrations has-pending-model-changes --project PEMS.Migrations --startup-project PEMS.Web --no-build`.
- **A session without SQL Server changes views, components, scripts, documents and plan rows only.** A schema change, a migration, a query, a transaction or a service that touches the database waits for a session with SQL Server, or becomes its own task whose QA line 1 is the SQL test run. Say so in the plan instead of guessing.
- **Safe by default:** additive migrations (new nullable column or new table) first; no data-destroying step without a backup line in the QA checklist; rows a module ships are a list in its definitions (`seed`), not a seed class and not SQL in a migration; the app installs the schema on an empty database, so a new table needs no manual script.
- **Concurrency and errors:** `PemsErrorMapper` turns a unique key or row-version conflict into a conflict (`unique`, `concurrency`) and a deadlock or timeout into unavailable; let the exception pass; never let SQL text or `ex.Message` reach a user (`pems-errors`).
- **Tests:** a stand-in in memory proves logic, not must-fill columns, unique keys or SQL; what depends on them has a test on SQL Server (`pems-test-gates`).
- Order for a platform table: entity and configuration, migration, drift gate clean, then its use and tests.
