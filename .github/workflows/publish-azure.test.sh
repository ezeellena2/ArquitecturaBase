#!/usr/bin/env bash
set -euo pipefail

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -f "$tmp/settings" "$tmp/output" "$tmp/github-output" "$tmp/github-summary"; rmdir "$tmp"' EXIT
provisioner="$root/docs/deploy/provision-azure.sh"

read_settings() {
  local login_code_hash_ref=fixture-current
  local EXTRA_SETTINGS_FILE="$tmp/settings"
  local settings=()
  source <(sed -n '/^  "Authentication__LoginCode__HashKey=secretref:/p' "$provisioner" |
    sed 's/^  /settings+=(/; s/$/)/')
  source <(awk '/^if \[\[ -n "\$\{EXTRA_SETTINGS_FILE:-\}" \]\]; then/ { copying=1 }
    copying { print } copying && /^fi$/ { exit }' "$provisioner")
  printf '%s\n' "${settings[@]}"
}

for setting in 'Authentication__LoginCode__HashKey' 'authentication:logincode__hashkey' \
  'WHATSAPP_DISPATCH_COMPATIBILITY' 'WHATSAPP_DISPATCH_RESUME_PHONE_NUMBER_ID'; do
  printf '%s=secretref:fixture-prior\n' "$setting" > "$tmp/settings"
  # The provisioner must fail before exposing the final environment to an Azure update.
  if (read_settings) > "$tmp/output" 2>&1; then
    printf 'The extra file overrode a reserved setting: %s\n' "$setting" >&2
    exit 1
  fi
  grep -q 'control de publicación' "$tmp/output"
done

printf '%s\n' 'Authentication__Google__ClientId=fixture' > "$tmp/settings"
expected=$'Authentication__LoginCode__HashKey=secretref:fixture-current\nAuthentication__Google__ClientId=fixture'
[[ $(read_settings) == "$expected" ]]
printf 'Provisioning variables simulation passed.\n'

pick_release() {
  local TARGET_ENVIRONMENT=$1 REQUESTED_RUN=$2 GITHUB_REF=${3:-refs/heads/main}
  local DEV_DEPLOY_ENABLED=${4:-true}
  local GITHUB_REPOSITORY=fixture/repo GITHUB_OUTPUT="$tmp/github-output"
  local GITHUB_STEP_SUMMARY="$tmp/github-summary"
  gh() {
    case "$1 $2" in
      "api repos/fixture/repo/actions/runs/42") printf 'fixture-run\n' ;;
      "api repos/fixture/repo/actions/runs/42/artifacts") printf '42\n' ;;
      *) return 1 ;;
    esac
  }
  jq() {
    case "$1" in
      -e) [[ $(cat) == fixture-run ]] ;;
      -r) [[ $(cat) == fixture-run ]] && printf '12345678\n' ;;
      *) return 1 ;;
    esac
  }
  source <(awk '/^        id: pick$/ { picking=1 } /^        run: \|$/ && picking { copying=1; next }
    /^  publish:$/ { exit } copying { sub(/^          /, ""); print }' \
    "$root/.github/workflows/deploy-production.yml")
}

pick_release dev 42
grep -qx 'run-id=42' "$tmp/github-output"
grep -q 'Destino: dev' "$tmp/github-summary"
for request in 'dev::refs/heads/main:true' 'dev:42:refs/heads/stale:true' 'dev:42:refs/heads/main:false'; do
  IFS=: read -r environment run_id branch enabled <<< "$request"
  if (pick_release "$environment" "$run_id" "$branch" "$enabled") > "$tmp/output" 2>&1; then
    printf 'Unexpectedly accepted rollback request %s\n' "$request" >&2
    exit 1
  fi
done
pick_release prod-fixture 42
printf 'Manual package selection simulation passed.\n'
