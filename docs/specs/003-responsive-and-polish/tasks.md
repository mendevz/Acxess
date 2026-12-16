# Tasks 003: Responsive app with one clean look

Spec: [spec.md](spec.md). Plan: [plan.md](plan.md).

One task at a time. Each one needs the user's approval **before** it starts and **after** it is reviewed. Mark `[x]` when its check passes. "Check the screen" means the four steps in [How a task is checked](plan.md#how-a-task-is-checked).

## Part 1: frame and menu

- [x] **T1. Shared classes.** In `input.css`, about eight classes with the exact values of the home (card, buttons, field, section title, list row, status badge). Fields at 16 px below `lg`. Load Inter 500 (used, not loaded today) and drop 300.
  Owner sees: nothing.
  Check: build passes; the home looks the same at 360 px and 1280 px.

- [x] **T2. Top of the phone (R5, R6).** *Approved 2026-12-16; checked in production after the release.* Cause confirmed on an iPhone with the installed icon (see the plan). Viewport, `h-dvh`, safe areas and `theme-color`, as in the plan.
  Owner sees: no strip; pinch zoom works.
  Check: AC4 and AC7 by the user on an iPhone and an Android phone, browser and installed, light and dark. If the iPhone icon still shows the strip, remove it, add it again and check once more.

- [x] **T3. Menu (R1, R2, R3).** `Shared/_AppNav.cshtml` as option A of the design canvas: bottom bar and "Más" sheet on the phone, side bar on the computer. Remove the inline `<nav>` and the tooltips. The bottom bar takes the bottom safe area that the content column has since T2.
  Owner sees: names under the icons; Catálogos on the phone inside "Más".
  Check: AC2, AC3.

- [x] **T4. Screen title (R4).** `Shared/_PageHeader.cshtml` with the home header markup; each screen sets `ViewData["Title"]`.
  Owner sees: the name of the screen at the top.
  Check: every screen shows its name; the home is unchanged.

- [x] **T5. Shared states (R10).** `_ErrorState`, `_FormFeedback` and `_Toast` follow the look rules.
  Owner sees: the same messages, quieter.
  Check the screen: an error and a saved message. Nothing fires `_Toast`, so it was not restyled (T18 deletes it). Empty lists are restyled with their screens (T6, T13).

## Part 2: Socios

- [x] **T6. Pilot: member list.** `DigitalExpedient/Index` and `_MembersList`, with the shared classes.
  Owner sees: the member list with the look of the home.
  Check the screen; **the user approves the look on their phone before T7.** What they change here is applied to all later tasks.

- [x] **T7. Member file.** `_MemberDetails` and `_MemberHistory`.
  Check the screen: edit a member, cancel a membership, open the history.

- [x] **T7b. Activity history (R17 to R20, AC14, AC15).** One row per membership in the member file and in the full history, with integration tests.
  Owner sees: what was paid, which period it covered and the time without a membership.
  Check: tests; a member with renewals, a cancelled membership and a gap, at 360 px and 1280 px.

- [x] **T8. Member modals (R9).** `_EditMemberModal`, `_MemberHistoryModal`, `_AssignCouponModal`, `_CancelSubscriptionModal`, `_DeleteMemberModal`, `_ActionSuccess`, `Shared/_ImageCaptureModal`. No modal goes under the status bar (safe areas).
  Check the screen: each modal at 360 px with the keyboard open; the photo capture still works.

## Part 3: the member's branch

- [x] **T9. Branch in the member file (R13), names after a move (R16).** The label with two or more branches. Plan name from the snapshot when the catalog does not have it; add-on names from the user's branches.
  Owner sees: the member's branch in the file.
  Check: AC10; unit or integration test for a plan and an add-on of another branch.

- [x] **T10. Move command (R14, R15).** `MoveMemberToBranchCommand`, the Billing method in the shared contract, the checks. ADR 0010 (cost: past sales count in the new branch).
  Owner sees: nothing yet.
  Check: integration tests of the plan, including the forged branch and a failure halfway; AC12.

- [x] **T11. "Cambiar sucursal" in the file (R14, R16).** Branch list (pattern of the branch selector), confirmation with the numbers, reload in the new branch. Check the renewal page with a plan of another branch.
  Owner sees: they can move a member.
  Check: AC11 and AC13 in the browser with test data.

## Part 4: Mostrador

- [x] **T12. Mostrador.** `AddRenewMember/Index`, `_MemberForm`, `_MemberList`, `_RenewalSuggestions`, `_FeedbackMessages`, and its modals (`_DuplicateWarning`) with the safe areas.
  Check the screen: register a member with photo, renew one, a group plan, a visit, the duplicate warning of spec 002.

## Part 5: Catalogs

- [x] **T13. Catalog hub.** `Catalog/Index` and `Catalog/Shared/*`.
  Check the screen: filter, empty state, branch selector.
- [x] **T14. Plans.** `Catalog/SellingPlans/*`.
  Check the screen: create and edit a plan, the preview.
- [x] **T15. Access tiers and add-ons.** `Catalog/AccessTiers/*`, `Catalog/AddOns/*`.
  Check the screen: create and edit one of each.
- [ ] **T16. Promotions.** Skipped (2026-12-16): no screen links to it. `Catalog/Promotions/*` stays as it is.
  Check the screen: create and edit a promotion.

## Part 6: login and cleanup

- [x] **T17. Login (R11b).** Look rules and the head of T2, on its own layout.
  Check the screen: log in, wrong password, the loading state; AC4 for login on a phone.
- [x] **T18. Cleanup (R12).** Delete `_Navbar`, `_Sidebar`, `_LateralSlider`, `_Toast` (nothing fires it), the `.active-module`, `.inactive-module` and `.tooltip` blocks (unused since T3), the Ctrl+K handler, and `.form-input-acxess` once every screen uses `.ui-field`.
  Check: AC5 on all of `src/Acxess.Web/Pages`, AC9. AC5 also reaches the 11 px texts of the home and the branch selector: decide with the user.

## Release

- [x] **T19. Release with spec 002.** The same release as T19 of spec 002. `/code-review` only if the user asks. The user publishes; AC1 to AC13 in production (with them, the iPhone and Android check of T2); both specs marked `Done`. `/Inicio` keeps its screenshots until the user says so.
