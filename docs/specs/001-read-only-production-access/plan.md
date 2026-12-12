# Plan 001: Read-only access to production data

Spec: [spec.md](spec.md). Status: **Approved** (2026-12-11).

## What already exists (no change)

| Requirement | Why it is already done |
|---|---|
| R2 | [`docker-compose.prod.yml`](../../../src/docker-compose.prod.yml) publishes the database as `127.0.0.1:1433:1433`. The SSH tunnel reaches it there. No compose change, no firewall change, backups and the lab override are untouched (spec decision 4). |
| AC3 | Same line: Docker binds only the loopback, so port 1433 stays closed from outside. |

## How it works

```text
Mauro / Claude ──ssh -N -L 14330:127.0.0.1:1433──▶ acxess-analytics@server ──▶ 127.0.0.1:1433 (SQL Server)
                                                                                 ├─ acxess_readonly  → role db_datareader
                                                                                 └─ acxess_analytics → role analytics_reader → SELECT on schema analytics
```

| Piece | Where | Created by |
|---|---|---|
| Schema `analytics`, its views, role `analytics_reader` with `GRANT SELECT ON SCHEMA::analytics` | new module `src/modules/Acxess.Analytics` | EF migration (runs in the migrator on every release) |
| SSH user `acxess-analytics`, its key, its `sshd` rules | new playbook `infrastructure/ansible/analytics-access.yml` | Ansible |
| Logins `acxess_readonly`, `acxess_analytics`, their database users and role membership | same playbook | Ansible, T-SQL through `docker exec` |
| Passwords | `vault_db_readonly_password`, `vault_db_analytics_password` in each Vault | the user |

### Why the analytics login cannot read base tables

`analytics_reader` gets `SELECT` only on the `analytics` schema. A view in `analytics` can still read `Membership.Members` because of **ownership chaining**: all schemas are owned by `dbo` (EF creates them as `sa`), so SQL Server checks permission only on the view, not on the tables behind it. The login gets nothing on the base tables, so a direct `SELECT` fails (AC5). If someone ever changes a schema owner, the views stop working: the integration test catches it.

### Why grants live in the migration and logins in Ansible

- The role and its grant are versioned with the views, and an integration test checks them in CI (`CREATE USER ... WITHOUT LOGIN` + `EXECUTE AS USER`). No server needed.
- Logins hold passwords, and passwords live only in the Vault ([ADR 0006](../../adrs/0006-ansible-vault-is-the-only-source-of-secrets.md)), so Ansible creates them.

### Why a separate playbook

`site.yml` runs on an empty server, before the database container exists. The SQL tasks need the database running **and** the release with the analytics migration deployed (the role must exist). `analytics-access.yml` runs after a deploy. It also holds the SSH user, so cutting or rebuilding this access is one file.

## Design details

### SSH user (R1, AC2)

- User `acxess-analytics`, shell `/usr/sbin/nologin`, no password, no groups.
- `authorized_key` with `exclusive: true` (one key; rotating it removes the old one). The public key file path is `analytics_public_key_file` in `group_vars/all`: one personal key for every server.
- `/etc/ssh/sshd_config.d/10-analytics.conf`, checked with `validate: /usr/sbin/sshd -t -f %s`:

  ```text
  Match User acxess-analytics
      AllowTcpForwarding local
      AllowStreamLocalForwarding no
      PermitOpen 127.0.0.1:1433
      X11Forwarding no
      AllowAgentForwarding no
      PermitTTY no
      ForceCommand /usr/sbin/nologin
  ```

  The server enforces these rules, so they hold even if the key line changes.

### SQL logins (R3, R4, R7, R8)

One task pipes a T-SQL script to `sqlcmd` inside the container:

- `docker exec -i -e SQLCMDPASSWORD sql_acxess_container /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -d AcxessDB -b`, with `SQLCMDPASSWORD` set by Ansible `environment:` from `vault_db_password`. The script goes in through `stdin`, so no password appears in the process list. `no_log: true`.
- The `sa` login is used here to **administer**, like the migrator does. It never reads data for analysis.
- Idempotent: the script creates a login only if missing, changes its password only if `PWDCOMPARE` says it differs from the Vault, and adds role membership only if missing. Each change prints `CHANGED`; the task uses `changed_when: "'CHANGED' in result.stdout"` (AC8).
- The script **never enables** a login. A login disabled to cut access stays disabled after the next playbook run (AC10). Enabling it again is a runbook step.
- Passwords are escaped for T-SQL (`replace("'", "''")`).
- `acxess_readonly` → member of `db_datareader`. No other right, so writes and `CREATE` fail (AC4).
- `acxess_analytics` → member of `analytics_reader`. `DEFAULT_DATABASE = AcxessDB` for both.

