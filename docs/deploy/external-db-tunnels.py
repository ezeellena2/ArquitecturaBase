"""Render the shared SQL tunnels and optional private SQL MCP sidecar."""
import argparse
import json
import re
import sys

PREFIX = "external-db-tunnel-"
# Last confirmed version for headless Access service-token connections (cloudflare/cloudflared#1673).
IMAGE = "cloudflare/cloudflared:2026.5.1"
LABEL = re.compile(r"[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?")
SQL_MCP = "sql-mcp"
MOUNT = "/etc/ab-sql-mcp"
# Microsoft Data API builder 2.1.7. Image identity is independent of the API release.
DAB_IMAGE = ("mcr.microsoft.com/azure-databases/data-api-builder@sha256:"
             "23373bbd1c773ff9570f3b0e14fec0cfff3f042d052c9e26e3c6826ff3ff377a")

# DAB needs SQL metadata at startup. The tunnel starts concurrently in the same replica.
# Do not make the API depend on SQL or probe the database while DAB is up.
START_DAB = """set -eu
trap 'kill "$pid" 2>/dev/null || true; exit 0' TERM INT
delay=2
while :; do
    dotnet /App/Microsoft.DataApiBuilder.dll start --config "$1" --no-https-redirect --log-level Critical &
    pid=$!
    wait "$pid" || true
    echo "SQL MCP stopped. Retrying in ${delay}s." >&2
    sleep "$delay" &
    pid=$!
    wait "$pid"
    if [ "$delay" -lt 60 ]; then delay=$((delay * 2)); fi
    if [ "$delay" -gt 60 ]; then delay=60; fi
done"""


def sql_mcp_sidecar(profile):
    return {
        "name": SQL_MCP,
        "image": DAB_IMAGE,
        "command": ["/bin/sh", "-c"],
        "args": [START_DAB, SQL_MCP, MOUNT + "/dab-config.json"],
        "env": [
            {"name": "ASPNETCORE_URLS", "value": "http://127.0.0.1:8090"},
            {"name": "SQL_MCP_CONNECTION", "secretRef": "sql-mcp-db-" + profile},
        ],
        "volumeMounts": [{"volumeName": SQL_MCP, "mountPath": MOUNT}],
        "resources": {"cpu": 0.5, "memory": "1Gi"},
    }


def sql_mcp_volume(profile):
    return {
        "name": SQL_MCP,
        "storageType": "Secret",
        "secrets": [
            {"secretRef": "sql-mcp-config-" + profile, "path": "dab-config.json"},
            {"secretRef": "sql-mcp-cert-" + profile, "path": "sql.pem"},
        ],
    }


def tunnels(specification):
    ports = set()
    entries = []
    for entry in specification.split(",") if specification else []:
        hostname, separator, port = entry.strip().partition(":")
        if (
            not separator
            or len(hostname) > 253
            or "." not in hostname
            or not all(LABEL.fullmatch(label) for label in hostname.split("."))
            or not hostname.rsplit(".", 1)[-1][0].isalpha()
            or not re.fullmatch(r"143[3-9][0-9]", port)
        ):
            raise ValueError("EXTERNAL_DB_TUNNELS requiere pares hostname:puerto del 14330 al 14399, separados por comas.")
        if port in ports:
            raise ValueError("EXTERNAL_DB_TUNNELS repite un puerto local.")
        ports.add(port)
        entries.append((hostname.lower(), port))
    return sorted(entries, key=lambda entry: entry[1])


def sidecar(hostname, port):
    return {
        "name": f"{PREFIX}{port}",
        "image": IMAGE,
        "args": ["access", "tcp", "--hostname", hostname, "--url", f"127.0.0.1:{port}"],
        "env": [
            {"name": "TUNNEL_SERVICE_TOKEN_ID", "secretRef": "cf-access-client-id"},
            {"name": "TUNNEL_SERVICE_TOKEN_SECRET", "secretRef": "cf-access-client-secret"},
        ],
        "resources": {"cpu": 0.25, "memory": "0.5Gi"},
    }


def managed_fields(container):
    fields = {
        "name": container["name"],
        "image": container["image"],
        "args": container.get("args", []),
        "env": [
            {"name": item["name"], "secretRef": item.get("secretRef")}
            for item in container.get("env", [])
        ],
        "resources": {key: container["resources"][key] for key in ("cpu", "memory")},
    }
    if container.get("command"):
        fields["command"] = container["command"]
    return fields


def render(template, entries):
    containers = template["containers"]
    desired = [sidecar(hostname, port) for hostname, port in entries]
    existing = [managed_fields(container) for container in containers if container["name"].startswith(PREFIX)]
    if existing == desired:
        return None
    updated = {key: value for key, value in template.items() if key != "revisionSuffix"}
    updated["revisionSuffix"] = ""
    updated["containers"] = [
        *(container for container in containers if not container["name"].startswith(PREFIX)),
        *desired,
    ]
    return {"properties": {"template": updated}}


