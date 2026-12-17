"""Offline deployment checks. Run with Python 3, without Azure or Docker."""
import copy
import json
from pathlib import Path
import runpy
import unittest

DEPLOY = Path(__file__).resolve().parents[2] / "docs" / "deploy"
renderer = runpy.run_path(str(DEPLOY / "external-db-tunnels.py"))


def secrets(profile):
    return [{"name": "sql-mcp-" + kind + "-" + profile} for kind in ("config", "cert", "db")]


class SqlMcpSidecarTests(unittest.TestCase):
    def setUp(self):
        self.api = {"name": "api", "image": "example/api", "env": [{"name": "Setting", "value": "keep"}]}
        self.tunnel = renderer["sidecar"]("db.example.org", "14330")
        self.original = {"containers": [self.api, self.tunnel, {"name": "other"}],
                         "revisionSuffix": "old", "scale": {"maxReplicas": 2},
                         "volumes": [{"name": "existing", "storageType": "EmptyDir"}]}
        self.properties = {"template": copy.deepcopy(self.original),
                           "configuration": {"secrets": secrets("14330-v1"),
                                             "ingress": {"targetPort": 8080}}}

    def apply(self, profile="14330-v1", entries=None):
        patch = renderer["render_app"](self.properties, entries, profile)
        if patch:
            self.assertEqual(set(patch["properties"]), {"template"})
            self.properties["template"] = patch["properties"]["template"]
        return patch

    def test_existing_tunnel_is_shared_without_modifying_ingress_or_other_containers(self):
        patch = self.apply()
        template = self.properties["template"]
        self.assertEqual(template["containers"][:-1], self.original["containers"])
        self.assertEqual(template["scale"], self.original["scale"])
        self.assertEqual(template["revisionSuffix"], "")
        dab = template["containers"][-1]
        self.assertEqual(dab["name"], "sql-mcp")
        self.assertIn("@sha256:", dab["image"])
        self.assertIn({"name": "ASPNETCORE_URLS", "value": "http://127.0.0.1:8090"}, dab["env"])
        self.assertIn({"name": "SQL_MCP_CONNECTION", "secretRef": "sql-mcp-db-14330-v1"}, dab["env"])
        self.assertNotIn("cf-access-client", json.dumps(dab))
        self.assertEqual(dab["volumeMounts"][0]["mountPath"], "/etc/ab-sql-mcp")
        self.assertIn("/etc/ab-sql-mcp/dab-config.json", dab["args"])
        self.assertEqual(template["volumes"][0], self.original["volumes"][0])
        volume = template["volumes"][1]
        self.assertEqual(volume["name"], dab["volumeMounts"][0]["volumeName"])
        self.assertEqual(volume["storageType"], "Secret")
        self.assertEqual({v["path"]: v["secretRef"] for v in volume["secrets"]},
                         {"dab-config.json": "sql-mcp-config-14330-v1", "sql.pem": "sql-mcp-cert-14330-v1"})
        self.assertNotIn("Password=", json.dumps(patch))
        self.assertIsNone(self.apply())
        self.assertIsNone(self.apply(None))

    def test_profile_rotation_and_explicit_removal_preserve_the_existing_tunnel(self):
        self.apply()
        self.properties["configuration"]["secrets"] += secrets("14330-v2")
        edited = self.apply("14330-v2")
        self.assertNotIn("14330-v1", json.dumps(edited))
        self.assertEqual(len(self.properties["template"]["containers"]), 4)
        self.apply("off")
        self.assertEqual(self.properties["template"], {**self.original, "revisionSuffix": ""})
        self.assertIsNone(self.apply("off"))

    def test_omitting_settings_never_adds_a_service(self):
        self.assertIsNone(self.apply(None))

    def test_azure_defaults_and_secret_order_do_not_create_another_revision(self):
        self.apply()
        template = self.properties["template"]
        template["containers"][-1]["resources"]["ephemeralStorage"] = "2Gi"
        template["containers"][-1]["env"][0]["secretRef"] = None
        template["containers"][-1]["volumeMounts"][0]["subPath"] = None
        template["volumes"][-1]["secrets"].reverse()
        self.assertIsNone(self.apply())

    def test_internal_listener_cannot_have_an_additional_public_port(self):
        self.properties["configuration"]["ingress"]["additionalPortMappings"] = [
            {"targetPort": 8090, "exposedPort": 443, "external": True}]
        with self.assertRaises(ValueError):
            self.apply()

    def test_supplied_dab_configuration_only_exposes_reads(self):
        config = json.loads((DEPLOY / "sql-mcp.example.json").read_text(encoding="utf-8"))
        self.assertEqual(config["data-source"]["connection-string"], "@env('SQL_MCP_CONNECTION')")
        runtime = config["runtime"]
        self.assertFalse(runtime["graphql"]["enabled"] or runtime["rest"]["enabled"])
        self.assertTrue(runtime["mcp"]["enabled"])
        tools = runtime["mcp"]["dml-tools"]
        self.assertEqual({key for key, enabled in tools.items() if enabled},
                         {"describe-entities", "read-records", "aggregate-records"})
        for entity in config["entities"].values():
            self.assertEqual(entity["permissions"][0]["actions"], ["read"])

    def test_missing_secret_or_unsafe_ingress_blocks_activation(self):
        for secret in secrets("14330-v1"):
            with self.subTest(secret=secret):
                self.properties["configuration"]["secrets"].remove(secret)
                with self.assertRaises(ValueError):
                    self.apply()
                self.properties["configuration"]["secrets"].append(secret)
        self.properties["configuration"]["ingress"]["targetPort"] = 8090
        with self.assertRaises(ValueError):
            self.apply()

    def test_requires_a_real_managed_listener_on_the_selected_port(self):
        self.properties["template"]["containers"][1]["args"][-1] = "0.0.0.0:14330"
        with self.assertRaises(ValueError):
            self.apply()
        self.properties["template"]["containers"].pop(1)
        with self.assertRaises(ValueError):
            self.apply()
        self.assertTrue(self.apply(entries=[("db.example.org", "14330")]))

    def test_wrong_image_command_or_missing_cloudflare_references_block_activation(self):
        for drift in ({"image": "other"}, {"command": ["other"]}, {"env": []}):
            self.properties["template"]["containers"][1] = {**self.tunnel, **drift}
            with self.subTest(drift=drift), self.assertRaises(ValueError):
                self.apply()

    def test_cannot_silently_drop_or_retarget_an_in_use_tunnel(self):
        self.apply()
        for entries in ([], [("changed.example.org", "14330")]):
            with self.assertRaises(ValueError):
                self.apply(None, entries)
        self.apply("off", [])
        self.assertEqual([c["name"] for c in self.properties["template"]["containers"]], ["api", "other"])

    def test_rejects_reserved_names_and_invalid_profiles(self):
        for invalid in ("", "1433-v1", "14330", "14330-v1/other", "12345-v1"):
            with self.assertRaises(ValueError):
                self.apply(invalid)
        self.properties["template"]["containers"].append({"name": "sql-mcp", "image": "foreign"})
        with self.assertRaises(ValueError):
            self.apply()


if __name__ == "__main__":
    unittest.main()
