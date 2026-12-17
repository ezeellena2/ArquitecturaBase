#!/usr/bin/env bash
set -euo pipefail

# Runs the real secret and configuration blocks of the provisioner with a simulated az (AB-370): an installation never
# receives a Meta, Jira or SMTP secret that another installation already has, and turning WhatsApp off retires its
# number, its Meta settings and its secrets.
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
provisioner="$root/docs/deploy/provision-azure.sh"
tmp=$(mktemp -d)
export tmp
trap 'rm -f "$tmp/secrets.sh" "$tmp/settings.sh" "$tmp/calls" "$tmp/output"; rmdir "$tmp"' EXIT

awk '/^log "Secretos de la Api"/ { copying = 1 } /^log "Configuración de la Api"/ { exit } copying' \
  "$provisioner" > "$tmp/secrets.sh"
awk '/^log "Configuración de la Api"/ { copying = 1 }
  /^# Reconcile shared SQL sidecars/ { exit } copying' \
  "$provisioner" > "$tmp/settings.sh"

export RG=fixture-group APP=ca-arquitecturabase-acme REDIS_APP=ca-redis-acme INSTALLATION=acme
export CACHE_KEY_PREFIX=fixture ORIGIN=https://fixture.example ST=fixturestorage login_code_hash_ref=login-code-hash-key
export MODULES_BUSINESS_FORMS_ENABLED=true MODULES_AI_ENABLED=true MODULES_ARCA_ENABLED=true
export MODULES_EXTERNAL_DATABASES_ENABLED=false MODULES_MCP_ENABLED=false
export initialize_external_db_ring=false initialize_mcp_ring=false
loaded=" db-connection redis-connection login-code-hash-key signing-pfx pfx-password ai-installation-id ai-key-v1"
loaded+=" arca-installation-id arca-key-v1 smtp-password helpdesk-jira-token"
whatsapp_secrets=" whatsapp-access-token whatsapp-app-secret whatsapp-verify-token "
export existing_secrets="$loaded$whatsapp_secrets"
export fixture_whatsapp_settings=$'WhatsApp__PhoneNumberId\nWhatsApp__AccessToken\nWhatsApp__MetaAppId'

log() { :; }
has_secret() { [[ "$existing_secrets" == *" $1 "* ]]; }
random_hex() { printf 'fixture-hex'; }
random_b64() { printf 'fixture-b64'; }
# Two other installations: dev, with its own credentials, and acme itself, which may keep the values it already has.
az() {
  printf '%s\n' "$*" >> "$tmp/calls"
  case "$1 $2" in
    'containerapp show')
      case " $* " in
        *WHATSAPP_DISPATCH_RESUME_PHONE_NUMBER_ID*) printf '\n' ;;
        *"HashKey'].secretRef"*) printf 'login-code-hash-key\n' ;;
        *"containers[0].name"*) printf 'api\n' ;;
        *"ExternalDatabases__SecretProtection__ActiveKeyId"*|*"Mcp__SecretProtection__ActiveKeyId"*) printf 'existing\n' ;;
        *"starts_with(name, 'WhatsApp__')"*) printf '%s\n' "$fixture_whatsapp_settings" ;;
        *) return 99 ;;
      esac ;;
    'containerapp list')
      printf 'rg-arquitecturabase-dev\tca-arquitecturabase-dev\nfixture-group\tca-arquitecturabase-acme\n' ;;
    'containerapp secret')
      case "$3" in
        list)
          case " $* " in
            *' --name ca-arquitecturabase-dev '*)
              printf 'smtp-password\tdev-smtp\nwhatsapp-access-token\tdev-meta-token\nwhatsapp-app-secret\tdev-app-secret\n'
              printf 'whatsapp-verify-token\tdev-verify\nhelpdesk-jira-token\tdev-jira\n' ;;
            *' --name ca-arquitecturabase-acme '*)
              printf 'smtp-password\tacme-smtp\nwhatsapp-access-token\tacme-meta-token\n' ;;
            *) return 99 ;;
          esac ;;
        set | remove) ;;
        *) return 99 ;;
      esac ;;
    'containerapp update') ;;
    *) printf 'Unexpected Azure CLI invocation: %s\n' "$*" >&2; return 99 ;;
  esac
}
export -f log has_secret random_hex random_b64 az

fail() { printf '%s\n' "$*" >&2; [[ ! -f $tmp/output ]] || cat "$tmp/output" >&2; exit 1; }
run_secrets() { # the variables of the run
  : > "$tmp/calls"
  env "$@" bash -euo pipefail -c 'new_secrets=(); source "$tmp/secrets.sh"' > "$tmp/output" 2>&1
}
run_settings() { # the variables of the run
  : > "$tmp/calls"
  env "$@" bash -euo pipefail -c 'source "$tmp/settings.sh"' > "$tmp/output" 2>&1
}
line_of() { grep -n -- "$1" "$tmp/calls" | head -n 1 | cut -d : -f 1; }

