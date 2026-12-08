# Runbook: rotate the deploy SSH key

How to replace the SSH key that GitHub Actions uses to deploy as `acxess-deploy`.

Last tested: 2026-12-08, in production (after the v1.13.0 deploy failed).

## When to use it

- A deploy fails with `ssh: handshake failed` or `this private key is passphrase protected`.
- The key may have leaked, or someone who had it leaves the project.
- After you change the deploy user or rebuild the server, if you want a new key.

## Why the key has no passphrase

GitHub Actions cannot type a passphrase, and a passphrase stored next to the key in GitHub Secrets protects nothing. The protection is somewhere else:

- The key only opens `acxess-deploy`, and it lives only in GitHub Secrets and on the owner's machine.
- Ansible keeps **exactly one** key in that user's `authorized_keys` (`exclusive: true` in [`site.yml`](../../infrastructure/ansible/site.yml)). A rotated key stops working at once.

`acxess-deploy` is in the `docker` group, which is almost `root`. Treat this key like a root key.

## Lesson from 2026-12-08

On 2026-10-20 the deploy moved from `root` to `acxess-deploy` with a key that had a passphrase. Ansible installed the **public** key without problems, so nothing failed. No release ran for 7 weeks, and the first one failed. Step 7 exists to catch this on the same day.

## Before you start

```bash
gh auth status                                  # logged in, scopes include 'repo'
ansible-playbook --version                      # Ansible installed
test -f ~/.ansible-vault-pass-production && echo ok   # production Vault password
ssh acxess-prod true                            # admin SSH access (you need its sudo password)
```

No deploy may run during the rotation: between steps 4 and 6 the server and GitHub have different keys.

## Steps

### 1. Branch

```bash
git switch main && git pull
git switch -c fix/rotate-deploy-key
```

### 2. Create the key, without passphrase

```bash
ssh-keygen -t ed25519 -N "" -C github-actions-acxess -f ~/.ssh/acxess_prod_deploy
```

If the file already exists, rename the old one first (`mv ~/.ssh/acxess_prod_deploy{,.old}` and the same for `.pub`).

### 3. Put the public key in the repository

```bash
cp ~/.ssh/acxess_prod_deploy.pub infrastructure/ansible/files/acxess-prod-deploy.pub
```

### 4. Install it on the server with Ansible

From `infrastructure/ansible/`, first without changing anything:

```bash
ansible-playbook -i inventory-production.ini \
  --vault-id production@~/.ansible-vault-pass-production \
  -e ansible_user=<admin-user> -K \
  --check --diff site.yml
```

Expected: only `Autorize ssh key of deploy user` is `changed`, with the old key out and the new key in. `Download Docker GPC Key` can also show `changed`: in `--check` mode `get_url` cannot compare the file. Any other `changed` task means the server drifted from the playbook: stop and find out why.

Then the same command without `--check --diff`. Expected: `changed=1`.

### 5. Test the key

```bash
ssh -o IdentitiesOnly=yes -i ~/.ssh/acxess_prod_deploy -l acxess-deploy acxess-prod 'wc -l < ~/.ssh/authorized_keys'
```

Expected: `1`.

### 6. Store the private key in GitHub

```bash
gh secret set SSH_PRIVATE_KEY < ~/.ssh/acxess_prod_deploy
gh secret list | grep SSH_PRIVATE_KEY           # updated now
```

### 7. Test the pipeline the same day

Deploy the version that is already running. Nothing changes in production, but the whole path runs with the new key.

```bash
ssh -t acxess-prod 'sudo grep ^APP_VERSION= /opt/acxess/.env'  # e.g. APP_VERSION=v1.13.0
gh workflow run deploy.yml -f version_tag=<that-version>
gh run list --workflow deploy.yml --limit 1                    # copy the run ID
gh run watch <run-id> --exit-status
```

If a deploy had already failed because of the key, `gh run rerun <run-id> --failed` also works (that is what we did on 2026-12-08).

### 8. Merge the change

Open and merge the PR with [pull-request.md](pull-request.md). Do it the same day: an Ansible run from `main` with the old public key would put the old key back and break the deploy again.

## Done when

| Check | Expected result |
|---|---|
| Step 5 | `1` |
| Step 7 | Deploy `completed success` |
| `infrastructure/ansible/files/acxess-prod-deploy.pub` on `main` | Same as `~/.ssh/acxess_prod_deploy.pub` |
