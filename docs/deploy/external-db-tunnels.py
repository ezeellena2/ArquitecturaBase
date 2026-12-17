"""Render the Container App template for the external SQL Server tunnels."""
import argparse
import json
import re
import sys

PREFIX = "external-db-tunnel-"
# Last confirmed version for headless Access service-token connections (cloudflare/cloudflared#1673).
IMAGE = "cloudflare/cloudflared:2026.5.1"
LABEL = re.compile(r"[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?")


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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--validate", action="store_true")
    parser.add_argument("tunnels")
    arguments = parser.parse_args()
    try:
        entries = tunnels(arguments.tunnels)
    except ValueError as error:
        parser.error(str(error))
    if not arguments.validate:
        patch = render(json.load(sys.stdin), entries)
        if patch is not None:
            json.dump(patch, sys.stdout)


if __name__ == "__main__":
    main()
