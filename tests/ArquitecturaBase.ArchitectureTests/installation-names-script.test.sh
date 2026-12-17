#!/usr/bin/env bash
set -euo pipefail

# Runs the real check of the provisioner that compares a run with an installation that already exists, with a simulated
# az (AB-372): if its Container App uses another environment or another PostgreSQL server than the names of the run (dev
# keeps PG and ACA_ENV of its own), the provisioner stops before creating anything and names the ones the app uses.
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
provisioner="$root/docs/deploy/provision-azure.sh"
tmp=$(mktemp -d)
export tmp
trap 'rm -f "$tmp/names.sh" "$tmp/calls" "$tmp/output"; rmdir "$tmp"' EXIT

awk '/^log "Nombres de la instalación/ { copying = 1 } /^for namespace in / { exit } copying' "$provisioner" \
  > "$tmp/names.sh"

export AZURE_SUBSCRIPTION_ID=fixture-subscription RG=rg-arquitecturabase-dev APP=ca-arquitecturabase-dev
export reconcile_external_db_tunnels=false
unset SQL_MCP_PROFILE
environments=/subscriptions/fixture-subscription/resourceGroups/rg-arquitecturabase-dev/providers/Microsoft.App
real_environment=cae-arquitecturabase-dev-cus real_server=psql-arqbase-dev-cus-689638
connection="Host=$real_server.postgres.database.azure.com;Port=5432;Database=appdb;Username=pgadmin"
connection+=";Password=fixture-password;SSL Mode=Require;Maximum Pool Size=15"
export fixture_environment="$environments/managedEnvironments/$real_environment" fixture_connection="$connection"

log() { :; }
exists() { "$@" --output none >/dev/null 2>&1; }
# The app of the installation, if it exists. Its secrets come with their values only when they are asked for.
az() {
  printf '%s\n' "$*" >> "$tmp/calls"
  case "$1 $2" in
    'containerapp show')
      [[ $fixture_app == present ]] || return 3
      case " $* " in
        *' --query properties.managedEnvironmentId '*) printf '%s\n' "$fixture_environment" ;;
        *' --query '*) return 99 ;;
      esac ;;
    'containerapp secret')
      [[ $3 == list && " $* " == *"'db-connection'"* ]] || return 99
      if [[ " $* " == *' --show-values '* ]]; then printf '%s\n' "$fixture_connection"; else printf '\n'; fi ;;
    *) printf 'Unexpected Azure CLI invocation: %s\n' "$*" >&2; return 99 ;;
  esac
}
export -f log exists az

fail() { printf '%s\n' "$*" >&2; [[ ! -f $tmp/output ]] || cat "$tmp/output" >&2; exit 1; }
run_names() { # the variables of the run
  : > "$tmp/calls"
  env fixture_app=present "$@" bash -euo pipefail "$tmp/names.sh" > "$tmp/output" 2>&1
}

[[ -s $tmp/names.sh ]] || fail 'The provisioner check under test was not found.'
check_line=$(grep -n '^log "Nombres de la instalación' "$provisioner" | cut -d : -f 1)
first_change=$(grep -n -E '^[[:space:]]*az .*( create | import | update |--method (PUT|PATCH) )' "$provisioner" |
  head -n 1 | cut -d : -f 1)
(( check_line < first_change )) || fail 'The check must run before the provisioner creates or changes anything.'

run_names fixture_app=absent ACA_ENV=cae-arquitecturabase-dev PG=psql-arqbase-dev-fixture ||
  fail 'A new installation was stopped.'
[[ $(wc -l < "$tmp/calls") == 1 ]] || fail 'A new installation read more than whether its Container App exists.'

run_names ACA_ENV=$real_environment PG=$real_server || fail 'The names of the installation were refused.'
run_names ACA_ENV=$real_environment PG=$real_server fixture_environment="${fixture_environment,,}" ||
  fail 'The environment was refused because Azure answered its ID in lowercase.'
run_names ACA_ENV=$real_environment PG=psql-arqbase-dev-fixture fixture_connection='' ||
  fail 'An installation whose first run stopped before saving its database connection was stopped.'

if run_names ACA_ENV=cae-arquitecturabase-dev PG=psql-arqbase-dev-fixture; then
  fail 'A run with the default names went on over an installation that keeps other ones.'
fi
grep -Fq "ACA_ENV=$real_environment" "$tmp/output" || fail 'The refusal does not name the environment of the app.'
grep -Fq "PG=$real_server" "$tmp/output" || fail 'The refusal does not name the PostgreSQL server of the app.'
! grep -q 'fixture-password' "$tmp/output" || fail 'The refusal shows the database connection.'

if run_names ACA_ENV=cae-arquitecturabase-dev PG=$real_server; then
  fail 'A run with another environment than the one of the app went on.'
fi
grep -Fq "ACA_ENV=$real_environment" "$tmp/output" || fail 'The refusal does not name the environment of the app.'
! grep -q 'PG=' "$tmp/output" || fail 'The refusal names a PostgreSQL server that is the one of the app.'

if run_names ACA_ENV=$real_environment PG=psql-arqbase-dev-fixture; then
  fail 'A run with another PostgreSQL server than the one of the app went on.'
fi
grep -Fq "PG=$real_server" "$tmp/output" || fail 'The refusal does not name the PostgreSQL server of the app.'
! grep -q 'ACA_ENV=' "$tmp/output" || fail 'The refusal names an environment that is the one of the app.'
printf 'Names of an existing installation simulation passed.\n'
