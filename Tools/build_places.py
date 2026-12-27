"""Build the offline town list with Python 3 from GeoNames dump files in .tools."""
import gzip
import hashlib
import io
from decimal import Decimal
from pathlib import Path
from zipfile import ZipFile

root = Path(__file__).resolve().parents[1]
source = root / ".tools"


def lookup(filename, column):
    with (source / filename).open(encoding="utf8") as rows:
        return {fields[0]: fields[column] for row in rows if not row.startswith("#")
                and (fields := row.rstrip("\n").split("\t")) and len(fields) > column}


def grid(lat, lon):
    # Floor after shifting the origin to the southwest corner of the world.
    x = min(179, int((Decimal(lon) + 180) / 2))
    y = min(179, int(Decimal(lat) + 90))
    return f"{chr(65+x//10)}{chr(65+y//10)}{x%10}{y%10}"


countries = lookup("countryInfo.txt", 4)
regions = lookup("admin1CodesASCII.txt", 1)
places = {}
used = set()
with ZipFile(source / "cities500.zip") as archive, archive.open("cities500.txt") as data:
    print(archive.getinfo("cities500.txt").date_time)
    for line in io.TextIOWrapper(data, encoding="utf8"):
        fields = line.split("\t")
        name, ascii_name, _, lat, lon, _, _, country, _, region = fields[1:11]
        area = regions.get(country + "." + region, "")
        label = ", ".join(filter(None, (area, countries.get(country, country))))
        used.add(country)
        key = (name, ascii_name if ascii_name != name else "", label, grid(lat, lon), country, fields[17])
        places[key] = max(places.get(key, 0), int(fields[14] or 0))

with (root / "Core" / "Countries.tsv").open("w", encoding="utf8", newline="\n") as out:
    for code in sorted(used):
        if code in countries:
            out.write(f"{code}\t{countries[code]}\n")
output = root / "Core" / "Places.tsv.gz"
with gzip.GzipFile(str(output), "wb", mtime=0) as out:
    for key in sorted(places, key=lambda k: (-places[k], k)):
        out.write(("\t".join(key) + "\n").encode("utf8"))
print(len(places), output.stat().st_size)
for file in ("cities500.zip", "countryInfo.txt", "admin1CodesASCII.txt"):
    print(file, hashlib.sha256((source / file).read_bytes()).hexdigest())
