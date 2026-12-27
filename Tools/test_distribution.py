"""Exercise the clean package audit against temporary copies. Pass a clean package folder."""
from pathlib import Path
import os
import shutil
import sys
import tempfile

from audit_distribution import ROOT, audit

original = Path(sys.argv[1])
cache = Path(os.environ.get("NUGET_PACKAGES",ROOT/".tools/packages"))
with tempfile.TemporaryDirectory() as scratch:
    folder = Path(scratch)/"package"
    shutil.copytree(original,folder)
    print("PASS clean",audit(folder,cache)["rid"])
    for name, change, message in [
        ("Notices/Skia-HarfBuzz-third-party.txt",None,"Skia-HarfBuzz-third-party"),
        ("Notices/GeoNames.txt",b"missing attribution","Notice mismatch"),
        ("Avalonia.Base.dll",b"changed dependency","Changed dependency"),
        ("model/voacapl.exe",b"placeholder","Unexpected or missing files"),
        ("BandForecast.dll",b"/Tartanleaf.png","embedded branding"),
        ("BandForecast.Core.dll",b"C:"+bytes([92])+b"Users"+bytes([92])+b"developer","Private build path"),
        ("BandForecast.Core.dll",("/ho"+"me/example/build").encode("utf-16le"),"Private build path"),
    ]:
        file = folder/name
        before = file.read_bytes() if file.exists() else None
        file.parent.mkdir(parents=True,exist_ok=True)
        if change is None:
            file.unlink()
        else:
            file.write_bytes(change)
        try:
            audit(folder,cache)
        except (FileNotFoundError,ValueError) as err:
            if message not in str(err):
                raise
            print("PASS rejected",name)
        else:
            raise AssertionError("Unexpected acceptance of "+name)
        if before is None:
            file.unlink()
        else:
            file.write_bytes(before)
