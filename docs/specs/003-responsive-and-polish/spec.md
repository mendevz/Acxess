# Spec 003: Responsive app with one clean look

Status: **Done** (2026-12-16): released as v1.17.0 and checked in production by the user. Approved 2026-12-16. The activity history (R17 to R19, AC14, AC15) was added the same day and approved.

## Problem

Owners work from a phone most of the time. Spec 002 gave the home a clean look (option A of the [design canvas](https://claude.ai/artifact/8NQK1HH2v3DLNH19JC6qX6)); the rest of the app still looks and behaves like before.

- **Menu.** It shows icons only. The names appear in tooltips, which do not exist on a phone. "Catálogos" is hidden on a phone, so an owner cannot change a plan or a price there. Theme and logout are two small icons with no text, and logout sits next to the other items with one tap.
- **Top of the phone.** In the app installed from the home screen icon (how owners open it), the area of the clock shows the light page background above the dark menu, with dark text (screenshot of 2026-12-16, kept outside the repository: it shows real names). Cause in `_Layout.cshtml`: the viewport has no `viewport-fit=cover`, so the page does not draw behind the status bar and the phone fills that area with the light background. The page also blocks pinch zoom (`user-scalable=no`).
- **Catalogs.** The catalog list and its four forms have almost no responsive rules (0 to 3 per file).
- **Two looks in one app.** The home is flat and quiet. The other screens use `shadow-` 85 times in 34 files, uppercase or letter-spaced labels 41 times, `backdrop-blur` in 10 files, animations in 17 files and text of 9 to 11 px in 18 files. That mix is what makes a screen look generated.
- **Login.** It has its own layout and the same mix: shadows, blur and the same zoom block.
- **The member's branch.** The member file does not say which branch the member belongs to, and a member registered in the wrong branch, or who changes branch, cannot be moved. Spec 002 left the move out; the owner now needs it (decided 2026-12-16).
- **Activity history.** The member file lists events, not memberships: a renewal appears twice ("Pago Recibido" and "Membresía Activada"), the five rows shown cover two or three renewals, no row says what period was paid, and the date is the day it was captured, not the day it starts. Two rows said the system gave or removed access; the app has no access control (removed in T7).
- **Dead code.** `_Navbar`, `_Sidebar` and `_LateralSlider` are not used anywhere. The `.active-module` and `.tooltip` styles are defined twice. The tooltips announce Ctrl+1 to Ctrl+4, which were never built, and Ctrl+K calls a function that does not exist.

## Goals

1. Every screen of the app can be used on a 360 px phone and on a 1280 px computer.
2. The whole app looks like the home: one product, professional and quiet.
3. Owners find everything where it was. Nothing they already know changes place or meaning.
4. The owner sees the branch of a member and can move the member to another of their branches.
5. From the member file the owner can answer what the member paid, until when it covered them and whether they stopped coming.

## Non-goals

- Redesigning flows: the same steps, fields and field order on every screen.
- New features, new screens or new data, except the member's branch and the activity history (added 2026-12-16). No database changes for the history.
- A new colour palette or logo. The colours of the home and dark mode stay.
- The public pages (`/Inicio`, `/Privacidad`) and their screenshots.
- A UI component library or any new dependency.
- Keyboard shortcuts. The ones the tooltips announce were never built; they are not built now.

## Look rules

These rules turn "professional, not made by AI" into something that can be checked. The home of spec 002 already follows them.

| Topic | Rule |
|---|---|
| Surfaces | Flat, with a 1 px border. No shadow, no blur, no gradient. Only things that float over the page (modal, bottom sheet, dropdown, toast) may have one soft shadow. |
| Text | The sizes of the home, 12 px and up. Bold only for screen titles, section titles and big numbers; 400 to 600 for the rest. Headings in sentence case: no uppercase and no letter spacing. |
| Motion | Only a spinner while something loads and short open/close transitions (150 ms or less). Nothing blinks, pulses or bounces. |
| Colour | One accent colour for the main action. Red only for errors and for deleting. Status colours (al corriente, por vencer, vencido) as on the home. |
| Shape | One radius for controls and one for cards, the ones the home uses. One icon set, one stroke width. |
| Spacing | Steps of 4 px. Touch targets of at least 44 px. |
| Words | Plain Spanish. Buttons say what they do ("Guardar", "Renovar"). No exclamation marks, no marketing tone, no emoji. |

## Requirements

### Menu and frame

- R1. **Phone menu:** a bar at the bottom with icon and text: Inicio, Mostrador, Socios, Más. "Más" opens a sheet from the bottom with Catálogos, the theme switch (with its name), Cerrar sesión and the version. The current item is marked.
- R2. **Computer menu:** a side bar with icon and text: Inicio, Mostrador, Socios, Catálogos; theme, Cerrar sesión and the version at the bottom. The current item is marked.
- R3. Both menus follow option A of the design canvas.
- R4. Each screen shows its name at the top. The branch selector of spec 002 (R17) stays where it is.
- R5. **Phone frame:** no strip of another colour at the top, in the browser and in the installed app, in light and dark mode. Content does not go under the status bar, the notch, the home indicator or the browser bars. The bottom bar is always visible.
- R6. Pinch zoom works. Tapping a field on an iPhone does not zoom the page (fields are 16 px or more on a phone).

### Screens

- R7. **Catalogs** (list and the forms of plans, access tiers and add-ons) work on a phone: lists become rows that fit the width, forms use one column, and the save and cancel buttons can be reached. Same fields, same order. Promotions is left as it is: no screen links to it (decided 2026-12-16).
- R8. **Mostrador and Socios** (with the member file, its history and its modals) follow the look rules and fit a phone. Same flows, same fields.
- R9. On a phone a modal fits the screen, scrolls inside, and its main button can be reached without zooming.
- R10. Empty, loading and error states look the same on every screen, reusing `_ErrorState`, `_FormFeedback` and `_Toast`.
- R11. Every screen works in light and dark mode, with readable text (contrast of at least 4.5:1 for normal text).
- R11b. **Login** follows the look rules and fits a phone, with its own layout. Same fields, same steps.

### The member's branch

- R13. With two or more branches, the member file shows the member's branch. With one branch it shows nothing (as AC9 of spec 002).
- R14. With two or more branches, the member file has "Cambiar sucursal". It lists the user's other branches; after choosing one, a confirmation says what moves (number of memberships and payments) and that past sales will count in the new branch. Then the member, their memberships, add-ons, payments and payment lines move to that branch, all or nothing. IDs do not change.
- R15. The move is refused, with the reason, when the member is in a group membership (as owner or as companion), or when the target branch is not one of the user's. The server enforces it, not only the screen.
- R16. After a move the member file shows the new branch and the full history, with the names of plans and add-ons from the old branch. The current branch of the app does not change. The next renewal uses the plans of the new branch.

### The member's history

- R17. The history has one row per membership of the member, newest first: plan name, amount paid, period (first and last date), date of payment, and the add-ons sold with it. A cancelled one says "Cancelada" and its reason, and its amount is crossed out. One without a payment says "Sin pago registrado". A group membership paid by another member says who paid.
- R18. Between two memberships that are not cancelled, more than 7 days without one shows as a row "Sin membresía" with the time (days under one month, months from there).
- R19. The member file shows the 5 newest memberships; "Ver historial completo" shows all, with the same rows. A payment of the member that belongs to no membership still appears, as its own row.
- R20. "Total gastado" and "Hábito de pago" do not count the payments of cancelled memberships, like "Cobrado hoy".

### Cleanup

- R12. `_Navbar`, `_Sidebar` and `_LateralSlider` are deleted. `_Toast`, `.active-module`, `.inactive-module`, the tooltips and the dead Ctrl+K handler are removed too.

## Acceptance criteria

- [x] AC1. On a 360 px phone and on a 1280 px computer, login, the home, Mostrador, Socios (with its modals) and the four catalog screens have no horizontal scroll, no text cut in the middle of a word and no hidden button.
- [x] AC2. On a phone, from any screen, Catálogos, the theme switch and Cerrar sesión are reached in two taps. Every menu item shows its name.
- [x] AC3. On a computer the side menu shows the names and marks the current screen.
- [x] AC4. On an iPhone and an Android phone, in the browser and as an installed app, in light and dark mode: no strip of another colour at the top, and the bottom bar is not covered. Screenshots of the four cases go in the PR.
- [x] AC5. A search of `src/Acxess.Web/Pages` finds no `uppercase`, `tracking-wide*`, `backdrop-blur`, `gradient` or `text-[` below 12 px, no `animate-` other than the spinner, and `shadow-` only in modals, sheets, dropdowns and messages that float. Left out (decided 2026-12-16): the 11 px texts of the home and the branch selector, Promotions, the business registration page and commented-out code.
- [x] AC6. An owner logs in, registers a member, renews one, edits one, opens a history, and creates and edits a plan with the same fields, in the same order and with the same steps as in the release before.
- [x] AC7. Pinch zoom works on a phone, and tapping a field on an iPhone does not zoom the page.
- [x] AC8. Every screen of AC1, in dark mode, has no unreadable text and no light box left over.
- [x] AC9. The unused partials and styles of R12 no longer exist, there is no Ctrl+K handler, and `dotnet build` and `dotnet test` pass.
- [x] AC10. With two branches, the member file shows the member's branch; with one branch, it does not.
- [x] AC11. A member of branch A with a current membership and past payments is moved to B: in B's list and indicators they count as before, they are gone from A, the file shows the whole history with its plan names, and "Cobrado hoy" of a payment made today moves to B. The current branch of the app is still A.
- [x] AC12. A move of a member in a group membership, or to a branch that is not the user's (also when the request is changed by hand), is refused and changes nothing. Integration tests prove it.
- [x] AC13. After the move, renewing the member offers B's plans and saves in B.

- [x] AC14. A member with three renewals shows three rows, each with its plan, amount, period and payment date; no event appears twice and no row mentions access.
- [x] AC15. A cancelled membership, a gap of more than 7 days, a membership without payment and a group companion each show as R17 and R18 say. Integration tests prove it.

## Constraints

- **Pilot first.** The look rules are applied to one screen (Socios) and the user approves it on a phone before the rest.
- One screen per task, as in spec 002, so each change can be checked alone.
- The spec ships in the same release as release 2 of spec 002 (its T19). The landing page `/Inicio` is not updated with new screenshots until the user says so.
- Real names never go in screenshots in the repository or in the PR: test data only.

## Open questions

None. Decided 2026-12-16: login is included with only the look rules; owners open the app from the home screen icon (iPhone); moving a member moves their whole history, the same rule as the cleanup of spec 002.
