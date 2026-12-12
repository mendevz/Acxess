# CLAUDE.md

Guide for Claude Code (and any agent) working in this repository. Read it before changing anything.

## The product in one paragraph

Acxess lets a gym owner (boxes, gyms, martial-arts academies) manage **members and their memberships** from any device: register a member, renew, see their history. A daily WhatsApp report tells the owner who expires today. **Only the owner uses the app**: members never log in, and there is **no access control** (no turnstiles, fingerprints, check-ins). Two paying gyms today. Build only what owners really use: small, working features over many half-done ones.

## Talking to the user

- Answer in **Spanish**. Docs, ADRs and runbooks in the repo are in **English**. UI text is **Spanish**.
- The user is learning DevOps/SRE: they type infrastructure commands themselves. Explain every command and every code block you give them, line by line.
- **The user writes and runs the commits.** When a change is ready, say so, list what changed and suggest the `git add` paths; do not commit for them. Push, merge or release only when the user asks. Do not start Docker unless asked.

## Commands

All from `src/`. More detail in [docs/development.md](docs/development.md).

| Task | Command |
|---|---|
| Run everything like production | `cp .env.template .env` (works as is), then `docker compose up --build` (`Ctrl+Shift+B` in VS Code) |
| Run the app with `dotnet` | `docker compose up -d acxess-db acxess-redis seq`, then `ASPNETCORE_ENVIRONMENT=Localhost dotnet run --project ./Acxess.Web/` |
| Build | `dotnet build Acxess.sln` (also runs Tailwind: new CSS classes exist only after a build) |
| Tests | `dotnet test Acxess.sln` (integration tests use Testcontainers: Docker must be running) |
| Add a migration | see `dotnet ef migrations add` in [docs/development.md](docs/development.md); one `DbContext` per module |
| Query the local database | `docker compose exec acxess-db /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P '<DB_PASSWORD from .env>' -d AcxessDB` |

## Architecture rules

Full version: [docs/architecture.md](docs/architecture.md).

- Modular monolith, .NET 9, Razor Pages + HTMX + Alpine.js, Tailwind 4.
- A module **never references another module**. Shared contracts live in `src/shared/Acxess.Shared` (`IntegrationServices/`, `Abstractions/`).
- Each module has its own `DbContext` and SQL schema in one database (`AcxessDB`).
- Vertical slices: `Application/Features/<Feature>/Commands|Queries`, one MediatR handler each. Return `Result`, do not throw for business errors.
- Multi-tenant: entities with `IHasTenant` are filtered by tenant automatically. Background jobs have no tenant: use `IgnoreQueryFilters()` on purpose.
- External APIs: plain `HttpClient` (typed client), no SDK unless it saves real work.

## Conventions

- Commits: Conventional Commits with a Spanish summary, e.g. `feat(web): página pública con ...`. One branch and one PR per change.
- New non-trivial logic gets a test (xUnit + FluentAssertions, `src/tests/`).
- Docs: one page answers one question; tables before long text; link to code, do not copy it. Runbooks only contain tested steps and end with "Done when".
- Decisions with a cost get an ADR in `docs/adrs/`.

## Safety rules

- **This repository is public.** No secrets, IPs, customer data or open security issues in code, docs or commits.
- Secrets live only in the Ansible Vault ([ADR 0006](docs/adrs/0006-ansible-vault-is-the-only-source-of-secrets.md)). Never print or decrypt Vault values; the user edits the Vault.
- **Never query production data with the deploy key or the `sa` login.** Use the read-only access in [docs/runbooks/read-only-production-access.md](docs/runbooks/read-only-production-access.md). Customer personal data (member names, phones, emails, photos) must not reach Claude: Claude queries only the `Analytics` views with `infrastructure/scripts/analytics-sql.sh`.
- The user runs Ansible against production. Show `--check --diff` first; stop if an unexpected task changes.
- A GitHub Release **is** the production deploy. Ansible writes `/opt/acxess/.env` but does **not** restart containers: after an `.env` change, recreate `acxess-web` with `docker compose up -d`.

## How we build features (simple SDD)

No extra tools. For each feature, a folder `docs/specs/NNN-short-name/`:

1. `spec.md`: problem, goals, non-goals, **acceptance criteria** that can be checked. The user approves it before anything else.
2. `plan.md`: how (files, migrations, infra), risks, what the user types and what an agent does.
3. `tasks.md`: small tasks, each with how to verify it.

Then implement task by task, verify each, run `/code-review` before the PR, and mark the spec `Done` when the acceptance criteria pass in production.

## Known gotchas

- In T-SQL the schema `Identity` is a keyword: write `[Identity].Tenants`.
- `DailyExpirationReportWorker` sleeps one hour without logging when there are no active tenants (fix pending).
- WhatsApp templates belong to one WhatsApp account; wording that invites to pay or sell gets recategorized as MARKETING. Variables cannot start or end the body. Source: `infrastructure/whatsapp/templates/`, decision: [ADR 0007](docs/adrs/0007-official-whatsapp-cloud-api-replaces-twilio-sms.md).
- The WhatsApp API answer `accepted` is not "delivered"; delivery is only known by webhook (not built yet).
- `docs/devops/` is git-ignored (the user's personal lab notes): anything that must last goes elsewhere.
- Only one `acxess-web` may run in production: the daily job would send every report twice.
