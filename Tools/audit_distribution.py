"""Check an unbranded, model-free self-contained publish against reviewed inputs.
Use Python 3.11+ and a populated NuGet cache. Prints a JSON inventory to stdout.
"""
import argparse
import hashlib
import json
import os
import re
from pathlib import Path
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
REVIEW = ROOT / "Tools/distribution-inputs.json"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def normalized(file):
    return file.read_bytes().replace(b"\r\n", b"\n") if file.suffix != ".gz" else file.read_bytes()


def audit(folder, cache):
    pins = json.loads(REVIEW.read_bytes())
    for path, digest in pins["inputs"].items():
        require(sha(normalized(ROOT/path)) == digest, "Re-review changed input "+path)
    deps = json.loads((folder/"BandForecast.deps.json").read_bytes())
    target = deps["runtimeTarget"]["name"]
    rid = target.split("/")[-1]
    require(rid in pins["runtimes"], "Unreviewed platform "+rid)
    lock = json.loads((ROOT/"Desktop/packages.lock.json").read_bytes())["dependencies"]
    expected = {"BandForecast.exe" if rid=="win-x64" else "BandForecast",
                "BandForecast.runtimeconfig.json", "BandForecast.deps.json"}
    for name in pins["inputs"]:
        if name.startswith("Notices/") or name in ("LICENSE","LICENSING.md"):
            require(normalized(folder/name)==normalized(ROOT/name), "Notice mismatch "+name)
            expected.add(name)
    if (folder/"BUILD.md").exists() or (ROOT/"Desktop/PracticeOnly").exists():
        require(normalized(folder/"BUILD.md")==normalized(ROOT/"BUILD.md"),"Changed build guide")
        expected.add("BUILD.md")
    if (folder/"README.md").exists() or (ROOT/"Desktop/PracticeOnly").exists():
        guide=ROOT/"Tools/Practice.md"
        if not guide.exists():
            guide=ROOT/"README.md"
        require(normalized(folder/"README.md")==normalized(guide),"Changed practice guide")
        expected.add("README.md")
    components = []
    for key, record in deps["targets"][target].items():
        name, version = key.split("/")
        if name in ("BandForecast","BandForecast.Core"):
            expected.add(name+".dll")
            continue
        runtime = name == "runtimepack.Microsoft.NETCore.App.Runtime."+rid
        package = name.removeprefix("runtimepack.") if runtime else name
        path = cache/package.lower()/version
        meta = json.loads((path/".nupkg.metadata").read_bytes())
        if runtime:
            require([version,meta["contentHash"]]==pins["runtimes"][rid],"Changed .NET runtime")
        else:
            require(name!="Avalonia.BuildServices", "Build service in runtime")
            locked = lock["net10.0"][name]
            require(version == locked["resolved"] and locked["contentHash"] == meta["contentHash"],
                    "Package differs from lock "+key)
        spec = ET.parse(next(path.glob("*.nuspec")))
        declared = spec.findtext(".//{*}license")
        notices = {}
        if package=="MQTTnet" or package=="Avalonia.Angle.Windows.Natives":
            notices["LICENSE"] = "MQTTnet.txt" if package=="MQTTnet" else "ANGLE.txt"
            require(declared=="LICENSE","Review file licence "+key)
        elif runtime:
            notices = {"LICENSE.TXT":"Dotnet.txt","THIRD-PARTY-NOTICES.TXT":"Dotnet-third-party.txt"}
        else:
            require(declared=="MIT","Unexpected licence "+key)
            if name.startswith(("HarfBuzzSharp","SkiaSharp")):
                notices["LICENSE.txt"] = name.split(".")[0]+".txt"
                if ".NativeAssets." in name:
                    notices["THIRD-PARTY-NOTICES.txt"]="Skia-HarfBuzz-third-party.txt"
        assets = []
        with ZipFile(next(path.glob("*.nupkg"))) as archive:
            index = {n.lower():n for n in archive.namelist()}
            for original,copy in notices.items():
                raw = archive.read(index[original.lower()])
                require(raw.replace(b"\r\n",b"\n")==normalized(folder/"Notices"/copy),
                        "Licence differs from package "+key+" "+original)
            for kind in ("native","runtime"):
                for source in record.get(kind,{}):
                    leaf = source.split("/")[-1]
                    if leaf.endswith(".pdb") and not (folder/leaf).exists():
                        continue
                    if runtime:
                        sub = "native" if kind=="native" else "lib/net10.0"
                        source = f"runtimes/{rid}/{sub}/{leaf}"
                    data = archive.read(index[source.lower()])
                    require((folder/leaf).read_bytes()==data,"Changed dependency "+leaf)
                    expected.add(leaf)
                    assets.append({"file":leaf,"sha256":sha(data)})
        components.append({"id":package,"version":version,"declared":declared,
                           "nugetContentHash":meta["contentHash"],"assets":assets})
    actual = set()
    for file in folder.rglob("*"):
        require(not file.is_symlink(),"Linked file "+str(file))
        if file.is_file():
            actual.add(file.relative_to(folder).as_posix())
    require(actual==expected,"Unexpected or missing files "+str(sorted(actual^expected)))
    # CodeView paths can remain in managed assemblies even when PDBs aren't shipped.
    for leaf in sorted(f for f in actual if f.startswith("BandForecast")):
        data=(folder/leaf).read_bytes().replace(b"\x00",b"")
        require(not re.search(rb"(?i)(?:[a-z]:[\\/]+users[\\/]|/(?:home|users)/[^/ ]+/)",data),
                "Private build path in "+leaf)
    app = (folder/"BandForecast.dll").read_bytes().lower()
    for asset in (b"tartanleaf.png",b"bandforecast.ico"):
        require(b"/"+asset not in app, "Check for embedded branding "+asset.decode())
    return {"rid":rid,"dependencies":components,"files":len(actual),
            "notices":sum(f.startswith("Notices/") for f in actual)}


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder",type=Path)
    parser.add_argument("--cache",type=Path,default=os.getenv("NUGET_PACKAGES",ROOT/".tools/packages"))
    args = parser.parse_args()
    print(json.dumps(audit(args.folder,args.cache),indent=2))
