import struct
import zlib
from pathlib import Path

SIZE = 256
BG = (11, 18, 32, 255)
TEAL = (15, 163, 163, 255)
TEAL_DARK = (13, 120, 120, 255)
WHITE = (245, 250, 252, 255)
TRANSPARENT = (0, 0, 0, 0)

def inside_round_rect(x, y, r):
    if x < r and y < r:
        return (x - r) ** 2 + (y - r) ** 2 <= r * r
    if x > SIZE - 1 - r and y < r:
        return (x - (SIZE - 1 - r)) ** 2 + (y - r) ** 2 <= r * r
    if x < r and y > SIZE - 1 - r:
        return (x - r) ** 2 + (y - (SIZE - 1 - r)) ** 2 <= r * r
    if x > SIZE - 1 - r and y > SIZE - 1 - r:
        return (x - (SIZE - 1 - r)) ** 2 + (y - (SIZE - 1 - r)) ** 2 <= r * r
    return True

def point_in_poly(x, y, poly):
    inside = False
    j = len(poly) - 1
    for i in range(len(poly)):
        xi, yi = poly[i]
        xj, yj = poly[j]
        if ((yi > y) != (yj > y)) and (x < (xj - xi) * (y - yi) / (yj - yi) + xi):
            inside = not inside
        j = i
    return inside

shield = [(128, 26), (208, 66), (208, 142), (128, 232), (48, 142), (48, 66)]
v = [(88, 92), (112, 92), (128, 140), (144, 92), (168, 92), (140, 172), (116, 172)]

rows = []
for y in range(SIZE):
    row = bytearray()
    row.append(0)
    for x in range(SIZE):
        if not inside_round_rect(x, y, 44):
            row.extend(TRANSPARENT)
            continue
        color = BG
        if point_in_poly(x, y, shield):
            color = TEAL if y < 150 else TEAL_DARK
        if point_in_poly(x, y, v):
            color = WHITE
        row.extend(color)
    rows.append(bytes(row))

raw = b''.join(rows)

def chunk(tag, data):
    return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data) & 0xffffffff)

png = b'\x89PNG\r\n\x1a\n'
png += chunk(b'IHDR', struct.pack('>IIBBBBB', SIZE, SIZE, 8, 6, 0, 0, 0))
png += chunk(b'IDAT', zlib.compress(raw, 9))
png += chunk(b'IEND', b'')

out = Path(__file__).resolve().parent.parent / 'pc' / 'src' / 'VelarBrowser' / 'Assets'
out.mkdir(parents=True, exist_ok=True)
(out / 'velar.png').write_bytes(png)

ico = struct.pack('<HHH', 0, 1, 1)
ico += struct.pack('<BBBBHHII', 0, 0, 0, 0, 1, 32, len(png), 22)
ico += png
(out / 'velar.ico').write_bytes(ico)
print('icon written to', out)
