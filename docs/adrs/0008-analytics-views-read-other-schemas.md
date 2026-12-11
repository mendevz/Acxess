# 8. Analytics views read other schemas

## Status

Accepted (2026-12-11).

## Context

To decide which features to build we need real usage data from production (renewals, plans sold, when owners register members). [Spec 001](../specs/001-read-only-production-access/spec.md) gives Claude read access to **non-identifying** data only, through a SQL login. The barrier must live in SQL Server: Claude queries with `sqlcmd` through an SSH tunnel, the app is not in the path.

The answers need data from several modules (`Membership`, `Catalog`, `Identity`), and a module never references another module.

## Decision

- A new module, [`Acxess.Analytics`](../../src/modules/Acxess.Analytics), owns the `Analytics` schema. Its only content is a migration with **plain SQL views** and the role `analytics_reader` (`SELECT` on the schema only).
- The views read the other schemas **at database level**. No C# reference to another module.
- The views expose IDs, dates, amounts, counts and flags (`has_phone`). Never names, phones, emails, photos or text typed by owners.
- The module is registered last, so its migration runs after the tables it reads exist.
- Rejected: C# queries (LINQ) over the other modules' `DbContext`. It would break the module rule, and it cannot enforce permissions: the login reaches SQL Server directly.
- Rejected: `WITH SCHEMABINDING`. It would make another module's migration fail and force it to drop our views.

## Consequences

- If a module renames or drops a column a view uses, the view breaks. [`AnalyticsViewsTests`](../../src/tests/Acxess.IntegrationTests/Analytics/AnalyticsViewsTests.cs) reads every view on a database built from all migrations, so this fails in CI, not in production. The fix is a new Analytics migration with `CREATE OR ALTER VIEW`.
- `analytics_reader` reads the views without any right on the tables thanks to ownership chaining: every schema is owned by `dbo`. Changing a schema owner breaks the views (the same test catches it).
- A new view could expose a personal column by mistake. The same test rejects column names with `name`, `phone`, `email`, `photo`, `note`, `reason` or `description`.
- Later report pages in the app can map these views as read-only entities inside `AnalyticsModuleContext`, still without referencing other modules.
