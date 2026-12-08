# Runbook: publish a release (deploy to production)

How to publish a new version from the terminal. A published GitHub Release starts [`deploy.yml`](../../.github/workflows/deploy.yml): tests, Docker image, and the update on the server.

Last tested: 2026-12-08 (v1.13.0).

## Before you start

Everything from [pull-request.md](pull-request.md#before-you-start) (`git`, `gh` logged in). Also:

```bash
gh auth status                 # scopes include 'workflow' (to watch and re-run deploys)
ssh acxess-prod true           # your admin SSH access, to check the server at the end
```

## Steps

### 1. Update `main` and see what goes out

```bash
git switch main
git pull
gh release list --limit 3                                   # the current version
git log --oneline <last-tag>..main -- src/                  # app changes in this release
git diff --name-only <last-tag>..main -- 'src/**/Migrations/*.cs'   # new migrations?
```

Read the list. Everything merged since the last release goes out, not only your last PR.

| You see | Then |
|---|---|
| New migrations | The migrator applies them before the app starts. Make sure last night's backup is OK (healthchecks.io) before you continue. |
| Changes in `src/docker-compose.prod.yml` | The deploy copies the new file to the server. Read the diff. |
| Nothing in `src/` | There is nothing to deploy. |

### 2. Choose the version

`vMAJOR.MINOR.PATCH`: a fix is a new PATCH (`v1.13.0` → `v1.13.1`), a new feature is a new MINOR (`v1.13.1` → `v1.14.0`).

### 3. Publish

```bash
gh release create vX.Y.Z --target main --title "vX.Y.Z <short name>" --notes "<what changes for the users>"
```

The tag is created on the last commit of `main`.

### 4. Watch the deploy

```bash
gh run list --workflow deploy.yml --limit 1     # copy the run ID
gh run watch <run-id> --exit-status
```

It takes about 5 minutes. If it fails:

```bash
gh run view <run-id> --log-failed
```

| Failed step | Production | Next |
|---|---|---|
| Build, tests or push | Not touched | Fix in a new PR, then a new release. |
| `Copy Infrastructure Files via SCP` (SSH errors) | Not touched | Usually the deploy key: [rotate-deploy-key.md](rotate-deploy-key.md). Then `gh run rerun <run-id> --failed`. |
| `Connect to VPS via SSH and Update Containers` | Maybe half updated | Check the server (step 5) before anything else. |

### 5. Check production

```bash
curl -s -o /dev/null -w "%{http_code}\n" https://acxess-app.com/inicio    # 200
ssh -t acxess-prod 'cd /opt/acxess && sudo grep ^APP_VERSION= .env && sudo docker compose ps'   # -t: sudo asks for your password
```

Then log in to the app once.

## Rollback

```bash
gh workflow run deploy.yml -f version_tag=<older-tag>
```

The old image comes back, but the compose file and the Caddyfile come from `main`, not from the old tag. A migration is **not** undone: if the release had one, read [restore-database.md](restore-database.md) first.

## Done when

| Check | Expected result |
|---|---|
| `gh run list --workflow deploy.yml --limit 1` | `completed success` for `vX.Y.Z` |
| `APP_VERSION` in `/opt/acxess/.env` | `vX.Y.Z` |
| `docker compose ps` | `acxess-migrator` exited (0), the other services `Up` |
| `https://acxess-app.com/inicio` | 200 |
