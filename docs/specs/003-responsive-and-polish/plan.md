# Plan 003: Responsive app with one clean look

Spec: [spec.md](spec.md). Status: **Approved** (2026-12-16).

No database migration, no infrastructure change, no new dependency. Razor views, `wwwroot/css/input.css` and a few lines of Alpine.js, plus one command to move a member (R14).

## The main decision: how every screen gets the look of the home

| Option | How | Problem |
|---|---|---|
| A. Copy the classes | Each screen copies the Tailwind classes of the home | The same long class lists in some 40 files; the next change drifts again |
| **B. A few shared classes (chosen)** | `input.css` gets a short list of classes with the exact values of the home: card, primary and secondary button, field, section title, list row, status badge. Screens use them; layout stays in plain Tailwind | One more place to read. Kept to about eight classes. `.form-input-acxess` already works this way |

The home is not touched: it is approved and its values are the source. Every value comes from the home or from option A of the [design canvas](https://claude.ai/artifact/8NQK1HH2v3DLNH19JC6qX6); the task that needs a value reads it there, it does not invent it.

The breakpoint is `lg` (1024 px), the one the home uses: below it, bottom bar and phone layout; from it, side bar.

## Menu and frame

| Requirement | How |
|---|---|
| R1, R2, R3 menu | A new partial `Shared/_AppNav.cshtml`, rendered by `_Layout.cshtml` in place of the inline `<nav>`. Bottom bar below `lg`, side bar from `lg`, as option A. The current item comes from the existing `GetNavLinkClass` logic, moved into the partial |
| "Más" sheet | The same pattern as the branch selector of spec 002 (`_TenantSwitcher.cshtml`): Alpine `open`, a backdrop, a panel from the bottom. Copied, not shared: two small blocks are simpler than a generic component |
| R4 screen title | A partial `Shared/_PageHeader.cshtml` with the markup of the home header (dark band on the phone, title on the page on a computer). Title from `ViewData["Title"]`, the branch selector only where the page asks for it |
| R5 top of the phone | See below |
| R6 zoom | Remove `maximum-scale=1.0, user-scalable=no` from the viewport. Fields get `text-base` (16 px) below `lg`, so iOS does not zoom on focus |

### The strip at the top (R5)

Seen on an iPhone, app opened from the home screen icon (screenshot of 2026-12-16, kept outside the repository). The clock area shows the light page background, with dark text, above the dark menu.

| Cause in `_Layout.cshtml` | Status |
|---|---|
| The viewport has no `viewport-fit=cover`, so the page does not draw behind the status bar and the phone fills that area with the light page background | Confirmed by the screenshot |
| The body is `h-screen` (100vh): in the browser, 100vh is taller than the visible area, so the bottom bar can hide | Fixed together; matters for the new bottom bar |
| `theme-color` follows the system theme, but the app theme is the user's choice: in the browser the bar can have the wrong colour | Fixed together; not what the screenshot shows |

Fix (T2): `viewport-fit=cover`; `h-dvh` instead of `h-screen`; the body is dark (`slate-900`, the menu colour) and padded with `env(safe-area-inset-top)` and the sides, one place for every screen. The content column takes `env(safe-area-inset-bottom)` with the page colour; T3 moves that to the bottom bar. One `theme-color` tag, `#0f172a`, in both themes (the top is dark in both, so no script). Login gets the same head and dark body. Elements pinned to an edge (toast, photo close buttons, branch sheet) add the inset; centred modals are handled with their screens (T8, T12).

The dark body is also the fallback: there are [reports](https://bugs.webkit.org/show_bug.cgi?id=301994) that since iOS 26.1 an installed web app may not draw behind the status bar; then the phone fills that area with the page colour, which is now the menu colour. An installed iPhone app may keep what it had when it was installed: if the strip stays after the release, the owner removes the icon and adds it again.

It can only be checked over HTTPS on a real phone (the login cookie is `Secure`), so AC4 and AC7 are checked after the release (T19).

## Moving a member (R13 to R16)

The same rule as the cleanup script of spec 002 (`infrastructure/scripts/cleanup-duplicate-members.sql`, rule 3), now as a command in the app. ADR 0010 records the cost: past sales count in the new branch.

| Part | How |
|---|---|
| R13 label | `GetMemberDetailQuery` already runs in the member's branch; the file shows that branch's name from the user's branch list (`ICurrentTenant`), only with two or more |
| Command | `MoveMemberToBranchCommand(IdMember, IdTenantTarget)` in Membership. It updates `IdTenant` of the member, its memberships (as owner), add-ons and companion rows. Billing gets one method in `IBillingIntegrationService` (shared contract, no module reference) that moves the member's payments and lines. `TransactionalBehavior` wraps both, as registration does today: all or nothing |
| R15 checks | Before changing anything: the target is one of the user's branches (the check of ADR 0009) and differs from the current one; the member is in no group membership, as owner with companions or as a companion |
| Reading the request | The command runs with `X-Branch` = the member's branch, so the tenant filter finds the member; the target goes in the command and is checked |
| Confirmation numbers | A small query counts memberships and payments of the member, shown before confirming |
| R16 names | The plan name in the file comes from `Subscription.SellingPlanName` (a snapshot that already exists) when the catalog of the new branch does not have the plan. Add-on names have no snapshot: their lookup reads the user's branches with the extension method of spec 002 (`IgnoreQueryFilters` plus the branch list) |
| After the move | The file reloads with `?branch=` of the new branch. The remembered branch (cookie) is not written: R3 of spec 002 |
| R16 renewal | Check that the renewal page does not break when the last plan belongs to another branch: it must offer the new branch's plans |

Tests (integration, two tenants): a move with a current membership and payments; refused for a group membership; refused for a foreign branch, also forged; nothing changes when one part fails.

## Activity history (R17 to R19)

No migration: every payment line already stores its membership (`MemberTransactionDetail.IdSubscription`).

| Piece | Change |
|---|---|
| `GetMemberHistoryHandler` | Returns memberships (through `SubscriptionMembers`, so companions are included) instead of events, and computes the gaps |
| `IBillingIntegrationService` | Payments looked up by membership, not by payer, with the payer's name; plus the member's payments without a membership. Replaces `GetMemberTransactionsAsync` if nothing else calls it |
| `_MemberHistory` and `_MemberHistoryModal` | Share one partial for the rows |
| Tests | Integration tests of the query for AC14 and AC15 |

Plan and add-on names come from the snapshots already stored, so the history of a moved member (R16) needs no catalog lookup. Dates are shown in the gym's time zone and in `es-MX` (the app sets no culture). T7b goes before T8, so the history modal is restyled once.

## Screens

One screen per task. The rule in every one: change classes and wrappers, **never** `id`, `name`, `hx-*`, `x-*` or `asp-*` attributes, the order of fields, or the text of buttons. That keeps HTMX, Alpine and the forms working and the owner's habits intact.

| Screen | Files | Main change |
|---|---|---|
| Socios (pilot) | `Membership/DigitalExpedient/Index`, `_MembersList` | Look rules; list rows fit 360 px |
| Member file | `_MemberDetails`, `_MemberHistory` | Look rules (76 responsive rules today: fewer layout fixes) |
| Member modals | `_EditMemberModal`, `_MemberHistoryModal`, `_AssignCouponModal`, `Shared/_ImageCaptureModal` | R9: full height on the phone, inner scroll, main button reachable |
| Mostrador | `Membership/AddRenewMember/*` | Look rules; same flow |
| Catalog hub | `Catalog/Index`, `Catalog/Shared/*` | Responsive hub and shared filter and empty states |
| Plans | `Catalog/SellingPlans/*` | List as rows on the phone, form in one column |
| Access tiers, add-ons | `Catalog/AccessTiers/*`, `Catalog/AddOns/*` | Tables become rows on the phone |
| Promotions | `Catalog/Promotions/*` | Skipped (2026-12-16): no screen links to it |
| Login | `Identity/Login` | Look rules, frame fix of T2; its own layout stays |
| Shared states | `Shared/_ErrorState`, `_FormFeedback`, `_Toast` | R10: one look, done before the screens so they reuse it |

## How a task is checked

Views have no automated tests, so each screen task is checked by hand, with test data:

1. `dotnet build Acxess.sln` (Tailwind creates new classes only on build).
2. The screen at 360 px and at 1280 px, light and dark (browser device mode is enough until T2's real phone check).
3. The flows of that screen still work (AC6 for its part).
4. The AC5 search on its files:

   ```bash
   grep -rnE 'uppercase|tracking-wide|backdrop-blur|gradient|text-\[(9|10|11)px\]|animate-|shadow-' <files>
   ```

   What it finds must be `animate-spin` or a shadow on a modal, sheet, dropdown or toast.

`dotnet test Acxess.sln` runs at the end of each part.

## Risks

| Risk | What we do |
|---|---|
| The owner looks for a button and it moved | Same fields, order and button text; the pilot is approved on a phone first |
| A form or HTMX call stops working after a markup change | Attributes listed above are not touched; each task walks the flows of its screen |
| The top strip can only be proved on a real phone | T2 is checked by the user on iPhone and Android, browser and installed (AC4) |
| Dark mode left with a light box | Every task checks both modes (AC8) |
| A move leaves part of the history in the old branch | One transaction; a test makes the second part fail and checks that nothing changed |
| A big release (spec 002 release 2 plus this spec) | One commit per task; each can be reverted alone. Going back is publishing the previous version |

## Pull request

One, at the end of the spec (decided 2026-12-16), with one commit per task.

| Part | Tasks |
|---|---|
| 1. Frame and menu | T1 to T5 |
| 2. Socios | T6 to T8 |
| 3. The member's branch | T9 to T11 |
| 4. Mostrador | T12 |
| 5. Catalogs | T13 to T16 |
| 6. Login and cleanup | T17, T18 |

Release: T19, together with T19 of spec 002.

## Who does what

| Agent | User |
|---|---|
| Explains each task and its impact before starting, writes the change, explains the result and what to look at | Approves each task before it starts, reviews it at 360 px and 1280 px in light and dark mode, tries it on their phone |
| Prepares the commands | Commits, pushes, merges, publishes the release, checks AC4 on real phones |
