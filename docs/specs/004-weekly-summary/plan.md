# Plan 004: Weekly summary for the owner by WhatsApp

Spec: [spec.md](spec.md). Status: **In progress** (2026-12-18): T1 to T5 done, T6 (release) pending.

No database migration, no infrastructure change, no new dependency, no Ansible run. One new WhatsApp template, created by the user in Meta.

## The main decision: how the summary is scheduled

| Option | How | Problem |
|---|---|---|
| A. Extend `DailyExpirationReportWorker` | One worker decides each hour whether the daily notice or the summary is due | Touches the scheduling loop of the daily notice, which works today; a bug in the summary can stop the notice (AC7) |
| **B. A second worker (chosen)** | `WeeklySummaryWorker`, a copy of the daily loop with Saturday 12:00 as the target | About 60 lines repeated. The daily notice is not touched, and each worker fails alone (R4) |

The next run time is a small static function, `WeeklySummaryWorker.NextRunUtc(utcNow, timeZoneId)`, so it has a unit test; the loop around it stays as in the daily worker.

## The week

The worker knows the run time: `toUtc` = this Saturday 12:00 gym time, `fromUtc` = `toUtc` minus 7 days. It passes both to the command, so tests choose the window and do not wait for a Saturday. Mexico has no daylight saving time; `TimeZoneInfo` handles a gym in a zone that has it.

## Where the numbers come from

| Number | Module | How |
|---|---|---|
| Renewals | Membership | Subscriptions of the branch, not cancelled, `CreatedAt` in the window, whose owner member was created before `fromUtc`. A group plan counts once |
| New members | Membership | Members of the branch, not deleted, `CreatedAt` in the window, with at least one subscription that is not cancelled |
| Without renewal recorded | Membership | Members not deleted, with no subscription that is not cancelled and ends after `startOfToday - 3 days`, and with one that ends after `startOfToday - 30 days`. The same 30-day cutoff as `WhereExpired`. Ordered by the last end date, most recent first |
| Money recorded | Billing | New method in `IBillingIntegrationService`: the total of the branch's payments in the window, leaving out those of cancelled subscriptions, the rule of `GetTodayPaymentsHandler`. Membership passes the ids of the branch's cancelled subscriptions created since `fromUtc` |

Background jobs have no tenant: every query uses `IgnoreQueryFilters()` and filters by `IdTenant`, as `GetExpiringSubscriptionsHandler` does. Membership calls Billing only through `IBillingIntegrationService`.

## Files

| File | Change |
|---|---|
| `infrastructure/whatsapp/templates/resumen_semanal_cuenta.json` | New template, the text of R2 with example values |
| `shared/Acxess.Shared/Abstractions/ISendRemindersService.cs` | `WeeklySummary` record and `SendWeeklySummaryAsync` |
| `shared/Acxess.Infrastructure/Services/WhatsAppService.cs` | `BuildWeeklyPayload`; the HTTP call moves to one private method used by both sends, with its error handling as it is. `FormatMemberNames` gets the maximum as a parameter: 10 for the daily notice, 15 for the summary. Money as `$4,500` (cents only when there are any) |
| `shared/Acxess.Shared/IntegrationServices/IBillingIntegrationService.cs` and `BillingIntegrationService` | `GetPaymentsTotalAsync(tenantId, fromUtc, toUtc, cancelledSubscriptionIds)` |
| `modules/Acxess.Membership/Application/Features/Subscriptions/Queries/GetWeeklySummaryHandler.cs` | New query: renewals, new members, names, cancelled ids |
| `modules/Acxess.Membership/Application/Features/Subscriptions/Commands/SendWeeklySummaryHandler.cs` | New command: query, money, admins with `GetTenantAdminsContactsAsync`, skip rule R3, one send per admin |
| `modules/Acxess.Membership/Infrastructure/BackgroundJobs/WeeklySummaryWorker.cs` | New worker; registered next to the daily one in `MembershipModuleExtensions` |
| `src/tests/` | Unit tests for the payload and `NextRunUtc`; integration tests for the query, the money and the command with a fake sender |

## What the user types

| When | What |
|---|---|
| Once the template file exists (T1) | Creates `resumen_semanal_cuenta` in WhatsApp Manager, category Utility, language Spanish (MEX), from the JSON file. Then, once approved, sends it once to their own phone with `curl` to see it (Claude gives the command with the token read from the user's password manager, never printed) |
| Each task | Reviews and commits |
| By Friday 2026-12-18 | PR, merge and release v1.18.0. Not on Saturday morning: a restart at 12:00 skips that summary (R5) |
| Saturday 2026-12-19 | Checks AC5 to AC7 |

## Risks

| Risk | What we do |
|---|---|
| Meta recategorizes the template as MARKETING | Neutral wording, no call to pay. If it happens: change the wording, submit again; the code only depends on the name and the six variables |
| The template is not approved by Saturday | The send fails with an error in the logs; the daily notice is not affected. The summary starts the next Saturday |
| A deploy at Saturday 12:00 | Release by Friday |
| Two `acxess-web` running | Known gotcha: both summaries would be sent twice. Nothing new |
| Wrong numbers lose the owner's trust | AC6 compares with what the owner sees in the app, on a real branch, the first Saturday |
| Integration tests start the new worker | It waits for Saturday before doing anything, like the daily one waits 30 seconds; if a test is affected, the test factory removes the hosted workers |
