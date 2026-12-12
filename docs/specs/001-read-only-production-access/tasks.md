# Tasks 001: Read-only access to production data

Spec: [spec.md](spec.md). Plan: [plan.md](plan.md).

Mark each task `[x]` when its check passes. "User" means the user types it; "Agent" means Claude writes it and explains it.

## PR 1: analytics module (code)

- [x] **T1. Empty module.** Agent: `Acxess.Analytics` project (copy of the Marketing shape: `.csproj`, `AddAnalyticsModule`, `AnalyticsModuleContext` with `HasDefaultSchema("analytics")` and history table `__AnalyticsMigrationsHistory`, seeder that calls `MigrateAsync`). Add to the solution, `Acxess.Web.csproj`, `Program.cs` (registered **last**) and `DOCKERFILE`.
  Check: `dotnet build src/Acxess.sln` passes; `grep Analytics src/Acxess.Web/DOCKERFILE` shows the `COPY`.

- [x] **T2. Migration with role and views.** Agent: one migration that creates the schema, the role `analytics_reader` with `GRANT SELECT ON SCHEMA::analytics`, and the 8 views of the plan. `Down` drops them. User runs `dotnet ef migrations add` (command in [development.md](../../development.md)).
  Check: `dotnet ef migrations script` for the module shows `CREATE ROLE`, `GRANT` and 8 `CREATE VIEW`.

- [x] **T3. Integration tests.** Agent: `AnalyticsViewsTests` and `__AnalyticsMigrationsHistory` in Respawn's ignore list. Tests:
  1. every view in `analytics` answers `SELECT TOP 0 *`;
  2. no column in `INFORMATION_SCHEMA.COLUMNS` of `analytics` matches `name|phone|email|photo|note|reason|description`, except `has_*` (AC6 in CI);
  3. a `USER ... WITHOUT LOGIN` in `analytics_reader` can read a view, and gets a permission error on `Membership.Members`, `[Identity].AspNetUsers` and on an `INSERT` (AC5 in CI);
  4. one member with two memberships gives one row in `renewals` with the right `days_gap`.
  Check: `dotnet test src/Acxess.sln` green (Docker running).

- [x] **T4. Privacy notice line (R11).** Agent: new item in section 4 of `Privacidad.cshtml`.
  Check: user opens `/Privacidad` locally and reads the line.

- [x] **T5. Docs for the module.** Agent: row in `docs/architecture.md` and `docs/development.md`; ADR 0008 (views read other schemas: cost and the test that guards it).
  Check: links open in GitHub preview.

- [x] **T6. PR 1.** Agent runs `/code-review`. User commits, opens the PR, merges, creates the release.
  Check: deploy workflow green; on the lab VM (with this version) `SELECT name FROM sys.views WHERE schema_id = SCHEMA_ID('analytics')` as admin lists 8 views.

## PR 2: access (infrastructure)

- [x] **T7. Secrets and key (user only).**
  - `ssh-keygen -t ed25519 -f ~/.ssh/acxess_analytics` (with passphrase).
  - `ansible-vault edit` nonprod and production: add `vault_db_readonly_password` and `vault_db_analytics_password`.
  - Store the analytics password in the keyring: `secret-tool store --label='Acxess analytics' service acxess login acxess_analytics`.
  - Keep the readonly password in the secret manager only.
  Check: `secret-tool lookup service acxess login acxess_analytics >/dev/null && echo ok` prints `ok` (user runs it, the password is not shown).

- [x] **T8. Playbook `analytics-access.yml`.** Agent: SSH user, key (`exclusive: true`), `10-analytics.conf` with `validate`, handler to reload `ssh`, SQL task (stdin script, `PWDCOMPARE`, `CHANGED` marker, never `ENABLE`). `analytics_public_key_file` in `group_vars/all/vars.yml`.
  Check: `ansible-playbook --syntax-check analytics-access.yml`; `ansible-lint` if installed.

- [x] **T9. Local client and script.** User installs `sqlcmd` (go-sqlcmd) locally. Agent writes `infrastructure/scripts/analytics-sql.sh` and `infrastructure/analytics/r6-questions.sql`.
  Check: `shellcheck infrastructure/scripts/analytics-sql.sh` clean; `sqlcmd --version` works.

- [x] **T10. Claude Code settings (R9).** Agent writes `.claude/settings.json` with the deny rules of the plan.
  Check: in a new Claude session, ask Claude to run `sqlcmd -S 127.0.0.1,14330 -U sa -Q "SELECT 1"` and `ssh -i ~/.ssh/acxess_lab_deploy ...`: both are blocked before running.

- [x] **T11. Runbook (R10).** Agent writes `docs/runbooks/read-only-production-access.md`: open the tunnel, connect with each login, run the R6 questions, cut access (empty `~acxess-analytics/.ssh/authorized_keys` on the server; `ALTER LOGIN ... DISABLE`), restore access, rotate a password. Ends with "Done when". Steps are marked tested only after T12. Update the `CLAUDE.md` safety rule to link it.
  Check: user reads it and every command has an explanation.

## Lab VM (`acxess-lab`, Multipass)

Create it with [new-server.md](../../runbooks/new-server.md) (lab column), with `-e app_version=v1.15.0` or later.

- [x] **T12. Apply on the lab VM.** User: `ansible-playbook analytics-access.yml -e ansible_host="$NEW_IP" --check --diff`, then without `--check --diff`, then a second time. Last, drop one login as admin and run it again: the playbook must link the database user to the new login (the case of a restored backup).
  Check: second run `changed=0` (AC8). Also `sudo sshd -T -C user=acxess-admin,host=x,addr=127.0.0.1 | grep -i allowtcpforwarding` unchanged for the admin.

- [x] **T13. Acceptance on the lab VM.** One row per check, results noted in the runbook:
  | AC | Who runs it | Command (summary) |
  |---|---|---|
  | AC1 | user | `ssh -N -L 14330:127.0.0.1:1433 acxess-analytics@<vm-ip>` + `sqlcmd -S 127.0.0.1,14330 -U acxess_readonly -Q "SELECT 1"` |
  | AC2 | user | `ssh acxess-analytics@<vm-ip>` → no shell; `ssh -N -L 15000:127.0.0.1:22 ...` → forward refused |
  | AC3 | user | from the laptop, `nc -zv <vm-ip> 1433` → refused/timeout |
  | AC4 | user | as `acxess_readonly`: `SELECT TOP 1` ok; `INSERT`, `UPDATE`, `DELETE`, `CREATE TABLE` → error 229/262 |
  | AC5 | agent (script) | views ok; `Membership.Members`, `[Identity].AspNetUsers`, writes → error 229 |
  | AC6 | user | as `acxess_readonly`: column list of `analytics` |
  | AC7 | agent (script) | `r6-questions.sql` runs and returns rows for each question. Only that: reading the numbers is done with the user when designing features |
  | AC8 | user | T12 second run |
  | AC9 | user + agent | `git grep -n -i password` shows no value; agent confirms no password in its context |
  | AC10 | user | timed: disable login + remove key → new tunnel and new login fail; under 5 min; then restore |
  Check: all rows pass. Also verify `OwnerKey` is each tenant's admin (plan risk).

## Production

- [ ] **T14. Apply on production.** Same as T12 with `-i inventory-production.ini`, the production Vault and `-e ansible_user=acxess-admin -K` (without dropping a login). Stop if any task outside this playbook would change.
  Check: second run `changed=0`.

- [ ] **T15. Acceptance on production.** Repeat T13, plus AC11: open `/Privacidad` in production and read the line.
  Check: all AC boxes in [spec.md](spec.md) ticked; spec status `Done`.
