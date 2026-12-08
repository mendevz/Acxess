# Runbook: open and merge a pull request from the terminal

How to take a branch from your machine to `main` with `git` and the GitHub CLI (`gh`), without the web portal.

Last tested: 2026-12-08 (PRs #57, #58 and #59).

## Before you start

Run this once per machine. Every line must pass.

```bash
git --version                  # any recent version
gh --version                   # GitHub CLI
gh auth status                 # "Logged in to github.com", scopes include 'repo'
git remote get-url origin      # https://github.com/mendevz/Acxess.git
```

| If it fails | Fix |
|---|---|
| `gh: command not found` | `sudo apt install gh` |
| `gh auth status`: not logged in | `gh auth login` (GitHub.com, HTTPS, log in with a web browser) |
| Scopes without `repo` | `gh auth refresh -s repo` |

## Steps

### 1. Start from an updated `main`

```bash
git switch main
git pull
git switch -c <type>/<short-name>
```

Branch types used in this repo: `feature/`, `fix/`, `chore/`, `docs/`, `devops/`.

### 2. Commit and push

```bash
git status                     # check what goes in; .env and secrets must not appear
git add <files>
git commit -m "<type>: <what and why, in one line>"
git push -u origin <type>/<short-name>
```

### 3. Open the pull request

```bash
gh pr create --base main --title "<title>" --body "<what changes, how it was tested>"
```

`gh` prints the PR URL.

### 4. Wait for the checks

```bash
gh pr checks --watch
```

[`ci-pr.yml`](../../.github/workflows/ci-pr.yml) runs the tests **only** when the PR changes code. A PR that only touches `docs/`, `infrastructure/` or `*.md` shows `no checks reported`. That is expected, not an error.

If a check fails: `gh run view --log-failed`, fix it, commit and push again. The PR updates by itself.

### 5. Merge and clean up

```bash
gh pr merge --merge --delete-branch
git switch main
git pull
```

`--delete-branch` removes the branch on GitHub and on your machine. Merging does **not** deploy: production only changes with a release ([release.md](release.md)).

## Done when

| Check | Expected result |
|---|---|
| `gh pr view <number> --json state -q .state` | `MERGED` |
| `git log --oneline -1` on `main` | `Merge pull request #<number> ...` |
