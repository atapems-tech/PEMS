# 08 - REST API standard

Accepted 2026-10-28; the reasons stand in [ADR-0009](../../plan/adr/0009-rest-api-standard.md). Read this chapter when you add or change anything under `/api` or any JSON endpoint.

**Two APIs.** The data of a model is served by the one model API, `/api/{module}/{model}` (`ModelApiController`): list, one row, export, create, change, delete and the steps of the workflow, all from the definition. `/api/v1` is for the resources of the platform itself (definitions, disciplines). A resource of a module never gets a controller of its own. Rule 16 (the version in the path) is a rule of `/api/v1`.

| # | Rule | Good | Bad |
|---|---|---|---|
| 1 | Resources are plural kebab-case nouns, no verbs, one level of nesting for ownership | `GET /api/v1/work-orders/42/attachments` | `GET /api/v1/getWorkOrderAttachments?id=42` |
| 2 | Business actions are sub-resources, never GET | `POST /api/v1/work-orders/42/actions/approve` | `GET /api/v1/work-orders/42/approve` |
| 3 | Use the verb that matches: POST create, PUT replace, PATCH partial (JSON Merge Patch), DELETE remove | `PATCH /api/v1/definitions/7` with `{ "title": { "en": "Pumps" } }` | `POST /api/v1/definitions/7/update` |
| 4 | Create returns 201 with `Location`; long work returns 202 with an operation `Location` | `201 Created`, `Location: /api/v1/definitions/8` | `200 OK` with `{ "ok": true }` |
| 5 | Status codes mean what they say: 401 not signed in, 403 not allowed, 404 not found or not visible, 409 state conflict, 422 validation | `422` with a field error list | `200 OK` with `{ "error": "..." }` |
| 6 | Writes need `If-Match` with the ETag from the read; missing 428, stale 412 | `PUT` with `If-Match: "v12"` | `PUT` without it, last writer wins |
| 7 | Creates accept `Idempotency-Key`; a replay returns the first response | `POST` twice with the same key creates one record | a double click creates two records |
| 8 | Errors are `application/problem+json` (RFC 9457) with an `errors` list (`pointer`, `code`, `messageKey`, `message`, `params`) | `{ "type": "...", "status": 422, "errors": [ { "pointer": "/title/en", "code": "required" } ] }` | a stack trace or an HTML error page |
| 9 | Lists use the one query contract: `sort`, `filter[field]`, `q`, `fields`, and paging as below | `GET /work-orders?filter[status]=Open&sort=-createdAt&page=2&pageSize=25` | `GET /work-orders?statusOpen=1&orderby=created_desc&p=2` |
| 10 | Human grids page by offset (total, jump to page; `pageSize ≤ 200`, first 10,000 rows); exports, sync and very large tables page by cursor (`limit`, opaque `cursor`, no total) | `GET /work-orders?limit=100&cursor=eyJ...` for an export | `page=5000` on a 500,000-row table |
| 11 | JSON is camelCase; enum values are domain names as strings; instants are ISO 8601 UTC, dates `yyyy-MM-dd`; numbers are never formatted; decimals are plain JSON numbers (a field needing more than about 15 significant digits is declared a string in OpenAPI) | `{ "dueDate": "2026-10-28", "amount": 1250.50, "status": "Open" }` | `{ "DueDate": "۱۴۰۵/۰۸/۰۶", "amount": "1,250.50" }` (formatted text instead of a number) |
| 12 | Stored translations are the `TranslatableText` map; message text follows `Accept-Language` | `"title": { "fa": "پمپ‌ها", "en": "Pumps" }` | a language-specific field per language |
| 13 | Every endpoint has a permission and applies row-level security to lists, counts and single reads | `[ApiPermission("Definitions", "Edit")]` | an endpoint with no attribute |
| 14 | Browser calls: cookie plus antiforgery header on unsafe verbs; integrations: bearer token, no cookie; CORS deny by default | `X-CSRF-TOKEN` header on `PATCH` | `Access-Control-Allow-Origin: *` |
| 15 | Single-resource responses carry `allowedActions` so a dynamic UI hides what the user may not do (the server still enforces) | `"allowedActions": ["edit", "approve"]` | the UI guesses from the role name |
| 16 | Version in the path; adding optional fields is not breaking; a breaking change is a new major served next to the old with `Deprecation` and `Sunset` headers | `/api/v1` and `/api/v2` side by side | renaming a field in v1 |
| 17 | The OpenAPI 3.1 document is generated from the code, served offline at `/api/v1/openapi.json`, and a CI snapshot fails on an unapproved change | change the code, update the approved snapshot in the same PR | edit the document by hand |

Rule 7 today: only `POST /api/v1/disciplines` does it. An action that keeps its first response carries `[ReplaysFirstResponse]`, and only there the API document names the header. The store is in the memory of the server, so a restart forgets the keys. Any other create is judged by its own rules when it is sent twice.

Display is not data: digits and calendars shown to a user are formatted by the page (ADR-0008, `IPemsLocale`); the API always sends canonical values.

When a rule does not fit, change the ADR first (a new ADR if it reverses a decision), then this chapter, then the code.