### Views (R5, R6)

Plain SQL in one migration of `AnalyticsModuleContext` (no entities, `HasDefaultSchema("analytics")`, history table `analytics.__AnalyticsMigrationsHistory`). Every view has `IdTenant` and `OwnerKey`.

`OwnerKey` = `MIN(UserNumber)` from `[Identity].TenantsUsers` for the tenant: the admin user created when the gym is registered ([`RegisterTenantHandler`](../../../src/modules/Acxess.Identity/Application/Features/Tenants/Commands/RegisterTenant/RegisterTenantHandler.cs)). To check on the lab VM: the system user is not linked to any tenant.

| View | One row per | Columns (no names, phones, emails, photos, free text) |
|---|---|---|
| `analytics.tenants` | gym | `IdTenant`, `OwnerKey`, `IsActive`, `CreatedAt`, `TimeZoneId` |
| `analytics.members` | member | `IdMember`, `IsDeleted`, `CreatedAt`, `has_phone`, `has_email`, `has_photo` |
| `analytics.subscriptions` | membership sold | `IdSubscription`, `IdMemberOwner`, `IdSellingPlan`, `StartDate`, `EndDate`, `PriceSnapshot`, `CreatedAt`, `is_cancelled`, `CancelledAt`, `member_count` |
| `analytics.subscription_members` | member in a membership | `IdSubscription`, `IdMember`, `Owner` |
| `analytics.subscription_addons` | add-on sold | `IdSubscription`, `IdAddOn`, `PriceSnapshot` |
| `analytics.selling_plans` | plan | `IdSellingPlan`, `TotalMembers`, `DurationInValue`, `DurationUnit`, `Price`, `IsActive` |
| `analytics.addons` | add-on | `IdAddOn`, `Price`, `IsVisit`, `IsActive` |
| `analytics.renewals` | membership bought by a member who already had one | `IdMember`, `IdSubscription`, `CreatedAt`, `StartDate`, `PreviousEndDate`, `days_gap` (negative = bought before the previous coverage expired) |

Left out on purpose: `SellingPlanName`, `AddOn.Name`, `AddOnKey`, `Notes`, `CancellationReason`, `Tenant.Name`, `MemberTransactions.Member`, `MemberTransactionDetails.Description`. Plan and add-on names are typed by owners (R5 says no owner free text): plans are described by duration, size and price instead. Payments (`Billing`) are not in R6, so no view for them yet.

`renewals` goes over the member's non-cancelled memberships (through `subscription_members`, so group plans count for every member) in purchase order. `PreviousEndDate` is the latest `EndDate` of everything bought before (memberships can overlap). `days_gap` counts from `CreatedAt`, not `StartDate`: the domain starts an early or grace-period renewal on the previous `EndDate`.

Times stay in UTC as stored. "When owners register members" converts with the gym's `TimeZoneId` in the query, not in the view.

### R6 questions → views

Saved as `infrastructure/analytics/r6-questions.sql`, one query per question, run with the analytics login.

| Question | Views |
|---|---|
| Active members per gym | `subscriptions` + `subscription_members` where `EndDate` is not past and it is not cancelled (same rule as `Subscription.IsActive`) |
| Renewals per month | `renewals` grouped by month of `CreatedAt` |
| Days between expiry and renewal | `renewals.days_gap` |
| Members who did not come back | `subscription_members` + `subscriptions`: last `EndDate` in the past, no later membership |
| Plans and add-ons sold | `subscriptions` + `selling_plans`; `subscription_addons` + `addons` |
| Share of members with phone | `members.has_phone` |
| When owners register members | `members.CreatedAt` converted with `tenants.TimeZoneId`, grouped by weekday and hour |

### Claude's side (R8, R9, AC9)

- **Mauro opens the tunnel** in his own terminal. Claude does not need the SSH key.
- `infrastructure/scripts/analytics-sql.sh "<query>"`: takes the password from the user's keyring (`secret-tool lookup service acxess login acxess_analytics`), sets `SQLCMDPASSWORD` and runs `sqlcmd -S 127.0.0.1,14330 -U acxess_analytics -d AcxessDB -C -Q`. Claude runs this script and only sees query results.
- `.claude/settings.json` (committed, no secrets) denies:
  - any command with the deploy key (`acxess-prod-deploy`, `acxess_lab_deploy`) or `acxess-deploy@`;
  - `sqlcmd` with `-U sa` and any command with `acxess_readonly`;
  - `secret-tool` (outside the script), `ansible-vault view|decrypt|edit`.
