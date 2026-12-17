# Tasks 004: Weekly summary for the owner by WhatsApp

Spec: [spec.md](spec.md). Plan: [plan.md](plan.md).

One task at a time. Each one needs the user's approval **before** it starts and after it is checked. The user commits.

Deadline: release by Friday 2026-12-18, so that the first summary goes out on Saturday 2026-12-19 at 12:00.

- [ ] **T1. Template (R2).** `infrastructure/whatsapp/templates/resumen_semanal_cuenta.json`, category UTILITY, `es_MX`, with example values. The user creates it in WhatsApp Manager the same day, so Meta reviews it while the code is written.
  Check: AC1, Meta shows it approved as Utility; the user sends it once to their own phone and reads it.
  Status: file committed and sent to Meta on 2026-12-16 with the Graph API (`POST /{WABA_ID}/message_templates`, the file as body); it is in review. **Open until Meta approves it** and the user reads it on their phone.
- [x] **T2. The numbers (Terms, R2).** `GetWeeklySummaryQuery` in Membership and `GetPaymentsTotalAsync` in Billing, both for a given window and branch, without the tenant of a web request.
  Check: AC2 and AC3 as integration tests.
- [x] **T3. The message (R2).** `WeeklySummary` and `SendWeeklySummaryAsync`; `WhatsAppService` builds the payload, the money as `$4,500`, and up to 15 names. The daily notice keeps 10 names and the same payload.
  Check: unit tests of both payloads; the existing tests of the daily notice still pass.
- [x] **T4. Who gets it (R1, R3, R4).** `SendWeeklySummaryCommand`: one message per admin with a phone; no message for a branch with no sales and nobody in the list; a failed send is logged and the next branch goes on. Member names are not logged.
  Check: AC4 as integration tests with a fake sender.
  Note: "no sales" means no renewals, no new members **and** no money recorded, so a branch with only a visit payment still gets the message.
- [x] **T5. Saturday at 12:00 (R1, R5).** `WeeklySummaryWorker` and `NextRunUtc`, registered next to the daily worker.
  Check: unit tests of `NextRunUtc` (Friday, Saturday 11:59, Saturday 12:00, Sunday); `dotnet build` and `dotnet test` pass; started locally, the log shows the next Saturday 12:00 as the next run.
  Note: the worker never looks for the next run before the last one, so a timer that wakes a few milliseconds early does not repeat the week. With no active tenants it logs and sleeps one hour.
- [ ] **T6. Release.** PR, merge and release v1.18.0 by Friday, by the user. `/code-review` only if the user asks.
  Check: AC5, AC6 and AC7 on Saturday 2026-12-19 and the days after; then the spec is marked `Done`.