## One trace id

- One value everywhere: the header `X-Trace-Id` of every response, `traceId` of every problem body, `TraceId` of every log line, and the reference on error pages and in messages. A support request that quotes it finds the log entry.
- Code: `PEMS.Web.Diagnostics.PemsTrace` and `ProblemTraceIdFilter`. Never invent a second reference.

## Error taxonomy and the one mapping table

Refuse with an outcome of the engine or an `ApiProblem`, never with a bare `new Exception(...)`. The kinds are `PemsErrorKind` (`PEMS.Application.Exceptions`). `PemsErrorMapper.Describe(exception)` (PEMS.Web) maps any exception to one kind, status and stable code; the API controller filter, the exception handler and the error page all use it, so they agree.

| Kind | Status | Codes today | Other exceptions mapped to it |
|---|---|---|---|
| NotFound | 404 | `not-found` | `KeyNotFoundException` |
| Conflict | 409 | `unique`, `concurrency`, `stage` (any code you pass) | SQL 2601/2627, `DbUpdateConcurrencyException` |
| Validation | 422 | `validation` (+ field errors) | |
| Forbidden | 403 | `forbidden` | `UnauthorizedAccessException` |
| Unavailable | 503 + `Retry-After` | `deadlock`, `timeout`, `database-unavailable`, `storage` | SQL 1205, -2, 53/233/4060/40613 ..., `TimeoutException` |
| Unexpected | 500 | `server-error` | everything else |

The exception message is for the log only: no response, page or toast shows it (the problem title is the generic sentence of the kind, the pages show the localised text of the status plus the trace id).

## Building an endpoint of the platform

The plumbing lives in `PEMS.Web/Api`; `DisciplinesApiController` is the example to read.

1. Derive from `ApiControllerBase` and give the class `[Route(Prefix + "/<plural-kebab-noun>")]`.
2. Mark **every** action with `[ApiPermission("<Module>", "<Action>")]`; a test fails for one without it or with `[AllowAnonymous]`.
3. Keep the controller thin: it maps HTTP to the service the pages also use. Errors come from `ApiProblem`; a field error has a JSON Pointer and a message key.
4. Lists use `ApiListQuery` (and `ApiFields` for `fields`). A single read sets the `ETag` from the row version; PUT, PATCH and DELETE call `ApiETag.Evaluate` before they write and pass the row version on, so that the database checks it again.
5. A concurrency token needs `[Timestamp] byte[] RowVersion` on the entity (a new migration).
6. Record the OpenAPI snapshot and commit it in the same pull request.

## Quality gates

What fails, and where. A batch that changes the API runs all of it ([chapter 05](05-environment-and-commands.md), "Tests"); a rule that is only a sentence in this chapter is not a rule.

| Gate | What it checks | Rules | Where |
| --- | --- | --- | --- |
| Spectral ruleset | the OpenAPI document: path form, no GET actions, 401/403 and the problem+json error bodies on every operation, If-Match + 412/428 on PUT/PATCH/DELETE, 201 on collection POST, camelCase names, declared security, summary and description | 1, 2, 4, 5, 6, 8, 11, 13, 14 | `tools/api-lint/.spectral.yaml`, run by `tools/api-lint/lint.sh` on the approved snapshot; `lint.sh selftest` proves each rule fires on `samples-bad-api.json` |
| OpenAPI snapshot | the document is exactly the approved one | 17 | `OpenApiDocumentTests` against `PEMS.Tests/Api/Snapshots/openapi-v1.json` |
| Policy gate | every API action has `[ApiPermission]`, none is anonymous, none opts out of the antiforgery check, routes are lower-case kebab-case | 1, 2, 13, 14 | `ApiPolicyGateTests` |
| Conformance suite | the real pipeline, for every operation of the document: anonymous gives 401, no permission gives 403, an unsafe verb without `X-CSRF-TOKEN` gives 400, an unknown id gives 404, a missing or stale `If-Match` gives 428 or 412, bad list queries give 422 with pointers, an exception gives a 500 without a stack trace; every error is `application/problem+json` with `status`, a `urn:pems:problem:` type, a title and an `errors` list | 1, 5, 6, 8, 9, 13, 14 | `ApiConformanceTests` (cases come from the document, so a new endpoint cannot skip them) |
| Performance | the in-process pipeline stays far under its budget; the k6 scenarios hold the per-endpoint p95 and error rate | - | `ApiPipelineBaselineTests`, `tools/loadtest/pems-api-baseline.js`, [budgets](../performance/API_PERFORMANCE_BASELINE.md) |

**Changing the API on purpose.** Change the code, run `PEMS_GOLDEN_RECORD=1 dotnet test PEMS.Tests --filter OpenApiDocumentTests`, read the diff of `openapi-v1.json`, run `tools/api-lint/lint.sh`, and commit the new snapshot in the same pull request. A snapshot diff that nobody can explain is a bug. Add the endpoint's budget to the performance document and the k6 script.

**Run them.** The test classes of `PEMS.Tests.Api`, and `tools/api-lint/lint.sh` (Node 18 or newer; Spectral is a development tool that never ships). `build.yml` runs both by hand.
