"""Build offline Maidenhead hints with Python 3.11+ (standard library only).

Run from the project root. Input: Natural Earth 5.1.1 Admin 0 countries,
with and without boundary lakes. Public domain. See Notices/NaturalEarth.txt.
"""
import gzip
import hashlib
import math
from pathlib import Path
import struct
import zipfile

HASHES = {
    "countries": "ce1ac7036499a0edd641fbc093cd209a98f96a49d2eca8480aaacad35138a7f6",
    "countries_lakes": "3f1596b05b4a19bd97f3a54731497cffbb4dbed4cda494084e73dd6dd3d37264",
}
N = 180 * 24
land = bytearray(N*N)
edges = bytearray(N*N)


def boundaries(layer):
    name = "ne_10m_admin_0_" + layer
    path = Path(".tools", name + ".zip")
    if hashlib.sha256(path.read_bytes()).hexdigest() != HASHES[layer]:
        raise ValueError("Unexpected archive " + name)
    with zipfile.ZipFile(path) as archive:
        db = archive.read(name + ".dbf")
        shp = archive.read(name + ".shp")
    count, header, size = struct.unpack_from("<IHH", db, 4)
    start = 1
    for field in range(32, header-1, 32):
        if db[field:field+11].rstrip(b"\0") == b"ADM0_A3":
            break
        start += db[field+16]
    else:
        raise ValueError("Missing country codes")
    pos = 100
    for i in range(count):
        offset = header + i*size + start
        bit = {b"CAN": 1, b"USA": 2, b"PRI": 2, b"VIR": 2}.get(db[offset:offset+3])
        number, length = struct.unpack_from(">II", shp, pos)
        record = memoryview(shp)[pos+8:pos+8+2*length]
        pos += 8 + 2*length
        if not bit:
            continue
        assert number == i+1 and struct.unpack_from("<I", record)[0] == 5
        parts, points = struct.unpack_from("<II", record, 36)
        index = list(struct.unpack_from(f"<{parts}I", record, 44)) + [points]
        coords = [((x+180)*12, (y+90)*24)
                  for x, y in struct.iter_unpack("<dd", record[44+4*parts:44+4*parts+16*points])]
        for a, b in zip(index, index[1:]):
            yield bit, coords[a:b]


def span(lo, hi):
    return range(max(0, math.floor(lo)), min(N, math.floor(hi)+1))


def paint(bit, ring, fill):
    # Crossing parity handles holes and islands. Mark every edge independently
    # so a lake, island or sliver entirely inside one rectangle cannot be missed.
    rows = {}
    for (x, y), (u, v) in zip(ring, ring[1:]):
        if v < y:
            x, y, u, v = u, v, x, y
        slope = (u-x)/(v-y) if v != y else 0
        if fill:
            for j in range(math.ceil(y-.5), math.ceil(v-.5)):
                rows.setdefault(j, []).append(x+(j+.5-y)*slope)
        # Reject cells within 0.01 degrees of a mapped edge, including touches.
        for j in span(y-.24, v+.24):
            a = x + (max(y, j-.24)-y)*slope
            b = x + (min(v, j+1.24)-y)*slope if v != y else u
            for i in span(min(a,b)-.12, max(a,b)+.12):
                edges[j*N+i] |= bit
    for j, crossings in rows.items():
        crossings.sort()
        assert len(crossings)%2 == 0
        for a,b in zip(crossings[::2], crossings[1::2]):
            for i in range(math.ceil(a-.5), math.ceil(b-.5)):
                land[j*N+i] ^= bit


for layer in HASHES:
    for bit, ring in boundaries(layer):
        paint(bit, ring, layer.endswith("_lakes"))
assert 1 in land and 2 in land
# Codes 0 unknown, 1 Canada, 2 US, 3 border, 4 coast/uncertain.
out = bytearray(b"BF01")
for y in range(0, N, 24):
    for x in range(0, N, 24):
        block = bytearray()
        flags = 0
        for j in range(y*N+x, (y+24)*N+x, N):
            for k in range(j, j+24):
                seen = edges[k] | land[k]
                flags |= seen
                block.append(3 if seen==3 else 4 if edges[k] else land[k])
        if block.count(block[0]) == 576:
            out.append(block[0])
        else:
            out.append(0x80 | (3 if flags==3 else 4))
            out.extend(block)
with Path("Core/GridHints.bin.gz").open("wb") as dest:
    with gzip.GzipFile(fileobj=dest, filename="", mode="wb", mtime=0) as stream:
        stream.write(out)
print(len(out), hashlib.sha256(out).hexdigest())
