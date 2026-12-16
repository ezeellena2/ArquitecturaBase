#!/usr/bin/env bash
# A private node per replica. PostgreSQL retains the original event through completion.
set -euo pipefail
: "${Messaging__Origin:?Missing stable messaging origin}"
if [[ -n "${ConnectionStrings__rabbitmq:-}" ]]; then
  echo "An external RabbitMQ connection cannot be used by the co-located image." >&2
  exit 1
fi

umask 077
node=$(mktemp -d /tmp/broker.XXXXXXXX)
password=$(openssl rand -hex 32)
# Trust the temporary issuer only inside this replica, retaining the public trust store.
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -days 3650 \
  -subj /CN=local-broker-ca -addext basicConstraints=critical,CA:TRUE \
  -addext keyUsage=critical,keyCertSign,cRLSign -keyout "$node/ca.key" -out "$node/ca.pem"
openssl req -new -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -subj /CN=localhost \
  -keyout "$node/node.key" -out "$node/node.csr"
openssl x509 -req -in "$node/node.csr" -CA "$node/ca.pem" -CAkey "$node/ca.key" \
  -days 3650 -out "$node/node.pem" -extfile <(printf '%s\n' \
  'subjectAltName=IP:127.0.0.1,DNS:localhost' 'extendedKeyUsage=serverAuth' 'basicConstraints=critical,CA:FALSE')
rm "$node/ca.key" "$node/node.csr"
trust=$(mktemp /tmp/api-trust.XXXXXXXX)
cat /etc/ssl/certs/ca-certificates.crt "$node/ca.pem" > "$trust"
chown app "$trust"
printf '[].\n' > "$node/plugins"
cat > "$node/rabbitmq.conf" <<EOF
listeners.tcp = none
listeners.ssl.1 = 127.0.0.1:5671
distribution.listener.interface = 127.0.0.1
ssl_options.cacertfile = $node/ca.pem
ssl_options.certfile = $node/node.pem
ssl_options.keyfile = $node/node.key
ssl_options.verify = verify_none
ssl_options.fail_if_no_peer_cert = false
default_user = dispatch
default_pass = $password
loopback_users.dispatch = true
default_user_tags.administrator = false
vm_memory_high_watermark.absolute = 180MiB
raft.wal_max_size_bytes = 16000000
log.console = true
log.console.level = warning
EOF
chown -R rabbitmq:rabbitmq "$node"

start_broker() {
  # Do not pass API secrets to Erlang. Reuse state only on an in-place process restart.
  env -i HOME="$node" PATH="$PATH" ERL_EPMD_ADDRESS=127.0.0.1 \
    RABBITMQ_NODENAME=rabbit@localhost RABBITMQ_MNESIA_BASE="$node/data" \
    RABBITMQ_CONFIG_FILE="$node/rabbitmq.conf" RABBITMQ_ENABLED_PLUGINS_FILE="$node/plugins" \
    RABBITMQ_LOGS=- RABBITMQ_SERVER_ADDITIONAL_ERL_ARGS='+S 1:1 +sbwt none +sbwtdcpu none +sbwtdio none' \
    gosu rabbitmq rabbitmq-server &
  broker=$!
}

stop_children() {
  trap - TERM INT
  kill -TERM "$api" 2>/dev/null || true
  wait "$api" 2>/dev/null || true
  kill -TERM "$broker" 2>/dev/null || true
  wait "$broker" 2>/dev/null || true
}
start_broker
umask 027
HOME=/home/app SSL_CERT_FILE="$trust" Messaging__LocalBroker=true \
  ConnectionStrings__rabbitmq="amqps://dispatch:$password@127.0.0.1:5671" \
  gosu app /usr/share/dotnet/dotnet ArquitecturaBase.Api.dll &
api=$!
unset password
trap 'stop_children; exit 0' TERM INT
for attempt in 1 2 3 4; do
  wait -n -p stopped "$api" "$broker" || true
  if [[ "$stopped" == "$api" || "$attempt" == 4 ]]; then
    stop_children
    exit 1
  fi
  echo "Local broker stopped. Restarting the broker process." >&2
  start_broker
done
