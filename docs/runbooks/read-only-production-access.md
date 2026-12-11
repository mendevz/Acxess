# Runbook: read-only access to production data

How to open, use, cut and restore the read-only access to the database. Why it exists and what each login can see: [spec 001](../specs/001-read-only-production-access/spec.md). How it is built: [plan](../specs/001-read-only-production-access/plan.md).

Last tested: **not yet**. Steps are marked tested after the drill run (T12, T13 in [tasks.md](../specs/001-read-only-production-access/tasks.md)).

## Who uses what

| Who | Login | Sees | How |
|---|---|---|---|
| The owner of Acxess | `acxess_readonly` | every table, personal data included | types `sqlcmd` in their own terminal, password from the password manager |
| Claude | `acxess_analytics` | only the `Analytics` views, no personal data | [`analytics-sql.sh`](../../infrastructure/scripts/analytics-sql.sh), password from the desktop keyring |

Both go through the same SSH tunnel as `acxess-analytics`. Claude never opens the tunnel and never uses `acxess_readonly`: [`.claude/settings.json`](../../.claude/settings.json) blocks it.

## Before you start

| Need | Check |
|---|---|
| `sqlcmd` (go-sqlcmd) in `~/.local/bin` | `sqlcmd --version` |
| SSH key `~/.ssh/acxess_analytics` (with passphrase) | `ls ~/.ssh/acxess_analytics.pub` |
| `acxess_analytics` password in the keyring | `secret-tool lookup service acxess login acxess_analytics > /dev/null && echo ok` |
| Both passwords in the server's Vault | `vault_db_readonly_password`, `vault_db_analytics_password` |
| The server runs a release with the Analytics migration (v1.15.0 or later) | the playbook checks it |

## 1. Give access (new server, or after changing a password or the key)

From `infrastructure/ansible/`. `<inventory>` is `inventory-drill.ini` or `inventory-production.ini` (production also needs `--vault-id production@<password-file>`).

```bash
ansible-playbook -i <inventory> analytics-access.yml -e ansible_user=<admin-user> -K --check --diff
ansible-playbook -i <inventory> analytics-access.yml -e ansible_user=<admin-user> -K
ansible-playbook -i <inventory> analytics-access.yml -e ansible_user=<admin-user> -K
```

1. Dry run: read the diff. Only the analytics user, its key and `10-analytics.conf` may change. The SQL task shows `skipped` in check mode.
2. Apply.
3. Run again: `changed=0`.

Then check that the `Match` block did not change other users (on the server, as admin):

```bash
sudo sshd -T -C user=<admin-user>,host=x,addr=127.0.0.1 | grep -Ei 'allowtcpforwarding|permittty|forcecommand'
sudo sshd -T -C user=acxess-analytics,host=x,addr=127.0.0.1 | grep -Ei 'allowtcpforwarding|permittty|forcecommand|permitopen'
```

The admin keeps the defaults (`allowtcpforwarding yes`, `permittty yes`, `forcecommand none`). The analytics user shows `local`, `no`, `/usr/sbin/nologin` and `permitopen 127.0.0.1:1433`.

## 2. Open the tunnel (you, in your own terminal)

```bash
ssh -N -L 14330:127.0.0.1:1433 -i ~/.ssh/acxess_analytics -o IdentitiesOnly=yes -o ExitOnForwardFailure=yes acxess-analytics@<server>
```

- `-N`: no remote command, only the tunnel.
- `-L 14330:127.0.0.1:1433`: your port 14330 goes to port 1433 on the server's loopback.
- `-o IdentitiesOnly=yes`: offer only this key, not every key in your agent.
- `-o ExitOnForwardFailure=yes`: fail at once if port 14330 is busy, instead of running without a tunnel.

The terminal stays silent while the tunnel is open. `Ctrl+C` closes it.

## 3. Query as `acxess_analytics` (Claude or you)

```bash
infrastructure/scripts/analytics-sql.sh -Q "SELECT TOP 5 * FROM Analytics.tenants"
infrastructure/scripts/analytics-sql.sh -i infrastructure/analytics/r6-questions.sql
```

## 4. Query as `acxess_readonly` (only you)

```bash
sqlcmd -S 127.0.0.1,14330 -U acxess_readonly -d AcxessDB -C
```

`sqlcmd` asks for the password. Take it from your password manager. Do not paste results with personal data into Claude.

## 5. Cut the access (target: under 5 minutes)

On the server, as admin. Use `acxess_analytics`, `acxess_readonly`, or both.

```bash
sudo docker exec -i sql_acxess_container bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b' <<'SQL'
ALTER LOGIN [acxess_analytics] DISABLE;
DECLARE @kill nvarchar(max) = N'';
SELECT @kill += N'KILL ' + CAST(session_id AS nvarchar(10)) + N';' FROM sys.dm_exec_sessions WHERE login_name = N'acxess_analytics';
EXEC (@kill);
SQL
sudo truncate -s 0 /home/acxess-analytics/.ssh/authorized_keys
sudo pkill -u acxess-analytics || true
```

- `docker exec -i ... bash -c '...'`: runs `sqlcmd` inside the database container. The single quotes make `$MSSQL_SA_PASSWORD` expand **inside** the container, so the password never reaches your terminal or history.
- The heredoc (`<<'SQL'` … `SQL`) sends the T-SQL by stdin.
- `ALTER LOGIN ... DISABLE`: no new connections. `KILL` ends the sessions already open (disabling does not).
- `truncate -s 0 .../authorized_keys`: empties the key file, so no new tunnel.
- `pkill -u acxess-analytics`: closes tunnels already open. `|| true`: no error if there were none.

**Which cut lasts:** the playbook never enables a login, so a disabled login stays disabled after any run. The SSH key comes back on the next playbook run. To keep the access cut, the disabled login is enough.

## 6. Restore the access

```bash
sudo docker exec -i sql_acxess_container bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b' <<'SQL'
ALTER LOGIN [acxess_analytics] ENABLE;
SQL
```

Then run the playbook (step 1) to put the key back.

## 7. Rotate a password or the key

| What | Steps |
|---|---|
| `acxess_analytics` password | Change `vault_db_analytics_password` in **both** Vaults (same value), run the playbook on each server, store the new value with `secret-tool store --label='Acxess analytics' service acxess login acxess_analytics` (it replaces the old one). |
| `acxess_readonly` password | Change `vault_db_readonly_password`, run the playbook, update your password manager. |
| SSH key | `ssh-keygen -t ed25519 -f ~/.ssh/acxess_analytics -C acxess-analytics` (overwrite), run the playbook on each server. `exclusive: true` removes the old key. |

## Done when

| Check | Expected result |
|---|---|
| Step 1, third run | `changed=0` |
| Step 2 + `analytics-sql.sh -Q "SELECT 1"` | `1` |
| `ssh -i ~/.ssh/acxess_analytics acxess-analytics@<server>` | no shell, the connection closes |
| `ssh -N -L 15000:127.0.0.1:22 -i ~/.ssh/acxess_analytics acxess-analytics@<server>`, then `nc -z 127.0.0.1 15000` | the server refuses the forward (`open failed: administratively prohibited`) |
| From your machine, `nc -zv -w 5 <server> 1433` | closed or timeout |
| Step 5, timed | new tunnel and new login fail; under 5 minutes |
| Step 6 + step 1 | access works again |
