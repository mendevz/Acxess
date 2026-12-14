# 9. The request says its branch

## Status

Accepted (2026-12-14).

## Context

One owner can have several branches. Each branch is a tenant, and every query is filtered by `ICurrentTenant.Id`. Until now that value was a claim in the login cookie: working in another branch meant signing in again with another claim. Two open tabs share the login cookie, so a form opened for one branch could be saved in another.

[Spec 002](../specs/002-branches-and-clear-home/spec.md) needs to renew and register in any branch of the owner without switching first.

## Decision

[`CurrentTenantService`](../../src/shared/Acxess.Infrastructure/Services/CurrentTenantService.cs) decides the tenant of each request, in this order:

1. The branch named by the request: header `X-Branch` (HTMX), then `?branch=` (links). If it is not one of the user's branches, there is **no tenant**: queries return nothing and commands fail.
2. The remembered branch: cookie `Acxess.Branch`. If it is not one of the user's branches, it is ignored.
3. The default branch: the `IdTenant` claim.

The user's branches come from the `AvailableTenants` claim, inside the encrypted login cookie. The header, the link and the `Acxess.Branch` cookie can be changed by anyone: they only choose among those branches.

- Rejected: keep switching the session. It is less code, but two tabs can save in the wrong branch.
- Rejected: pass the branch to each command. Every handler would need its own check, and forgetting one exposes another gym.

## Consequences

- Modules, handlers and query filters do not change: they keep asking `ICurrentTenant.Id`.
- There is one door, so a mistake there affects everything. [`CurrentTenantServiceTests`](../../src/tests/Acxess.UnitTests/Infrastructure/CurrentTenantServiceTests.cs) covers every step with own, foreign and invalid branches.
- Query filters must return **nothing** when there is no tenant, never everything. An integration test checks it for members and memberships.
- Forms must name their branch. A form that does not uses the remembered one.
- If a user loses a branch, or the branch is disabled, they can still work in it for up to 7 days, until the claim is refreshed. Before, they could stay in it but not switch to it. Accepted because no screen removes access today, and a shorter refresh could log owners out again (the 7 days were set for that). Revisit it when the app has employees.
