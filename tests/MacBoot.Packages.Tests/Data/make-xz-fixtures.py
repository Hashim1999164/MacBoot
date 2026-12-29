"""Creates the .xz files in Data/xz and Data/xz/expected.txt. All contents are generated here; nothing is Apple's.

Run it from this folder with "python3 make-xz-fixtures.py". The compressed files come from liblzma, the reference
implementation, so the tests compare MacBoot's decoder with it.
"""
import hashlib, lzma, random, struct, zlib

rng = random.Random(2026)
words = [bytes(rng.choices(b"abcdefghijklmnopqrstuvwxyz", k=rng.randint(2, 9))) for _ in range(400)]
text = b" ".join(rng.choices(words, k=60_000))
noise = rng.randbytes(150_000)
table = b"".join(struct.pack("<IHHd", i * 12, i % 97, 7, i / 3) for i in range(20_000))
far = noise[:70_000] + text[:200_000] + noise[:70_000]
samples = {"one-byte": b"x", "text": text, "noise": noise, "table": table, "far-matches": far,
           "zeros": bytes(5_000_000), "mixed": text[:90_000] + noise[:90_000] + bytes(90_000) + table[:90_000] + text[90_000:180_000]}

def xz(data, check=lzma.CHECK_CRC32, **options):
    return lzma.compress(data, format=lzma.FORMAT_XZ, check=check, filters=[{"id": lzma.FILTER_LZMA2, "preset": 6, **options}])

files = {name: (data, xz(data)) for name, data in samples.items()}
for lc, lp, pb in [(0, 0, 0), (3, 0, 0), (4, 0, 2), (0, 4, 4), (1, 3, 1), (2, 2, 3)]:
    files[f"table-lc{lc}lp{lp}pb{pb}"] = (table, xz(table, lc=lc, lp=lp, pb=pb))
for name, check in [("none", lzma.CHECK_NONE), ("crc64", lzma.CHECK_CRC64), ("sha256", lzma.CHECK_SHA256)]:
    files[f"mixed-check-{name}"] = (samples["mixed"], xz(samples["mixed"], check))
files["text-small-dictionary"] = (text, xz(text, dict_size=4096))
files["text-fast"] = (text, xz(text, mode=lzma.MODE_FAST, mf=lzma.MF_HC4, nice_len=32))
files["text-extreme"] = (text, lzma.compress(text, preset=9 | lzma.PRESET_EXTREME))

def number(value):
    out = b""
    while value >= 0x80: out += bytes([value & 0x7F | 0x80]); value >>= 7
    return out + bytes([value])

def join(parts, check=lzma.CHECK_CRC32, sizes=True):
    """One stream with several blocks. liblzma's Python module can only make one block, so the pieces are rearranged."""
    body, index = b"", number(len(parts))
    for part in parts:
        stream = xz(part, check); footer = stream[-12:]; index_size = (struct.unpack("<I", footer[4:8])[0] + 1) * 4
        block = stream[12:-12 - index_size]; head = (block[0] + 1) * 4; tail = 4; data = block[head:-tail]
        packed = len(data)
        while True:  # drop the padding after the compressed data
            if data[packed - 1] == 0 and len(data) - packed < 3 and lzma2_length(data) < packed: packed -= 1
            else: break
        header = bytes([0, 0xC0 if sizes else 0]) + (number(packed) + number(len(part)) if sizes else b"") + block[2:head - 4].rstrip(b"\0")
        header += bytes(-(len(header) + 4) % 4); header = bytes([(len(header) + 4) // 4 - 1]) + header[1:]
        header += struct.pack("<I", zlib.crc32(header)); body += header + data + block[-tail:]
        index += number(len(header) + packed + tail) + number(len(part))
    index = b"\0" + index; index += bytes(-len(index) % 4); index += struct.pack("<I", zlib.crc32(index))
    back = struct.pack("<I", len(index) // 4 - 1) + bytes([0, check])
    return stream[:12] + body + index + struct.pack("<I", zlib.crc32(back)) + back + b"YZ"

def lzma2_length(data):
    """Walks the LZMA2 chunks to find where they end."""
    p = 0
    while data[p]:
        c = data[p]
        p += 3 + (data[p + 1] << 8) + data[p + 2] + 1 if c < 0x80 else (6 if c >= 0xC0 else 5) + (data[p + 3] << 8) + data[p + 4] + 1
    return p + 1

parts = [samples["text"][:100_001], samples["noise"][:50_000], samples["table"][:77_777]]
files["three-blocks"] = (b"".join(parts), join(parts))
assert lzma.decompress(files["three-blocks"][1]) == files["three-blocks"][0]

with open("xz/expected.txt", "w") as expected:
    for name, (data, packed) in sorted(files.items()):
        open(f"xz/{name}.xz", "wb").write(packed)
        expected.write(f"{name} {len(data)} {hashlib.sha256(data).hexdigest()}\n")
print(len(files), "files,", sum(len(packed) for _, packed in files.values()), "bytes")
