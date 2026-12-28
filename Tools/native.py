"""Build the reviewed VOACAPL subset and its replaceable math DLL on Windows x64."""
import hashlib, os, re, shutil, subprocess, sys, zipfile
from pathlib import Path

MODEL = Path(__file__).resolve().parents[1]/"Model"
FC = "gfortran"
FLAGS = ["-O2", "-w", "-fallow-argument-mismatch"]

def check(path, digest):
    if hashlib.sha256(path.read_bytes()).hexdigest()!=digest:
        raise ValueError(f"Unexpected {path.name}. Check the compiler, version and source files.")

def run(*args, cwd=None):
    subprocess.run(args,cwd=cwd,check=True)

def build(work):
    if os.name!="nt":
        raise OSError("This packaging script targets Windows x64.")
    link=["-static-libgfortran","-static-libgcc","-Wl,--no-insert-timestamp"]
    # MinGW's if-exists splits the object path at spaces in the SDK root.
    specs = subprocess.check_output([FC,"-dumpspecs"],text=True)
    if "%:if-exists(default-manifest.o%s)" in specs:
        custom = work/"link.specs"
        rule = specs.split("*endfile:\n",1)[1].split("\n",1)[0]
        custom.write_text("*endfile:\n"+rule.replace("%:if-exists(default-manifest.o%s)","default-manifest.o%s")+"\n\n")
        link.append("-specs="+str(custom))
    src = work/"engine-src"
    shutil.copytree(MODEL/"src",src/"src")
    # Follow upstream source lists and link order. Never build DST converters.
    libs = []
    for module in ["modules","hfmufesw","voa_lib","wp10dwin","voacapw"]:
        folder = src/"src"/module
        make = (folder/"Makefile.am").read_text().replace("\\\n"," ")
        files = [s for s in re.search(r"_SOURCES\s*=(.*)",make)[1].split() if s.endswith((".for",".f95"))]
        flags = ["-cpp", "-DVERSION='0.7.7'"] if module=="modules" else [
            "-fno-backslash","-ffixed-line-length-none","-fno-sign-zero","-I../modules"]
        if module=="voacapw":
            flags.append("-cpp")
        run(FC,*FLAGS,*flags,"-c",*files,cwd=folder)
        objects = [str(Path(f).with_suffix(".o")) for f in files]
        if module=="voacapw":
            map_flags = ["-Wl,-Map,engine.map"]
            run(FC,*link,*map_flags,"-o",work/"voacapl.exe",*objects,*libs[1:],libs[0],cwd=folder)
        else:
            lib=folder/"libmodel.a"
            run("ar","rcs",lib,*objects,cwd=folder)
            libs.append(lib)


    check(work/"voacapl.exe","e24bb2ce543e7fd61c41761d3e02bd2e1cb454f9dd34064592f4b3ba6193c99d")
    dll=Path(shutil.which(FC)).parent/"libwinpthread-1.dll"
    check(dll,"2512e8e9ceecd1c47d894a3cd38b895e1f40f3d42d0ccebc2a1521ee2fe496a9")
    source=MODEL/"runtime/quadmath-source.zip"
    check(source,"67dbbd99086c3cf056afd555cfe6fc97f2c745922beeee2ae24970ef2e6440fd")
    with zipfile.ZipFile(source) as z:
        z.extractall(work/"quad")
    run(sys.executable,work/"quad/build_quadmath.py",work/"math")
    check(work/"math/libquadmath-0.dll","cc54eac9422763e0a1f6786f526b75cca907b655877b3af6f5daa677129ab87d")
    target=work/"portable/model"
    shutil.copytree(MODEL/"runtime",target)
    for file in [work/"voacapl.exe",dll,work/"math/libquadmath-0.dll"]:
        shutil.copyfile(file,target/file.name)
    (target/"SHA256SUMS").write_bytes("".join(hashlib.sha256(p.read_bytes()).hexdigest()+"  "+p.name+"\n" for p in sorted(target.iterdir())).encode())

if __name__=="__main__":
    build(Path(sys.argv[1]).resolve())
