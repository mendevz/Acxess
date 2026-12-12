#!/usr/bin/env bash
# Spec 001: run a query as acxess_analytics through the SSH tunnel (open it first: docs/runbooks/read-only-production-access.md).
# The password comes from the desktop keyring, so it never shows in the terminal, the history or Claude's context.
# Usage: analytics-sql.sh -Q "SELECT ..."   or   analytics-sql.sh -i infrastructure/analytics/r6-questions.sql
set -euo pipefail

password="$(secret-tool lookup service acxess login acxess_analytics || true)"
if [[ -z "$password" ]]; then
  echo "No acxess_analytics password in the keyring. Store it with: secret-tool store --label='Acxess analytics' service acxess login acxess_analytics" >&2
  exit 1
fi

SQLCMDPASSWORD="$password" exec sqlcmd -S "127.0.0.1,14330" -U acxess_analytics -d AcxessDB -C -b "$@"
