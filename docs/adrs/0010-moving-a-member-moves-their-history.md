# 10. Moving a member moves their history

## Status

Accepted (2026-12-16).

## Context

A member registered in the wrong branch, or who changes branch, has to be moved ([spec 003](../specs/003-responsive-and-polish/spec.md), R14). Each branch is a tenant and every row belongs to one, so the question is what happens to the memberships and payments the member already has.

## Decision

Everything moves with the member: memberships, add-ons, payments and payment lines, all or nothing, with the same IDs ([`MoveMemberToBranchCommand`](../../src/modules/Acxess.Membership/Application/Features/Members/Commands/MoveMemberToBranchHandler.cs)). It is the rule of the one-time cleanup of spec 002.

A member who is or was in a group membership is not moved: the move would leave the history of the others in another branch.

- Rejected: move only the member record. The old history would be hidden by the tenant filter, in the file of the member and nowhere else to be seen.
- Rejected: copy the member to the new branch and keep the old one. It creates the duplicates that spec 002 removed.

## Consequences

- **Past sales count in the new branch.** The totals of the old branch go down and those of the new one go up, "Cobrado hoy" included. The screen says so before confirming.
- Old memberships keep the plan and add-on of the old branch. The name of the plan is stored at the sale; add-on names are read from all the branches of the owner.
- Coupons do not move: they belong to a promotion of the old branch, and the app does not redeem them yet. Revisit it when it does.
- Payment methods are not changed.