def validate_profile(profile):
    if profile not in (None, "off") and not re.fullmatch(r"143[3-9][0-9]-v[1-9][0-9]{0,6}", profile):
        raise ValueError("SQL_MCP_PROFILE requiere puerto-versión (por ejemplo 14330-v1) u off.")


def managed_profile(containers, volumes):
    dab = next((c for c in containers if c["name"] == SQL_MCP), None)
    volume = next((v for v in volumes if v["name"] == SQL_MCP), None)
    if dab is None and volume is None:
        return None
    if dab and volume and volume.get("storageType") == "Secret":
        for env in dab.get("env") or []:
            if env["name"] == "SQL_MCP_CONNECTION" and (env.get("secretRef") or "").startswith("sql-mcp-db-"):
                profile = env["secretRef"][len("sql-mcp-db-"):]
                validate_profile(profile)
                actual = sorted(volume.get("secrets") or [], key=lambda item: item["path"])
                if profile != "off" and actual == sql_mcp_volume(profile)["secrets"]:
                    return profile
    raise ValueError("El nombre sql-mcp ya está en uso por un contenedor o volumen ajeno.")


def listener(containers, port):
    for container in containers:
        if container["name"] == PREFIX + port:
            args = container.get("args") or []
            if len(args) == 6:
                expected = sidecar(args[3], port)
                refs = {item["name"]: item.get("secretRef") for item in container.get("env") or []}
                if (not container.get("command") and container.get("image") == expected["image"]
                        and args == expected["args"]
                        and all(refs.get(item["name"]) == item["secretRef"] for item in expected["env"])):
                    return args[3]
    raise ValueError("El perfil SQL MCP necesita un túnel local activo en el puerto seleccionado.")


def render_app(properties, entries, profile):
    """None preserves an omitted setting. Explicit removal and tunnel changes share one revision."""
    validate_profile(profile)
    original = properties["template"]
    patch = render(original, entries) if entries is not None else None
    template = patch["properties"]["template"] if patch else original
    containers = template["containers"]
    volumes = template.get("volumes") or []
    previous = managed_profile(containers, volumes)
    if profile is None:
        profile = previous
    if not profile or (profile == "off" and not previous):
        return patch

    other_containers = [c for c in containers if c["name"] != SQL_MCP]
    other_volumes = [v for v in volumes if v["name"] != SQL_MCP]
    if profile != "off":
        port = profile.split("-")[0]
        hostname = listener(containers, port)
        if profile == previous and hostname != listener(original["containers"], port):
            raise ValueError("Cambió el destino del túnel. Revisá el certificado y usá otra versión del perfil SQL MCP.")
        config = properties["configuration"]
        ingress = config.get("ingress") or {}
        if ingress.get("targetPort") != 8080 or any(
                p.get("targetPort") == 8090 for p in ingress.get("additionalPortMappings") or []):
            raise ValueError("SQL MCP requiere el ingreso de la API en 8080 y el puerto 8090 privado.")
        names = {s["name"] for s in config.get("secrets") or []}
        if not all("sql-mcp-" + kind + "-" + profile in names for kind in ("config", "cert", "db")):
            raise ValueError("Faltan secretos de configuración, certificado o conexión para el perfil SQL MCP.")
        dab = sql_mcp_sidecar(profile)
        volume = sql_mcp_volume(profile)
        current = next((c for c in containers if c["name"] == SQL_MCP), {})
        if previous == profile and matches_dab(current, dab):
            return patch
        other_containers.append(dab)
        other_volumes.append(volume)
    updated = dict(template, containers=other_containers, volumes=other_volumes, revisionSuffix="")
    return {"properties": {"template": updated}}


def matches_dab(current, desired):
    # Azure adds default fields such as resources.ephemeralStorage and empty subPath.
    for key in ("image", "command", "args"):
        if current.get(key) != desired[key]:
            return False
    if any(current["resources"].get(k) != v for k, v in desired["resources"].items()):
        return False
    for key in ("env", "volumeMounts"):
        items = [{k: v for k, v in item.items() if v is not None} for item in current.get(key) or []]
        if items != desired[key]:
            return False
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--validate", action="store_true")
    parser.add_argument("--app", action="store_true", help="Read Container App properties instead of a template")
    parser.add_argument("--sql-mcp")
    parser.add_argument("tunnels", nargs="?")
    arguments = parser.parse_args()
    try:
        validate_profile(arguments.sql_mcp)
        entries = tunnels(arguments.tunnels) if arguments.tunnels is not None else None
        if arguments.validate:
            return
        if arguments.app:
            patch = render_app(json.load(sys.stdin), entries, arguments.sql_mcp)
        elif entries is not None and arguments.sql_mcp is None:
            patch = render(json.load(sys.stdin), entries)
        else:
            parser.error("Usá --app para configurar SQL MCP.")
    except ValueError as error:
        parser.error(str(error))
    if patch is not None:
        json.dump(patch, sys.stdout)


if __name__ == "__main__":
    main()
