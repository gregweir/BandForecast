"""Create a stable Windows ZIP with an inventory of every file."""
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import csv, hashlib, sys

def pack(folder,archive):
    files=sorted(p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file())
    if len(files)!=len(set(n.lower() for n in files)):
        raise ValueError("Duplicate paths")
    rows=[]
    with ZipFile(archive,"x") as z:
        for n in files:
            if n.lower().endswith((".pdb",".daw",".bin",".asc",".tgz",".dat",".out")) or "itshfbc_" in n.lower():
                raise ValueError(n)
            data=(folder/n).read_bytes()
            info=ZipInfo(n)
            info.create_system=3
            info.external_attr=0o100644<<16
            z.writestr(info,data,compress_type=ZIP_DEFLATED,compresslevel=9)
            rows.append([n,len(data),hashlib.sha256(data).hexdigest()])
    with ZipFile(archive) as z:
        if z.namelist()!=files or any(z.read(n)!=(folder/n).read_bytes() for n in files):
            raise ValueError("ZIP verification failed")
    print(hashlib.sha256(archive.read_bytes()).hexdigest(),archive.name)
    return rows

if __name__=="__main__":
    out=Path(sys.argv[1])
    from xml.etree import ElementTree
    version=ElementTree.parse(Path(__file__).resolve().parents[1]/"Directory.Build.props").findtext(".//Version")
    rows=pack(out/"portable",out/f"BandForecast-{version}-win-x64.zip")
    with (out/"Windows-files.csv").open("x",encoding="utf8",newline="") as f:
        csv.writer(f).writerows([["Path","Bytes","SHA256"],*rows])
