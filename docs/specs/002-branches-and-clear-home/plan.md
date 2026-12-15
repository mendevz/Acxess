# Plan 002: Work with several branches, and a clear home

Spec: [spec.md](spec.md). Status: **Draft** (2026-12-14). Waiting for approval.

No database migration and no infrastructure change. Only application code, plus one script for the data cleanup.

## The main decision: how a request knows its branch

Today the branch is a claim inside the login cookie, and every query is filtered by it (`ICurrentTenant.Id`).

| Option | How | Problem |
|---|---|---|
| A. Switch the session | Every time the owner touches another branch, sign in again with another claim | Two open tabs share the session: a form opened for branch A can be saved in B |
| **B. The request says its branch (chosen)** | The request may carry a branch. `ICurrentTenant` accepts it only if it is in the user's list | The check must be right: it is the only door, so it gets its own tests |

With B, the filters, handlers and modules do not change: they keep asking `ICurrentTenant.Id`.

`CurrentTenantService` decides in this order:

1. **Branch of the request:** header `X-Branch` (HTMX) or `?branch=` (links). If it is not one of the user's branches, the result is *no tenant*: queries return nothing and commands fail. It never falls back to another branch, because that would save data in the wrong place.
2. **Remembered branch:** cookie `Acxess.Branch`, only an ID. If it is not one of the user's branches, it is ignored.
3. **Default branch:** the claim, as today.

The user's branches come from the `AvailableTenants` claim, which already exists and is signed inside the login cookie. The cookie `Acxess.Branch` is not trusted: it only chooses among those.

| Requirement | How |
|---|---|
| R2 remembered | `Acxess.Branch` lives 1 year and logout does not delete it |
| R3 what changes it | Only three places write the cookie: the home buttons, a successful registration, a successful renewal |
| R9 no foreign data | One check in one class, with unit tests; integration tests for each command |

## Reading several branches at once

Only three queries need it: renewal search (R4), the member list with "Todas" (R6) and the duplicate check (R8). They use `IgnoreQueryFilters()` **and** `Where(m => branchIds.Contains(m.IdTenant))`, both inside one extension method, so nobody can write the first without the second.

## Screens

| Requirement | How |
|---|---|
| R1 home buttons | One button per branch, in a container that wraps. They post to the existing `ChangeTenant` page, which now writes the cookie |
| R4 renew | Choosing a member of another branch opens the same page with `?mode=renew&MemberId=…&branch=…`. The page already loads a member and the plans from the URL |
| R5 select | Changing it asks the server for the plans and add-ons of that branch and replaces only those parts. Every request of the form sends `X-Branch` |
| R7 accents | `EF.Functions.Collate(..., "Latin1_General_CI_AI")` in one shared search method, used by the three member searches |
| R8 duplicates | SQL compares the first word of the name and of the surname, without accents (same collation as the search). The surname is also looked for in the name field, because some people type it there. `NewMemberHandler` returns a failure unless the command lists those members as confirmed to be other people |
| R10 confirmation | The existing modal gets the data of the saved membership |
| R11, R12 states | The rules for Al corriente, Por vencer, Vencido and Inactivo live in one place, used by the home and the list, so the numbers match |

## Risks

| Risk | What we do |
|---|---|
| An owner sees another gym's data | T2 has its own tests, and T11 tries every command with a foreign branch before the release |
| A membership is saved in the wrong branch | The form sends its branch; a plan of another branch is rejected by the server |
| A branch removed from a user is still in their cookie for up to 7 days | Accepted, see [ADR 0009](../../adrs/0009-the-request-says-its-branch.md): no screen removes access today |
| The cleanup deletes a real person | Dry run, backup, all or nothing, and "Restaurar" |

Undo: each pull request can be reverted alone. With no migration, going back is publishing the previous version.

## Who does what

| Agent | User |
|---|---|
| Explains each task and its impact before starting, writes code and tests, explains the result | Approves each task before it starts, reviews it, tries it in the browser |
| Prepares the commands | Commits, pushes, merges, publishes the release, runs the cleanup script |
