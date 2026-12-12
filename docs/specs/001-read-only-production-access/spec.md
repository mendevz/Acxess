# Spec 001: Read-only access to production data

Status: **Done** (2026-12-12). Approved 2026-12-10.

## Problem

To design features that owners really use, we need to look at real usage: how many members renew, how long they take, which plans sell. Today the only way into the production database is the deploy key plus the `sa` login: full control of the server and the data. That is too much power for reading, and it would expose customer personal data to Claude, which is not listed as a provider in the privacy notice.

## Goals

1. **The owner of Acxess (Mauro)** can query production for a specific check, including personal data, without being able to change anything.
2. **Claude** can query only **non-identifying** data to analyze usage and propose features.
3. Nobody uses the deploy key or `sa` to read data.
4. Access can be cut in minutes.

## Non-goals

- Dashboards or charts inside the app.
- Write access, data fixes or exports for customers.
- An MCP server (later, on top of this, if we query often).
- Business intelligence tools.

## Who gets what

| Who | Way in | Can read | Cannot |
|---|---|---|---|
| Mauro | SSH tunnel as `acxess-analytics` + SQL login `acxess_readonly` | every table in `AcxessDB` | write, change schema, get a server shell through this user |
| Claude | same tunnel + SQL login `acxess_analytics` | only views in the `analytics` schema | read base tables, see names, phones, emails, photos |

## Requirements

- R1. A dedicated SSH user `acxess-analytics` whose key can **only** forward to the database port on the server's loopback. No shell, no other forwarding.
- R2. SQL Server listens for this access **only on the server's loopback**. Nothing new is reachable from the internet; the firewall does not change.
- R3. SQL login `acxess_readonly`: read every table, nothing else.
- R4. SQL login `acxess_analytics`: `SELECT` on the `analytics` schema only.
- R5. `analytics` views expose IDs, dates, plans, amounts, counts and flags (for example `has_phone`). No names, phones, emails, photo URLs or free text written by owners.
- R6. First views answer: active members per gym; renewals per month; days between expiry and renewal; members who did not come back; plans and add-ons sold; share of members with phone; when owners register members (day and hour).
- R7. Everything is created by code: Ansible for users and logins, a migration for the views. Running the playbook twice changes nothing the second time.
- R8. Passwords live in the production Vault. The `acxess_readonly` password is not stored in any file Claude reads: Mauro types it or takes it from his secret manager.
- R9. Claude Code project settings deny the deploy key and `sa` for queries.
- R10. A runbook explains: open the tunnel, connect with each login, and cut the access.
- R11. The privacy notice says that non-identifying usage data is analyzed to improve the service.

## Acceptance criteria

Each one is checked on the lab VM (`acxess-lab`, Multipass) first, then on production.

- [x] AC1. `ssh -N -L 14330:127.0.0.1:1433 acxess-analytics@<server>` opens a tunnel, and `sqlcmd -S 127.0.0.1,14330` reaches the database through it.
- [x] AC2. `ssh acxess-analytics@<server>` gives no shell, and forwarding to any other host or port is refused.
- [x] AC3. From outside the server, port 1433 is closed (as today).
- [x] AC4. `acxess_readonly` can `SELECT` from any table; `INSERT`, `UPDATE`, `DELETE` and `CREATE` fail with a permission error.
- [x] AC5. `acxess_analytics` can `SELECT` every `analytics` view; `SELECT` on a base table (for example `Membership.Members`, `[Identity].AspNetUsers`) fails with a permission error; any write fails.
- [x] AC6. A query over `INFORMATION_SCHEMA.COLUMNS` for the `analytics` schema shows no column with names, phones, emails, photos or owner free text.
- [x] AC7. The views answer every question in R6 with real data.
- [x] AC8. A second run of the playbook reports `changed=0` for these tasks.
- [x] AC9. No password appears in the repository or in Claude's context.
- [x] AC10. Following the runbook, removing the key or disabling the login cuts the access in under 5 minutes.
- [x] AC11. The privacy notice in production has the R11 line.

## Constraints

- The repository is public: no IPs, hostnames of real servers or secrets in this spec, the plan or the runbook.
- Module rule: modules never reference each other. Views read several schemas, so where they live must respect this (see open questions).
- Lab first (the `acxess-lab` VM), production second, like every infrastructure change.

## Decisions (answers to the open questions)

1. **A new small module, `Acxess.Analytics`**, owns the `analytics` schema and a migration that creates the views with plain SQL. It reads the other schemas only at database level, never by code reference. Cost: if another module renames a column, a view breaks; an integration test that queries every view makes that fail in CI, not in production. The module may later serve report screens (not in this spec).
2. **Every view carries `IdTenant`** so we can look at one gym. One owner can run several gyms (each its own tenant, linked to the owner in `[Identity].TenantsUsers`): views also carry a **pseudonymous owner key** (the owner's internal number, never name or phone) so the analysis can group branches of the same owner.
3. **One SSH user** (`acxess-analytics`) for both logins.
4. Publishing the database port on the host loopback **does not change** backups or the lab override.
