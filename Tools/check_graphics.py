"""Require reviewed graphics packages and their actual x64 payloads before packing."""
import hashlib
import json
import sys
from pathlib import Path

PINS = {
    "win-x64": {
        "HarfBuzzSharp": "4fc97cd4463f0a4596d3c55bc169c658838a8131e22a92ad2a408e76f552032a",
        "SkiaSharp": "9f01058a37f223fd03ce5e25cdf7a7d986ea5421cc6f291dc27520e646138a44",
    },
    "linux-x64": {
        "HarfBuzzSharp": "5f206eb405a49822404b66994123458fcb86d46f8f4544c4c440abe017057264",
        "SkiaSharp": "2e7e68d51818b3264128f63b6f5b73ccc2fe148d36ed50f40822d6a5488a6f89",
    },
}


def verify(folder):
    deps = json.loads((folder / "BandForecast.deps.json").read_bytes())
    target = deps["runtimeTarget"]["name"]
    rid = target.split("/")[-1]
    native, ext = {"win-x64": ("Win32", ".dll"), "linux-x64": ("Linux", ".so")}[rid]
    packages = deps["targets"][target]
    for name, version, marker in [("HarfBuzzSharp", "15.0.0.100", b"15.0.0"),
                                  ("SkiaSharp", "4.159.0", b"1.6.59")]:
        for package in [name, name + ".NativeAssets." + native]:
            if package + "/" + version not in packages:
                raise ValueError(f"Expected {package} {version} on {rid}")
        file = "lib" + name + ext
        data = (folder / file).read_bytes()
        if hashlib.sha256(data).hexdigest() != PINS[rid][name] or b"\0" + marker + b"\0" not in data:
            raise ValueError(f"Unreviewed {file} on {rid}. Review upstream advisories before changing pins.")
        print(f"Verified {rid} {file} ({version}), native version marker {marker.decode()}")


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
