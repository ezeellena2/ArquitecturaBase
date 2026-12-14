#!/usr/bin/env bash
set -euo pipefail

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
export tmp
trap 'rm -f "$tmp/section.sh" "$tmp/events" "$tmp/output" "$tmp/redis-template.json"; rmdir "$tmp"' EXIT

# Execute the real Redis block and its wait helper, without running the rest of the provisioner.
awk '/^wait_for_app\(\)/ { copying = 1 } /^log "Container App \$APP/ { exit } copying' \
  "$root/docs/deploy/provision-azure.sh" > "$tmp/section.sh"

export REDIS_APP=fixture-redis RG=fixture-group ACR=fixture-acr ACR_ID=fixture-acr-id
export apps_url=https://example.invalid/containerApps CONTAINER_APPS_API=2024-03-01
export redis_image="fixture-acr.azurecr.io/redis@sha256:$(printf '%064d' 0)"
expected_command=$(cat <<'COMMAND'
exec redis-server --requirepass "$REDIS_PASSWORD" --maxmemory 256mb --maxmemory-policy allkeys-lru --save '' --appendonly no --rename-command FLUSHALL '' --rename-command FLUSHDB '' --rename-command CONFIG '' --rename-command DEBUG '' --rename-command REPLICAOF '' --rename-command SLAVEOF '' --rename-command MODULE ''
COMMAND
)
export expected_command

log() { :; }
exists() { "$@" --output none >/dev/null; }
az() {
  case "$1 $2 $3" in
    'containerapp show --resource-group')
      while [[ $# -gt 0 && $1 != --query ]]; do shift; done
      case "${2:-}" in
        '') ;;
        properties.configuration.ingress*) printf '%s\n' "$fixture_ingress" ;;
        identity.principalId) printf '%s\n' fixture-principal ;;
        'properties.template.containers[0].image') printf '%s\n' "$redis_image" ;;
        'properties.template.containers[0].args[1]')
          if [[ $fixture_template == outdated ]]; then
            printf '%s\n' 'exec redis-server'
          else
            printf '%s\n' "$expected_command"
          fi
          ;;
        properties.provisioningState) printf 'wait\n' >> "$tmp/events"; printf 'Succeeded\n' ;;
        *) return 99 ;;
      esac ;;
    'role assignment create') printf 'role\n' >> "$tmp/events" ;;
    'containerapp registry set') printf 'registry\n' >> "$tmp/events" ;;
    'rest --method PATCH')
      [[ $5 == "$apps_url/$REDIS_APP?api-version=$CONTAINER_APPS_API" && $7 == "@$tmp/redis-template.json" ]] || return 99
      printf 'patch\n' >> "$tmp/events" ;;
    *) printf 'Unexpected Azure CLI invocation\n' >&2; return 99 ;;
  esac
}
export -f log exists az

fail() { printf '%s\n' "$*" >&2; cat "$tmp/output" >&2; exit 1; }
run_redis() {
  : > "$tmp/events"
  fixture_ingress=$1 fixture_template=$2 bash -euo pipefail "$tmp/section.sh" > "$tmp/output" 2>&1
}

for incompatible in true:Tcp:6379:6379 false:http:6379:6379 false:Tcp:6380:6379 false:Tcp:6379:6380 ''; do
  if run_redis "$incompatible" current; then
    fail "Incompatible ingress accepted with a current template ($incompatible)."
  fi
  grep -Fq 'ingress TCP interno' "$tmp/output" || fail 'Missing explanation of the required ingress.'
  [[ ! -s $tmp/events ]] || fail 'Incompatible ingress triggered Redis changes.'
done

run_redis false:Tcp:6379:6379 outdated || fail 'The compatible ingress prevented the template update.'
[[ $(cat "$tmp/events") == $'role\nregistry\npatch\nwait' ]] || fail 'A template update must wait for provisioning.'
grep -Fq '"secretRef": "redis-password"' "$tmp/redis-template.json" || fail 'Redis lost its password reference.'
grep -Fq "\"image\": \"$redis_image\"" "$tmp/redis-template.json" || fail 'The PATCH did not pin the Redis image digest.'
grep -Fq "${expected_command//\"/\\\"}" "$tmp/redis-template.json" || fail 'The PATCH did not restore the expected arguments.'
grep -Eq '"configuration"|"secrets"|"ingress"' "$tmp/redis-template.json" && fail 'Template PATCH contains app configuration.'

run_redis false:Tcp:6379:6379 current || fail 'The second pass rejected the current installation.'
[[ $(cat "$tmp/events") == role ]] || fail 'The second pass changed the Container App.'
printf 'Redis provisioning simulation passed.\n'
