# Runbook: read-only access to production data

How to open, use, cut and restore the read-only access to the database. Why it exists and what each login can see: [spec 001](../specs/001-read-only-production-access/spec.md). How it is built: [plan](../specs/001-read-only-production-access/plan.md).

Last tested: 2026-12-12, on the lab VM and in production (v1.15.0). In the lab, the cut (step 5) took less than 1 second. Not tested yet: the rotation (step 7).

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

From `infrastructure/ansible/`. `<inventory>` is `inventory.ini` (lab VM), `inventory-drill.ini` or `inventory-production.ini` (production also needs `--vault-id production@<password-file>`). In the lab, leave out `-e ansible_user=<admin-user> -K` and add `-e ansible_host=<vm-ip>`.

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
sudo sshd -T -C user=<admin-user>,host=x,addr=127.0.0.1 | grep -Ei 'forwarding|permittty|forcecommand|permitopen'
sudo sshd -T -C user=acxess-analytics,host=x,addr=127.0.0.1 | grep -Ei 'forwarding|permittty|forcecommand|permitopen'
```

The admin keeps the defaults (`allowtcpforwarding yes`, `permittty yes`, `forcecommand none`). The analytics user shows `allowtcpforwarding local`, `allowstreamlocalforwarding no`, `permittty no`, `forcecommand /usr/sbin/nologin` and `permitopen 127.0.0.1:1433`.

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

On the server, as admin. This cuts **both** logins and the tunnel. To cut only one login, keep only its name in the T-SQL and skip the last two commands: the tunnel is shared.

```bash
sudo -v
sudo docker exec -i sql_acxess_container bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b -W' <<'SQL'
ALTER LOGIN [acxess_analytics] DISABLE;
ALTER LOGIN [acxess_readonly] DISABLE;
DECLARE @kill nvarchar(max) = N'';
SELECT @kill += N'KILL ' + CAST(session_id AS nvarchar(10)) + N';' FROM sys.dm_exec_sessions WHERE login_name IN (N'acxess_analytics', N'acxess_readonly');
EXEC (@kill);
SELECT name, is_disabled FROM sys.sql_logins WHERE name LIKE N'acxess%';
GO
SQL
sudo truncate -s 0 /home/acxess-analytics/.ssh/authorized_keys
sudo pkill -u acxess-analytics || true
```

- `sudo -v`: run it **alone first**. It asks for the password now, so the prompt does not swallow the lines you paste next.
- `docker exec -i ... bash -c '...'`: runs `sqlcmd` inside the database container. The single quotes make `$MSSQL_SA_PASSWORD` expand **inside** the container, so the password never reaches your terminal or history.
- The heredoc (`<<'SQL'` … `SQL`) sends the T-SQL by stdin. `GO` runs it.
- `ALTER LOGIN ... DISABLE`: no new connections. `KILL` ends the sessions already open (disabling does not).
- The last `SELECT` must show `is_disabled = 1` for both logins.
- `truncate -s 0 .../authorized_keys`: empties the key file, so no new tunnel.
- `pkill -u acxess-analytics`: closes tunnels already open. `|| true`: no error if there were none.

**Which cut lasts:** on this server, the disabled login: the playbook never enables it. The SSH key comes back on the next playbook run. On a **new** server the playbook creates the logins again, enabled (logins are not in the database backup). If a password leaked, also rotate it (step 7).

## 6. Restore the access

Keep only the line of the login you want back.

```bash
sudo -v
sudo docker exec -i sql_acxess_container bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b -W' <<'SQL'
ALTER LOGIN [acxess_analytics] ENABLE;
ALTER LOGIN [acxess_readonly] ENABLE;
GO
SQL
```

Then run the playbook (step 1) to put the key back.

## 7. Rotate a password or the key

**If it leaked, do step 5 first.** Rotating does not close the tunnels and sessions that are already open. Then rotate, and finish with step 6.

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
| `ssh -W 127.0.0.1:22 -i ~/.ssh/acxess_analytics -o IdentitiesOnly=yes acxess-analytics@<server>` | the server refuses the forward (`administratively prohibited`) |
| `ssh -N -L 15001:/run/dbus/system_bus_socket -i ~/.ssh/acxess_analytics -o IdentitiesOnly=yes acxess-analytics@<server>`, then `nc -w 3 127.0.0.1 15001 < /dev/null` in another terminal | the `ssh` terminal shows `open failed`, and on the server `sudo journalctl -t sshd --since today \| grep streamlocal` shows `refused streamlocal port forward` (the client message alone does not prove it: a broken socket gives the same one) |
| From your machine, `nc -zv -w 5 <server> 1433` | closed or timeout |
| Step 5, timed | new tunnel and new login fail; under 5 minutes |
| Step 6 + step 1 | access works again |
