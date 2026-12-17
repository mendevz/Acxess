# Spec 004: Weekly summary for the owner by WhatsApp

Status: **Approved** (2026-12-16).

## Problem

The owners record fewer sales in Acxess than before, and we cannot tell whether members left or the owner stopped recording their payments. Production data, branches of the same owner:

| | Best month | November |
|---|---|---|
| Memberships recorded, branch A | 43 | 22 |
| Memberships recorded, branch B | 46 | 23 |
| Days of the month with at least one sale | 18 to 19 | 9 to 11 |

- About 4 in 10 renewals are recorded between 3 and 30 days after the membership ended.
- In the last 30 days, 10 and 15 members of those branches expired and have no renewal recorded.
- Members almost never have a phone in the app (0 % to 4 %): the owner tells them in person.

The owner only hears from Acxess in the daily notice, which lists who expires today. Nothing tells them how their week went or which members expired and were not renewed in the app.

## Goals

1. Every Saturday at noon, the owner of each branch gets a WhatsApp message with the week: renewals, new members, money recorded, and the members who expired and have no renewal recorded.
2. The list works in both cases: if the member left, the owner learns it; if the member still trains, the owner sees the name and records the renewal.
3. The first summary arrives on Saturday 2026-12-19.

## Non-goals

- Messages to members.
- Changing the daily notice or its template.
- A page in the app with the weekly summary.
- Comparing with the previous week, money at risk, or members who expire next week.
- Choosing the day and hour per gym: every gym gets it on Saturday at 12:00.
- Delivery confirmation by webhook (a later spec).
- Importing members for new gyms: a new gym registers members as they renew, so its first summaries show small numbers.

## Terms

| Term | Meaning |
|---|---|
| Week | Sunday to Saturday. The gyms do not open on Sunday and close on Saturday at noon, so the summary counts from the previous Saturday 12:00 to this Saturday 12:00, gym time: a late Saturday sale goes into the next summary and is not lost |
| New member | A member registered in the week who has a membership that is not cancelled |
| Renewal | A membership sold in the week, not cancelled, to a member registered before the week |
| Money recorded | The payments of the week, with the rule of "Cobrado hoy" (spec 002, R16): payments of cancelled memberships do not count |
| Without renewal recorded | Not deleted, not al corriente, and the last membership ended more than 3 days and at most 30 days ago. The 3 days are the usual grace before a member pays |

A cancelled membership is a correction: it does not count as ended (as in spec 002).

## Requirements

- R1. On Saturday at 12:00, in each gym's time zone, Acxess sends a WhatsApp message to each admin with a phone of each active branch: one message per branch, as the daily notice does.
- R2. The message uses a new UTILITY template, `resumen_semanal_cuenta`, kept in `infrastructure/whatsapp/templates/`. Draft:

  > Hola {{1}}, resumen semanal de tu cuenta de Acxess para {{2}}: esta semana registraste {{3}} renovaciones y {{4}} socios nuevos, por {{5}}. Vencieron y no tienen renovación registrada: {{6}}. Si alguno ya renovó, regístralo en tu cuenta.

  | Variable | Value |
  |---|---|
  | {{1}} | Admin name |
  | {{2}} | Branch name |
  | {{3}} | Renewals |
  | {{4}} | New members |
  | {{5}} | Money recorded, as `$4,500` |
  | {{6}} | Names of the members without renewal recorded, most recently expired first, separated by commas. Over 15 names: the first 15 and "y N más". None: "ninguno" |

  The wording informs and does not invite to pay or buy, so that Meta keeps it as UTILITY (see the gotcha in `CLAUDE.md`).
- R3. A branch with no sale in the week and nobody without renewal recorded gets no message.
- R4. A failed send is logged with the branch and does not stop the other branches or the daily notice. Member names are not written to the logs.
- R5. If the app is not running at 12:00 on Saturday, that summary is not sent later (the same as the daily notice).

## Acceptance criteria

- [ ] AC1. Meta approves `resumen_semanal_cuenta` as UTILITY.
- [ ] AC2. Integration tests: renewals, new members and money count only the window of the Terms, leave out cancelled memberships and other branches, and a sale on Saturday at 12:30 counts in the next week.
- [ ] AC3. Integration tests: the list has a member who expired 4 days ago and leaves out one who expired 2 days ago, one 31 days ago, one who renewed, a deleted one and one of another branch. It is ordered most recent first, and over 15 names it ends in "y N más".
- [ ] AC4. A branch with no sales and nobody in the list gets no message; a branch with only the list gets one.
- [ ] AC5. On Saturday 2026-12-19 at 12:00, the canary branch (the user's phone) gets the summary.
- [ ] AC6. On that Saturday, for one real branch, the money matches the sum of "Cobrado hoy" of the days of the week, and the names match the "Vencidos" list without those who expired in the last 3 days.
- [ ] AC7. The daily notice keeps arriving at 08:30 the days after the release.
