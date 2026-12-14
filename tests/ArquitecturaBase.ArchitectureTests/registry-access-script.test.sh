#!/usr/bin/env bash
set -euo pipefail

# Runs the real registry and GitHub identity blocks of the provisioner with a simulated az (AB-369): Redis runs pinned by
# its digest, only dev may push images, and a client identity only reads the shared registry.
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
provisioner="$root/docs/deploy/provision-azure.sh"
tmp=$(mktemp -d)
export tmp
trap 'rm -f "$tmp/registry.sh" "$tmp/identity.sh" "$tmp/calls" "$tmp/output" "$tmp/redis-image"; rmdir "$tmp"' EXIT

awk '/^log "Registry compartido/ { copying = 1 } /^log "Entorno de Container Apps/ { exit } copying' \
  "$provisioner" > "$tmp/registry.sh"
awk '/^log "Identidad de GitHub/ { copying = 1 } /^TENANT_ID=/ { exit } copying' "$provisioner" > "$tmp/identity.sh"
default_redis_source=$(sed -n 's/^REDIS_IMAGE_SOURCE=\${REDIS_IMAGE_SOURCE:-\(.*\)}$/\1/p' "$provisioner")

export RG=fixture-group ACR_RESOURCE_GROUP=fixture-registry-group ACR=fixture-acr LOCATION=fixture-location
export DEPLOY_IDENTITY=fixture-identity GITHUB_ENVIRONMENT=fixture-environment GITHUB_OIDC_SUBJECT=fixture-subject

log() { :; }
exists() { "$@" --output none >/dev/null 2>&1; }
az() {
  printf '%s\n' "$*" >> "$tmp/calls"
  case "$1 $2" in
    'acr show') [[ " $* " != *' --query id '* ]] || printf 'fixture-acr-id\n' ;;
    'acr repository') [[ ${fixture_redis_present:-} == true ]] ;;
    'acr import') ;;
    'identity show')
      case " $* " in
        *' --query clientId '*) printf 'fixture-client\n' ;;
        *' --query principalId '*) printf 'fixture-principal\n' ;;
      esac ;;
    'identity federated-credential') ;;
    'group show') printf 'fixture-group-id\n' ;;
    'role assignment')
      case "$3" in
        create | delete) ;;
        list) [[ -z ${fixture_push_assignment:-} ]] || printf '%s\n' "$fixture_push_assignment" ;;
        *) return 99 ;;
      esac ;;
    *) printf 'Unexpected Azure CLI invocation: %s\n' "$*" >&2; return 99 ;;
  esac
}
export -f log exists az

fail() { printf '%s\n' "$*" >&2; [[ ! -f $tmp/output ]] || cat "$tmp/output" >&2; exit 1; }
run_registry() { # $1 the Redis source, $2 whether its digest is already in the registry
  : > "$tmp/calls"
  rm -f "$tmp/redis-image"
  REDIS_IMAGE_SOURCE=$1 fixture_redis_present=$2 bash -euo pipefail -c \
    'source "$tmp/registry.sh"; printf "%s\n" "$redis_image" > "$tmp/redis-image"' > "$tmp/output" 2>&1
}
run_identity() { # $1 the installation, $2 the AcrPush assignment it already had
  : > "$tmp/calls"
  INSTALLATION=$1 fixture_push_assignment=$2 ACR_ID=fixture-acr-id bash -euo pipefail "$tmp/identity.sh" \
    > "$tmp/output" 2>&1
}
roles_granted() {
  sed -n 's/^role assignment create .* --role \([^ ]*\) --scope \([^ ]*\) .*/\1@\2/p' "$tmp/calls" | LC_ALL=C sort |
    tr '\n' ' '
}

[[ -s $tmp/registry.sh && -s $tmp/identity.sh ]] || fail 'The provisioner blocks under test were not found.'
[[ $default_redis_source =~ ^[^@]+:[^:@/]+@sha256:[a-f0-9]{64}$ ]] ||
  fail "The provisioner must pin Redis by tag and digest, not by a tag alone (${default_redis_source:-empty})."
digest=${default_redis_source##*@}

run_registry "$default_redis_source" false || fail 'The registry block failed to import the pinned Redis image.'
[[ $(cat "$tmp/redis-image") == "fixture-acr.azurecr.io/redis@$digest" ]] ||
  fail 'Every Redis revision must use the digest, never a registry tag.'
grep -Fq "acr import --name fixture-acr --source docker.io/library/redis@$digest " "$tmp/calls" ||
  fail 'A missing Redis image must be imported by its digest.'

run_registry "$default_redis_source" true || fail 'The registry block failed with Redis already imported.'
! grep -q '^acr import' "$tmp/calls" || fail 'Redis was imported again although its digest was in the registry.'

if run_registry docker.io/library/redis:8.6 false; then
  fail 'A Redis source without a digest was accepted.'
fi
! grep -q '^acr import' "$tmp/calls" || fail 'A Redis source without a digest reached the registry.'

run_identity dev '' || fail 'The dev identity could not be configured.'
[[ $(roles_granted) == 'AcrPush@fixture-acr-id Contributor@fixture-group-id Reader@fixture-acr-id ' ]] ||
  fail "Dev must be the installation that pushes images ($(roles_granted))."
! grep -q '^role assignment delete' "$tmp/calls" || fail 'Dev lost a registry role.'

for existing in '' fixture-push-assignment; do
  run_identity acme "$existing" || fail 'A client identity could not be configured.'
  [[ $(roles_granted) == 'AcrPull@fixture-acr-id Contributor@fixture-group-id Reader@fixture-acr-id ' ]] ||
    fail "A client identity must only read the registry ($(roles_granted))."
  if [[ -n $existing ]]; then
    grep -Fqx "role assignment delete --ids $existing --output none" "$tmp/calls" ||
      fail 'The AcrPush that a client identity had before was not removed.'
  else
    ! grep -q '^role assignment delete' "$tmp/calls" || fail 'A role was removed without a previous AcrPush.'
  fi
done
printf 'Registry access simulation passed.\n'
