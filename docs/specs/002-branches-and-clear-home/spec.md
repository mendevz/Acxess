# Spec 002: Work with several branches, and a clear home

Status: **Done** (2026-12-16): released as v1.16.0 and v1.17.0 and checked in production by the user. Approved 2026-12-14.

## Problem

One owner runs two branches from one phone. Each branch is a tenant, and the app shows one at a time.

- On half of the days with activity, the owner records memberships in **both** branches, so they switch back and forth.
- The app forgets the chosen branch: it goes back to the default one at login and when the session is refreshed (every 7 days). The switcher only shows the first letter of the branch, so a wrong branch is easy to miss.
- Some members are registered twice, in both branches or in the same one. Search makes this likely: it looks in one branch only, and it is accent-sensitive ("lopez" does not find "López"), so the owner does not find the member and registers them again.

The home does not help either, for any owner:

- "Vencidos" counts everyone who ever left, so it only grows. In the two branches most of that number expired more than 30 days ago. Only 7.5 % of all renewals arrive that late.
- "Por vencer" covers 2 days and often shows 0.
- The visit button takes a main place and no owner has used it.

## Goals

1. An owner with several branches works without thinking about which one is selected.
2. A member is always saved in the right branch, and is not registered twice by accident.
3. The home answers "who should I renew now?" for one branch at a glance.
4. Owners with one branch see no branch controls.

## Non-goals

- Adding up the indicators of several branches on the home.
- One member shared by several branches: each member trains in one branch.
- A merge screen in the app, or moving a member and their history to another branch from the app. The duplicates we have today are cleaned once, by a script (see Data cleanup).
- Branch roles or employees. Creating or disabling branches from the app.
- Catalog for several branches at once: it keeps using the current branch.
- The visit mode in "Mostrador": it stays as it is.

## Terms

| Term | Meaning |
|---|---|
| Current branch | The one branch the app is working on |
| Al corriente | Has a membership that has not expired or been cancelled |
| Por vencer | Al corriente, and the last membership ends today or in the next 7 days |
| Vencido | Not al corriente, and the last membership ended in the last 30 days |
| Inactivo | Not al corriente, and the last membership ended more than 30 days ago (or never had one). Calculated, never stored; nobody is deleted |

A cancelled membership is a correction: it does not count as ended (decided 2026-12-15).

## Requirements

### Release 1: branches

- R1. The home shows the name of every branch of the user, with the current one highlighted. One tap on another changes the current branch for the whole app. It works with two, three or more branches.
- R2. The current branch is remembered on the device, also after logout and session refresh.
- R3. What changes the current branch:

  | Action | Changes it |
  |---|---|
  | Choosing another branch on the home | yes |
  | Registering a member in another branch | yes |
  | Renewing a member of another branch | yes |
  | Filtering the member list, or opening a member | no |

- R4. Renewal search covers all the branches of the user. Each result shows its branch. The renewal uses the plans of the member's branch and is saved there.
- R5. The new member form has a branch select, with the current branch already chosen. Changing it updates plans and prices and keeps the typed data and the photo.
- R6. The member list has a branch filter: the current branch by default, each other branch, and "Todas". With "Todas", each member shows their branch.
- R7. Every member search ignores accents and upper/lower case.
- R8. When the first name and first surname match an existing member in any branch of the user, the new member form shows who it is, their photo and their branch, and offers to renew them. **Saving a new member is blocked** until the owner confirms "Es otra persona". That step recommends a photo, or something that tells them apart (second surname, phone).
- R9. A user can never read or write a branch that is not theirs.
- R10. After registering or renewing, the confirmation shows in small text: photo, name, plan, end date and the branch where it was saved.

### Release 2: clear home and inactive members