[[ -s $tmp/secrets.sh && -s $tmp/settings.sh ]] || fail 'The provisioner blocks under test were not found.'

unset EXTERNAL_DB_TUNNELS
run_secrets MODULES_EXTERNAL_DATABASES_ENABLED=true MODULES_MCP_ENABLED=true SQL_MCP_PROFILE=14330-v1 \
  MODULES_WHATSAPP_ENABLED=false MODULES_HELPDESK_ENABLED=false \
  existing_secrets="$loaded cf-access-client-id cf-access-client-secret " || fail 'Could not preserve the existing database tunnel.'

credentials=(MODULES_WHATSAPP_ENABLED=true MODULES_HELPDESK_ENABLED=true WHATSAPP_PHONE_NUMBER_ID=1
  HELPDESK_JIRA_BASE_URL=https://fixture.example SMTP_PASSWORD=acme-smtp WHATSAPP_ACCESS_TOKEN=acme-meta-token
  WHATSAPP_APP_SECRET=acme-app-secret WHATSAPP_VERIFY_TOKEN=acme-verify HELPDESK_JIRA_API_TOKEN=acme-jira)
run_secrets "${credentials[@]}" || fail 'Credentials of its own, or the ones it already had, were refused.'
[[ $(grep -c '^containerapp secret set' "$tmp/calls") == 1 ]] || fail 'Credentials of its own were not loaded.'

for reused in SMTP_PASSWORD=dev-smtp WHATSAPP_ACCESS_TOKEN=dev-meta-token WHATSAPP_APP_SECRET=dev-app-secret \
  WHATSAPP_VERIFY_TOKEN=dev-verify HELPDESK_JIRA_API_TOKEN=dev-jira; do
  if run_secrets "${credentials[@]}" "$reused"; then
    fail "A secret that another installation has was accepted (${reused%%=*})."
  fi
  ! grep -q '^containerapp secret set' "$tmp/calls" || fail "A reused secret reached Azure (${reused%%=*})."
  grep -q '(dev)' "$tmp/output" || fail 'The refusal does not name the installation that has the secret.'
  ! grep -q 'dev-' "$tmp/output" || fail 'The refusal shows a secret value.'
done

run_secrets MODULES_WHATSAPP_ENABLED=true MODULES_HELPDESK_ENABLED=true || fail 'A run without credentials failed.'
! grep -q '^containerapp list' "$tmp/calls" || fail 'A run without credentials read other installations.'
printf 'Credentials of each installation simulation passed.\n'

run_settings MODULES_WHATSAPP_ENABLED=false MODULES_HELPDESK_ENABLED=true || fail 'Turning WhatsApp off failed.'
grep -q -- '^containerapp update .* --remove-env-vars WhatsApp__PhoneNumberId WhatsApp__AccessToken WhatsApp__MetaAppId' \
  "$tmp/calls" || fail 'Turning WhatsApp off kept its number or its Meta settings.'
retired='containerapp secret remove --resource-group fixture-group --name ca-arquitecturabase-acme --secret-names'
retired+=' whatsapp-access-token whatsapp-app-secret whatsapp-verify-token --output none'
grep -Fxq "$retired" "$tmp/calls" || fail 'Turning WhatsApp off kept its token.'
(( $(line_of '^containerapp update') < $(line_of '^containerapp secret remove') )) ||
  fail 'The secrets must be removed after the revision stops using them.'

run_settings MODULES_WHATSAPP_ENABLED=false MODULES_HELPDESK_ENABLED=true existing_secrets="$loaded " \
  fixture_whatsapp_settings='' || fail 'Turning WhatsApp off again failed.'
! grep -q -- '--remove-env-vars\|secret remove' "$tmp/calls" || fail 'Nothing was left to retire, but something was.'

run_settings MODULES_WHATSAPP_ENABLED=true MODULES_HELPDESK_ENABLED=true WHATSAPP_PHONE_NUMBER_ID=1 \
  WHATSAPP_META_APP_ID=42 || fail 'WhatsApp could not be configured.'
grep -q '^containerapp update .* WhatsApp__MetaAppId=42 ' "$tmp/calls" || fail 'The app of the installation was not set.'
! grep -q -- '--remove-env-vars\|secret remove' "$tmp/calls" || fail 'WhatsApp on retired its own settings.'
printf 'WhatsApp retirement simulation passed.\n'
