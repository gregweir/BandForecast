"""Compile the selected VOACAPL sources in upstream order, outside the source tree."""
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

out = Path(sys.argv[1]).resolve()
shutil.copytree("Model/src", out / "src")
compiler = os.environ["FC"]
libs = []
for module in ("modules", "hfmufesw", "voa_lib", "wp10dwin", "voacapw"):
    folder = out / "src" / module
    make = (folder / "Makefile.am").read_text().replace("\\\n", " ")
    names = re.search(r"_SOURCES\s*=(.*)", make)[1].split()
    sources = [s for s in names if s.endswith((".for", ".f95"))]
    flags = ["-fno-backslash", "-ffixed-line-length-none", "-fno-sign-zero", "-I../modules"]
    if module == "modules":
        flags = ["-cpp", "-DVERSION='0.7.7'"]
    if module == "voacapw":
        flags.append("-cpp")
    subprocess.run([compiler, "-O2", "-w", "-fallow-argument-mismatch",
                    *flags, "-c", *sources], cwd=folder, check=True)
    objects = [str(Path(s).with_suffix(".o")) for s in sources]
    if module == "voacapw":
        engine = out / "BandForecast-0.144.0-linux-x64/model/voacapl"
        subprocess.run([compiler, "-static-libgfortran", "-static-libgcc",
                        "-Wl,-Map,engine.map", "-B/usr/lib/gcc/x86_64-linux-gnu/13/",
                        "-B/usr/libexec/gcc/x86_64-linux-gnu/13/",
                        "-o", engine, *objects, *libs[1:], libs[0]], cwd=folder, check=True)
    else:
        subprocess.run(["ar", "rcs", "libmodel.a", *objects], cwd=folder, check=True)
        libs.append(folder / "libmodel.a")
