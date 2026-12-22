# Temporary: a winget REST source with one package, read from packaging/winget.
import json, socket, ssl, sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import yaml

folder, which, certificate, key = Path(sys.argv[1]), sys.argv[2], sys.argv[3], sys.argv[4]
name = "TRGamer-tech.FluentTaskScheduler"
installer = yaml.safe_load((folder / f"{name}.installer.yaml").read_text())
locale = yaml.safe_load((folder / f"{name}.locale.en-US.yaml").read_text())
version = installer["PackageVersion"]
shared = {k: installer[k] for k in ("MinimumOSVersion", "InstallerType", "UpgradeBehavior", "AppsAndFeaturesEntries") if k in installer}
installers = [{**shared, **one, "InstallerIdentifier": str(i),
               "InstallerUrl": f"http://localhost:8123/{one['InstallerUrl'].rsplit('/', 1)[1]}"}
              for i, one in enumerate(installer["Installers"])]
if which == "old":  # as the manifest was before: no scopes, and only the MSI's own entry
    installers = [{k: v for k, v in one.items() if k not in ("Scope", "InstallerSwitches", "AppsAndFeaturesEntries")}
                  for one in installers if one["Scope"] == "user"]
codes = sorted({one["ProductCode"] for one in installers}
               | {e["ProductCode"] for one in installers for e in one.get("AppsAndFeaturesEntries", [])})

def matches(field, keyword):
    keyword = (keyword or "").lower()
    if field == "ProductCode": return keyword in (c.lower() for c in codes)
    if field in ("PackageIdentifier", None): return keyword in name.lower()
    if field in ("PackageName", "Moniker"): return keyword in "fluenttaskscheduler"
    return False

class Source(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def answer(self, data, **more):
        body = json.dumps({"Data": data, **more}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path.startswith("/api/information"):
            self.answer({"SourceIdentifier": "Trial", "ServerSupportedVersions": ["1.0.0", "1.1.0", "1.4.0"]})
        else:
            print("manifest:", self.path, flush=True)
            self.answer({"PackageIdentifier": name, "Versions": [{
                "PackageVersion": version,
                "DefaultLocale": {k: locale[k] for k in ("PackageLocale", "Publisher", "PackageName", "License", "ShortDescription")},
                "Installers": installers}]})

    def do_POST(self):
        asked = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        any_of = [(i["PackageMatchField"], i["RequestMatch"].get("KeyWord")) for i in asked.get("Inclusions") or []]
        if asked.get("Query"): any_of.append((None, asked["Query"].get("KeyWord")))
        all_of = [(f["PackageMatchField"], f["RequestMatch"].get("KeyWord")) for f in asked.get("Filters") or []]
        found = (not any_of or any(matches(*one) for one in any_of)) and all(matches(*one) for one in all_of) and bool(any_of or all_of)
        if found or "fluent" in json.dumps(asked).lower(): print("search:", any_of, all_of, "->", found, flush=True)
        self.answer([{"PackageIdentifier": name, "PackageName": locale["PackageName"], "Publisher": locale["Publisher"],
                      "Versions": [{"PackageVersion": version, "ProductCodes": codes}]}] if found else [])

    def log_message(self, *_): pass

class Server(ThreadingHTTPServer):
    address_family = socket.AF_INET6  # "localhost" is ::1 first of all, and 127.0.0.1 after that
    daemon_threads = True

    def server_bind(self):
        self.socket.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 0)
        super().server_bind()

    def get_request(self):  # the handshake is done by the connection's own thread
        connection, address = self.socket.accept()
        return context.wrap_socket(connection, server_side=True, do_handshake_on_connect=False), address

context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.load_cert_chain(certificate, key)
Server(("::", 8443), Source).serve_forever()