- R11. The home has three indicators of the current branch: **Al corriente**, **Por vencer** (next 7 days), **Vencidos** (last 30 days). Each opens the member list with that filter, and both numbers match.
- R12. The member list has the filter "Inactivos". "Vencidos" no longer includes them. Renewal search still finds them.
- R13. A member search on the home replaces the "Renovar" and "Visita" buttons: type a name, see the member and their branch, tap "Renovar". "Nuevo socio" stays.
- R14. The home list "Por renovar" shows, in this order: expires today; expired in the last 7 days, most recent first; expires in the next 7 days, soonest first.
- R15. The home loses the delete button of the list. Deleting is still possible from the member's file. (The "Sistema Operativo" label no longer exists.)
- R16. The home shows **Cobrado hoy** of the current branch: the total and the number of today's payments, in the gym's time zone. On a computer, the list "Pagos de hoy" replaces "Actividad reciente". It is not a link: there is no payments page yet. The payment of a cancelled membership is not counted (decided 2026-12-15); it stays in the member's history.
- R17. **Branch selector**, the same on every screen that has it. With one branch, only its name shows, with no button. With two or more, a button shows "Sucursal", the full name (up to two lines on a phone, never only the initial) and "Cambiar". It opens the list of branches: from the bottom on a phone, a dropdown on a computer, with a mark on the current one. This replaces the initial in the menu and the branch buttons of the home; one more tap than AC1, so that long names and three or more branches fit.
- R18. **Look of the home**, as option A of the [design canvas](https://claude.ai/artifact/8NQK1HH2v3DLNH19JC6qX6) (phone and computer): search and "Nuevo socio" first, the indicators, "Cobrado hoy", then "Por renovar" grouped by R14 with a "Renovar" button per member. No decorative shapes and no blinking or pulsing animations. Touch targets of at least 44 px. The menu and the other screens are not part of this spec: a later spec makes the whole app responsive.

## Acceptance criteria

Release 1:

- [x] AC1. With two and with three branches, the home on a phone shows every branch name, and one tap changes all the indicators.
- [x] AC2. After choosing the non-default branch, logging out and in again on the same device keeps it.
- [x] AC3. With branch A current, the owner finds and renews a member of branch B without switching. The membership and the payment belong to B, at B's price.
- [x] AC4. Changing the select in the new member form shows the other branch's plans and keeps the name, phone and photo. The member, membership and payment are saved in the branch shown in the select, even if the current branch changed in another tab.
- [x] AC5. From "Vencidos" on the home, the list opens with the expired members of the current branch. "Todas" adds the other branches with a label. Going back to the home, the current branch is the same as before.
- [x] AC6. Searching "lopez" finds "López", on the member list and in renewals.
- [x] AC7. Registering "José Pérez" when "Jose Perez Soto" exists in another branch does not save: it shows the existing member with a button to renew them. After confirming "Es otra persona", it saves. The server enforces this too, not only the form.
- [x] AC8. Integration tests prove that a user cannot list, open, register, renew, edit, delete or restore in a tenant they are not linked to, also when the request is changed by hand.
- [x] AC9. A user with one branch sees no branch buttons, select, filter or labels.
- [x] AC10. The confirmation after registering and after renewing shows the data in R10, with the branch that is stored in the database.

Release 2:

- [x] AC11. Each indicator shows the same number as the list it opens.
- [x] AC12. A member whose membership ended 30 days ago is in "Vencidos"; 31 days ago, in "Inactivos". Days are counted in the gym's time zone.
- [x] AC13. An inactive member appears in the renewal search and, once renewed, counts as "Al corriente".
- [x] AC14. From the home, an owner reaches the renewal form of a member by typing a name and tapping once.
- [x] AC15. The home list follows the order in R14.
- [x] AC16. The home has no visit button; the visit mode in "Mostrador" works as before.
- [x] AC19. "Cobrado hoy" equals the sum of today's payments of the current branch; a payment of yesterday at 23:30 in the gym's time zone does not count.
- [x] AC20. With one branch the selector is only a name. With three branches whose names have more than 30 characters, on a 360 px wide phone, every name can be read whole and one is chosen with two taps.
- [x] AC21. On a 360 px phone and on a 1280 px computer the home has no horizontal scroll, no text cut in the middle of a word, and no animation.

## Data cleanup

Around ten people are registered more than once between the two branches. A script cleans them once, after release 1 is in production, so that new duplicates are less likely.

Rule, for each person:

1. **The record with the most recent membership purchase stays.** Its branch is the member's branch.
2. If that record has no photo or phone, it takes them from the other record.
3. The history goes to the record that stays: the memberships, add-ons, payments and their lines of the other records pass to it, **with its branch**, because the branch filter hides anything that is not in the branch of its member. The past sales of the other branch therefore count as sales of the branch that stays. IDs do not change.
4. The other records are marked as deleted, like the "Eliminar" button does. "Restaurar" brings them back, but empty.

Safety:

- The script stops if a record to delete has a current membership.
- A record that may be another person (its memberships overlap with those of the one that stays) is left out. A cancelled membership does not count as overlap: that is the explanation of a correction. The owner can confirm a person as the same human (dry run 2026-12-15: 13 of 20 people overlapped, because a person registered twice and paying in both records overlaps with themselves): that person is gathered even if the dates overlap, and then the record that stays has overlapping memberships. Leaving a person out costs little: without a renewal it becomes "Inactivo" by itself.
- A record in a group membership (companion, or with companions) is left out: a move would cut the group in two.
- It prints every membership and payment that moved (IDs, from where, to where). The user keeps that output: it says where everything was. Going back is restoring the backup; a reverse script is not built.
- It first shows what it would change, then changes everything or nothing. A backup is taken before.
- The list of records is an input of the script. It is never in the repository.

Acceptance criteria:

- [x] AC17. On a copy with test data, the dry run changes nothing, the real run follows the rule, and a second run changes nothing.
- [x] AC18. In production, each person in the list has one record that is not deleted, with all the history of the person (except the people left out, which are reviewed one by one), and the number of memberships and payments is the same as before.

## Constraints

- The tenant filter protects the data of every gym. Reading several branches must be an explicit exception, limited to the user's own tenants.
- Modules do not reference each other. The list of the user's branches comes from the session or from a shared contract.
- Real names never go in the repository, including examples and tests.

## Open questions

None.
