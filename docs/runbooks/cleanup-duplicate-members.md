# Runbook: clean up the duplicate members (spec 002, T14)

How to find the people registered more than once and gather each one in a single record, with its whole history, using [`cleanup-duplicate-members.sql`](../../infrastructure/scripts/cleanup-duplicate-members.sql). The rules are in the [spec](../specs/002-branches-and-clear-home/spec.md#data-cleanup). The script is tested with invented data ([tests](../../src/tests/Acxess.IntegrationTests/Infrastructure/CleanupDuplicateMembersScriptTests.cs)).

Last tested: 2026-12-15, in production, all the steps (two rounds: 18 records, then 1). Step 1 on the local database, with the dry run ending in an error, in the safety stop and in `DRY RUN: nothing changed`. It is a one-time cleanup: after spec 002 is `Done`, the scripts, their tests and this page can be removed (git keeps them).

**Only you run this.** Claude does not use `sa`, the tunnel or the server. The output of the script has IDs only (no names, phones or photos), so you can paste it to Claude. The output of step 2 has names: do not paste it.

## What it does and what it costs

| Does | Costs |
|---|---|
| Keeps the record with the latest purchase, and gives it the photo and phone it lacks | The past sales of the other branch count as sales of the branch that stays (reports by branch change, the owner's total does not) |
| Moves memberships, add-ons, payments and their lines to that record, with its branch | "Restaurar" on a deleted record brings it back **empty** |
| Marks the other records as deleted | Going back means restoring the backup of step 4 |

It leaves out (`SKIP`) the records that overlap in dates with the one that stays, that are in a group membership, or with no purchases. Overlap is common: a person registered twice who paid in both records overlaps with themselves. Only for the people **you confirm** in `#SamePerson` (step 3), overlap is not a doubt. Then the record that stays has overlapping memberships, and if one of them was a double charge the script does not know it. It stops, and saves nothing, if a record to delete has a current membership.

## Before you start

| You need | Check |
|---|---|
| Release with branches in production (v1.16.0) | `gh release list --limit 1` |
| The tunnel and `acxess_readonly` of [read-only-production-access.md](read-only-production-access.md) | step 2 and 4 of that page |
| `acxess-prod` SSH access with `sudo` | `ssh acxess-prod true` |
| A quiet moment (no sales being saved) | The transaction is short, but it locks the tables |
| `~/` is **outside** the repository | The input file lists IDs. It never goes to git |

## Steps

### 1. Rehearse on your machine (dry run only)

Use the local database with whatever members you have. It tests the commands of steps 5 and 6 without risk.

```bash
cd src && docker compose up -d acxess-db && cd ..
printf 'CREATE TABLE #People (Person int NOT NULL, IdMember int NOT NULL);\nINSERT INTO #People VALUES (1, 999990), (1, 999991);\n' > ~/cleanup-input-rehearsal.sql

{ cat ~/cleanup-input-rehearsal.sql; echo GO; cat infrastructure/scripts/cleanup-duplicate-members.sql; printf '\nGO\n'; } \
  | docker exec -i sql_acxess_container bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -d AcxessDB -b -W -s "|" -v Apply=0'
```

- `printf ... > file`: writes the input. The IDs do not exist, on purpose.
- `{ ...; } | docker exec -i ...`: sends three things as one stream: the input, `GO` (ends the batch, the temp table stays in the session), and the script, followed by `GO` so the last batch runs.
- `$MSSQL_SA_PASSWORD` is inside single quotes: it expands **inside** the container, so the password never touches your terminal.
- `-d AcxessDB`: the script names tables as `Membership.Members`, it needs this database.
- `-b`: stop at the first error. `-v Apply=0`: the dry run. `-W -s "|"`: trim spaces, one `|` between columns.

Expected: `Msg 50001 ... Some IdMember of #People does not exist`. Now use two IDs that exist (`SELECT TOP 2 IdMember FROM Membership.Members`, with the command of [CLAUDE.md](../../CLAUDE.md#commands)), change the numbers in the file, run again. Expected: a plan table, the counts with `Before` equal to `After`, and `DRY RUN: nothing changed`.

### 2. Find the duplicates (you, with names)

Open the tunnel (step 2 of [read-only-production-access.md](read-only-production-access.md)) and, in another terminal:

```bash
sqlcmd -S 127.0.0.1,14330 -U acxess_readonly -d AcxessDB -C -i infrastructure/scripts/find-duplicate-members.sql
```

It asks for the password (password manager). The result has one row per record, grouped by `Person`. Check it by eye:

| Look at | Decide |
|---|---|
| Same name, different person (a homonym) | Leave the whole `Person` out |
| `IdTenant` | All the records of a person must be branches of the same owner |
| A duplicate you know that is not in the list | It has the surname typed in the first-name field. Add it by hand |

### 3. Write the input file

```bash
cat > ~/cleanup-input.sql <<'SQL'
CREATE TABLE #People (Person int NOT NULL, IdMember int NOT NULL);
INSERT INTO #People VALUES
  (1, 101), (1, 202),
  (2, 303), (2, 404);
SQL
```

One row per record; the same `Person` number means the same human. Use the IDs of step 2, not the example ones.

Optional, after you read a dry run: add the people you **confirm** are the same human even if their dates overlap. Add this to the end of the same file, with your `Person` numbers:

```sql
CREATE TABLE #SamePerson (Person int NOT NULL);
INSERT INTO #SamePerson VALUES (5), (16);
```

The script stops (error 50006) if one of those numbers is not in `#People`.

### 4. Back up, and wait for it

```bash
ssh -t acxess-prod 'sudo systemctl start acxess-backup.service && sudo journalctl -u acxess-backup.service -n 15 --no-pager'
```

- `systemctl start`: runs the daily backup now. It waits until it ends.
- `journalctl ... -n 15`: its last lines.

Expected: no error, and an upload verified. Also check the ping in healthchecks.io. Do not continue without a good backup.

### 5. Copy the files to the server

```bash
scp ~/cleanup-input.sql infrastructure/scripts/cleanup-duplicate-members.sql acxess-prod:/dev/shm/
```

`/dev/shm` is memory: nothing stays on disk. The deploy does not copy this script, so it goes by hand. **Do not close your last session on the server between copying and running** (2026-12-15: after `exit`, the script was gone from `/dev/shm`). To copy again, open a second terminal on your machine and keep the server one open.

### 6. Dry run, then read it

```bash
ssh -t acxess-prod
sudo -v
```

Run `sudo -v` **alone**: it asks the password now. Then, on the server:

```bash
{ cat /dev/shm/cleanup-input.sql; echo GO; cat /dev/shm/cleanup-duplicate-members.sql; printf '\nGO\n'; } \
  | sudo docker exec -i sql_acxess_container bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -d AcxessDB -b -W -s "|" -v Apply=0' \
  | tee ~/cleanup-dry-run.txt
```

`tee` shows the output and saves it in your home. Read it from top to bottom:

| Table | What you want |
|---|---|
| `StopIdMember` | Empty. If not, the script stops (error 50003): take that person out of the input |
| Plan: `Person, IdMember, IdTenant, Role, Reason` | One `KEEP` per person (or all `SKIP`). Every `DELETE` is a record you accept to lose. Read each `SKIP` and its `Reason`: leaving it costs little |
| `CopiedToIdMember` | Photos and phones that the `KEEP` takes |
| `Kind, Id, FromMember, FromTenant, ToMember, ToTenant` | What moves. Subscriptions and payments of the `DELETE` records only |
| `DeletedIdMember` | The same IDs as the `DELETE` rows |
| `Name, Before, After` | `Before` equal to `After` in every row |
| Last line | `DRY RUN: nothing changed` |

If something is wrong, change `~/cleanup-input.sql`, do step 5 again and repeat this step. The dry run changes nothing.

### 7. Apply

Only after you read step 6 and the plan is what you want. Same command, with `Apply=1`:

```bash
{ cat /dev/shm/cleanup-input.sql; echo GO; cat /dev/shm/cleanup-duplicate-members.sql; printf '\nGO\n'; } \
  | sudo docker exec -i sql_acxess_container bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -d AcxessDB -b -W -s "|" -v Apply=1' \
  | tee ~/cleanup-applied.txt
```

Expected: the same tables as the dry run, and `APPLIED` at the end. Any error rolls back everything. **Keep `~/cleanup-applied.txt`**: the `Moved` table says where each membership and payment was before.

### 8. Check

Still on the server, run the **dry run** command again (`Apply=0`). Expected: no `CopiedToIdMember`, `Kind` or `DeletedIdMember` rows: a second run changes nothing. Then:

```bash
shred -u /dev/shm/cleanup-input.sql /dev/shm/cleanup-duplicate-members.sql
exit
```

- `shred -u`: overwrites and deletes. (In memory it is only tidy: a reboot also clears `/dev/shm`.)

Then, on your machine, repeat step 2: the people you cleaned must not appear (only the ones you left out). And in the app, open the file of two cleaned members from the branch that stays: all the memberships are there, "Total gastado" adds up the payments of both records, and "Renovar" starts from the right date.

## If something goes wrong

| What | Do |
|---|---|
| Error in step 6 or 7 | Nothing was saved. Read the message, fix the input, repeat |
| Applied, but you see it is wrong | Restore the backup of step 4 with [restore-database.md](restore-database.md). It loses everything written after that backup: that is why you do this in a quiet moment. A reverse script from the `Moved` table does not exist |
| A deleted record that should stay | "Restaurar" on it. It comes back empty; its old history is now in the other record |

## Done when

| Check | Expected result |
|---|---|
| Step 7 | `APPLIED`, and `~/cleanup-applied.txt` saved |
| Step 8, second run | No rows to delete, copy or move |
| `Name, Before, After` | Equal in every row |
| Step 2 repeated | Each person of your input is gone from the list, except the ones left out on purpose |
| Two cleaned members in the app | The whole history is in one record |
| Spec 002 | T14 marked, AC17 and AC18 checked |
