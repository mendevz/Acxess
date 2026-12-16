# Tasks 002: Work with several branches, and a clear home

Spec: [spec.md](spec.md). Plan: [plan.md](plan.md).

One task at a time. Each one needs the user's approval **before** it starts and **after** it is reviewed. Mark `[x]` when its check passes.

## Release 1: branches

### PR 1: the base

- [x] **T1. Member commands respect the tenant.** Review the commands that change a member and add integration tests with two tenants.
  Owner sees: nothing.
  Check: the new tests pass.

- [x] **T1b. Two fixes found in T1.** Cancelling a current membership works again; existing beneficiaries must belong to the same branch, when registering and renewing.
  Owner sees: cancelling works.
  Check: the new tests pass.

- [x] **T2. The request knows its branch.** `ICurrentTenant` gets the list of branches; `CurrentTenantService` applies the order of the plan. ADR 0009.
  Owner sees: nothing.
  Check: unit tests for request branch, remembered branch, default, foreign branch in each of them, and no user (background job).

- [x] **T3. Remember the branch (R2).** `ChangeTenant` writes the cookie instead of signing in again. Screens take the branch name from `ICurrentTenant`.
  Owner sees: the app stops going back to the default branch.
  Check: AC2 in the browser.

- [x] **T4. Branch buttons on the home (R1).** The small switcher of the menu is hidden with one branch.
  Owner sees: the names of the branches on the home.
  Check: AC1 with two and three branches, at phone width; AC9.

- [x] **T4b. Cancel does what the screen says.** Found in the code review: T1b made cancelling work again. It cancels only the membership on the screen; the member's file ignores cancelled ones when another is current; errors are shown.
  Owner sees: the months paid in advance stay.
  Check: the new tests pass; cancel in the browser.

### PR 2: find and renew

- [x] **T5. Search without accents (R7).** One shared search method for the three searches.
  Owner sees: "lopez" finds "López".
  Check: AC6, integration test.

- [x] **T5b. The date shown before charging is the one saved.** Old bug found in the code review. The screen uses the same calculation as the sale, so it respects the 3 days of grace.
  Owner sees: the right start and end dates before charging.
  Check: the new tests pass; renew a member who expired 1 to 3 days ago.

- [x] **T5c. The password does not reach the logs** when a gym is created. Old bug found in the code review.
  Owner sees: nothing.
  Check: the new test passes.

- [x] **T6. Renew in any branch (R4, R3).** Also: deleted members cannot be companions, and photos do not reach the logs.
  Owner sees: results of all the branches, each with its label.
  Check: AC3, integration test and browser.

### PR 3: register

- [x] **T7. Branch select in the new member form (R5, R3).**
  Owner sees: the select; plans change with it.
  Check: AC4, with two tabs open.

- [x] **T8. Duplicate warning (R8).**
  Owner sees: the existing member, "Renovar" and "Es otra persona".
  Check: AC7, integration tests for the name comparison and the server check.

- [x] **T9. Confirmation with details (R10).**
  Owner sees: photo, name, plan, end date and branch after saving.
  Check: AC10 for register and renew.

- [x] **T7b. The branch select always tells the truth.** Found in the code review. On a slow connection the select could show one branch and save in another. Changing branch also clears old renewal results, and a server error keeps the plans and the typed data.
  Owner sees: the select is always the branch where the sale is saved.
  Check: the new test passes; change branch in the browser with a slow connection.

### PR 4: member list

- [x] **T10. Branch filter in the list (R6).**
  Owner sees: the filter, and labels with "Todas".
  Check: AC5, integration test.

### Release

- [x] **T11. Final review.** Integration tests for AC8 (done: a request changed by hand to another gym reads and deletes nothing), AC1 to AC10 again on the local environment. No extra `/code-review`: the PRs were reviewed before merging.
- [x] **T12. Release 1.** Published as v1.16.0 on 2026-12-15; AC1 to AC10 checked in production by the user.

### Data cleanup

- [x] **T13. Cleanup script.** Dry run by default, test with invented data. It also gathers the history of the duplicates in the record that stays (decided 2026-12-15).
  Check: AC17.
- [x] **T14. Run it.** Applied in production on 2026-12-15 in two rounds; the user repeated the duplicate query and checked the files. User repeats the duplicate query, takes a backup, reads the dry run, applies it ([runbook](../../runbooks/cleanup-duplicate-members.md)).
  Check: AC18.

## Release 2: clear home and inactive members

- [x] **T15. One rule for the member states (R11, R12).** Shared rules, list filters "Por vencer" and "Inactivos".
  Check: AC12, AC13, integration tests.
- [x] **T16. Home indicators and "Cobrado hoy" (R11, R16).** Check whether a cancelled membership leaves its payment, and decide with the user if "Cobrado hoy" counts it.
  Check: AC11, AC19, integration test for the time zone.
- [x] **T17. Member search on the home (R13).** Replaces "Renovar" and "Visita".
  Check: AC14, AC16.
- [x] **T18. "Por renovar" list and the look of the home (R14, R15, R18).** Phone and computer, as option A of the design canvas.
  Check: AC15, AC21.
- [x] **T18b. Branch selector (R17).** Reuse `_TenantSwitcher.cshtml` and `/Shared/ChangeTenant`; change the form, not the logic.
  Check: AC9, AC20.
- [x] **T19. Release 2.** Postponed (decided 2026-12-15): published together with spec 003. `/code-review`, user publishes, AC11 to AC16 and AC19 to AC21 in production, spec marked `Done`. Done 2026-12-16 as v1.17.0; `/code-review` was not run (not asked for).

## Outside this spec

- [ ] **Group plans: renew with the same companions.** Old bug, before anyone sells group plans. Renewing selects the previous plan but shows no places for companions, and their suggestions do not load when the page opens with the member chosen. Until then: "Cambiar Plan", choose the plan again and search each companion. New companions are not checked for duplicates either (R8 covers the member who pays).