- Honest limit: deny rules are a fence, not a wall. The real guarantee is in SQL Server: even with the analytics password, only the views are readable.
- Cost: denying `-U sa` also blocks Claude from querying the **local** database. The user can still do it.

### Privacy notice (R11)

New item in section 4 of [`Privacidad.cshtml`](../../../src/Acxess.Web/Pages/Privacidad.cshtml): «Analizar datos de uso que no identifican a nadie (por ejemplo, cuántas membresías se renuevan) para mejorar el servicio.»

## Files

| File | Change |
|---|---|
| `src/modules/Acxess.Analytics/` | new: `.csproj`, `AnalyticsModuleExtensions.cs`, `Infrastructure/Persistence/AnalyticsModuleContext.cs`, `AnalyticsSeeder.cs`, `Migrations/` |
| `src/Acxess.sln`, `src/Acxess.Web/Acxess.Web.csproj` | add the project |
| `src/Acxess.Web/Program.cs` | `AddAnalyticsModule()` **last** (seeders run in registration order; the views need the other tables) |
| `src/Acxess.Web/DOCKERFILE` | `COPY` the new `.csproj` for restore |
| `src/tests/Acxess.IntegrationTests/Setup/CustomWebApplicationFactory.cs` | ignore `__AnalyticsMigrationsHistory` in Respawn |
| `src/tests/Acxess.IntegrationTests/Analytics/AnalyticsViewsTests.cs` | new |
| `src/Acxess.Web/Pages/Privacidad.cshtml` | R11 line |
| `infrastructure/ansible/analytics-access.yml` | new playbook |
| `infrastructure/ansible/group_vars/all/vars.yml` | `analytics_public_key_file` (one personal key for every server) |
| `infrastructure/ansible/group_vars/{nonprod,production}/vault.yml` | **the user** adds two passwords |
| `infrastructure/analytics/r6-questions.sql` | new |
| `infrastructure/scripts/analytics-sql.sh` | new |
| `.claude/settings.json` | new, deny rules |
| `docs/runbooks/read-only-production-access.md` | new (R10) |
| `docs/adrs/0008-analytics-views-read-other-schemas.md` | new: the cost of decision 1 |
| `docs/architecture.md`, `docs/development.md` | one row each for the new module |
| `CLAUDE.md` | safety rule points to the runbook instead of "once it exists" |

## Who does what

| Step | Agent (Claude) | User |
|---|---|---|
| Module, migration, tests, script, playbook, docs | writes and explains | reviews, runs `dotnet test`, commits |
| SSH key `~/.ssh/acxess_analytics` (with passphrase) | gives the command | runs `ssh-keygen` |
| Vault passwords | never sees them | `ansible-vault edit`, then stores the analytics password with `secret-tool store` |
| Install `sqlcmd` locally | gives the command | installs |
| Release | — | GitHub Release (deploys the migration) |
| Playbook on the lab VM, then production | gives commands | `--check --diff`, then apply, then second run for `changed=0` |
| Acceptance checks | runs the analytics ones through the script | runs SSH, `acxess_readonly` and cut-off checks |

## Order

1. Code PR (module, views, tests, privacy line) → merge → release. Harmless alone: the views exist, nobody can log in yet.
2. Playbook, script, settings, runbook PR → merge.
3. Lab VM (`acxess-lab`): install the release, run the playbook, check AC1–AC10.
4. Production: same, plus AC11.
5. Spec `Done`.

## Risks

| Risk | What we do |
|---|---|
| A module renames a column and a view breaks | integration test selects every view; migration fails in CI, not in production |
| The analytics migration runs before the tables it reads exist (new database) | register the module last; the integration test builds a database from zero, so it covers this |
| A `Match` block in `sshd_config.d` affects other users | check with `sshd -T -C user=acxess-analytics,host=x,addr=127.0.0.1` and the same for the admin user before closing the old session |
| Locked out of SSH by a bad `sshd` file | `validate:` in the task; keep an open admin session while testing |
| `OwnerKey` picks the wrong user | check on the lab VM that each tenant's `MIN(UserNumber)` is its admin |
| A new view later exposes a personal column | integration test rejects column names with `name`, `phone`, `email`, `photo`, `note`, `reason`, `description` (except `has_*`) |
| The analytics password reaches Claude's context | script reads it from the keyring; deny rules; if it leaks, it only opens the views. Rotate in the Vault and rerun the playbook |
| `secret-tool` not available on the user's machine | ask before task 9; any keyring command works, only one line of the script changes |
