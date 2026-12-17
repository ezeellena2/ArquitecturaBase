#!/usr/bin/env bash
# Exercise the real provisioner's argument handling and PATCH with a simulated Azure CLI.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
cd "$root/docs/deploy"
provisioner=provision-azure.sh
tmp=$(mktemp -d)
trap 'rm -f "$tmp/external-db-template.json" "$tmp/actions"; rmdir "$tmp"' EXIT
if [[ "$OSTYPE" == msys* || "$OSTYPE" == cygwin* ]]; then tmp=$(cygpath -m "$tmp"); fi
export RG=group APP=api apps_url=example CONTAINER_APPS_API=test
export MODULES_EXTERNAL_DATABASES_ENABLED=true MODULES_MCP_ENABLED=true
unset SQL_MCP_PROFILE EXTERNAL_DB_TUNNELS

az() {
  case "$1 $2" in
    'containerapp show')
      if [[ "$*" == *'--query properties '* ]]; then
        printf '%s\n' "$fixture"
      else
        printf '0\n'
      fi ;;
    'rest --method')
      [[ "$3" == PATCH && "$*" == *"@$tmp/external-db-template.json"* ]]
      echo applied >> "$tmp/actions" ;;
    *) echo "Unexpected az call" >&2; return 1 ;;
  esac
}
wait_for_app() { echo ready >> "$tmp/actions"; }
log() { :; }
run() (
  : > "$tmp/actions"
  # Use the deployment directory as the renderer's location when sourcing from stdin.
  source <(sed -n '/^reconcile_external_db_tunnels=false/,/^# Soporte a medias/{ /external_db_renderer=/c\
external_db_renderer="$PWD/external-db-tunnels.py"
p; }' "$provisioner")
  source <(sed -n '/^# Reconcile shared SQL sidecars/,/^log "Identidad de GitHub/{ /^log "Identidad de GitHub/d; p; }' "$provisioner")
)
fixture='{"template":{"containers":[{"name":"api"},{"name":"external-db-tunnel-14330","image":"cloudflare/cloudflared:2026.5.1","env":[{"name":"TUNNEL_SERVICE_TOKEN_ID","secretRef":"cf-access-client-id"},{"name":"TUNNEL_SERVICE_TOKEN_SECRET","secretRef":"cf-access-client-secret"}],"args":["access","tcp","--hostname","db.example.org","--url","127.0.0.1:14330"]}]},"configuration":{"secrets":[{"name":"sql-mcp-config-14330-v1"},{"name":"sql-mcp-db-14330-v1"},{"name":"sql-mcp-cert-14330-v1"}],"ingress":{"targetPort":8080}}}'
run
[[ ! -s "$tmp/actions" ]]
SQL_MCP_PROFILE=14330-v1 run
[[ "$(cat "$tmp/actions")" == $'applied\nready' ]]
grep -q '127.0.0.1:8090' "$tmp/external-db-template.json"
[[ $(grep -o 'external-db-tunnel-14330' "$tmp/external-db-template.json" | wc -l) -eq 1 ]]
if MODULES_MCP_ENABLED=false SQL_MCP_PROFILE=14330-v1 run; then exit 1; fi
if MODULES_EXTERNAL_DATABASES_ENABLED=false SQL_MCP_PROFILE=14330-v1 run; then exit 1; fi
if SQL_MCP_PROFILE=invalid run; then exit 1; fi
echo 'SQL MCP provisioning checks passed.'
