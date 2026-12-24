"""Makes the two faces that travel inside Pouch out of the official Inter, https://github.com/rsms/inter/releases/tag/v4.1 (folder extras/ttf).

    python subset.py <folder with Inter-Regular.ttf and Inter-Medium.ttf>

Only the letters that file names and the few words of Pouch need are kept: Latin, Greek and Cyrillic, with their signs. Every glyph keeps its number, and the
ones left out are empty: so the tables that set the distance between two letters stay as their authors made them, but for the pairs with a letter that is not there. The choices of style (GSUB) are left out.
"""
import struct, sys, os

RANGES = [(0x20, 0x7E), (0xA0, 0x17F), (0x192, 0x192), (0x1A0, 0x1A1), (0x1AF, 0x1B0), (0x1CD, 0x1DC), (0x1E6, 0x1E7), (0x1FA, 0x1FF), (0x218, 0x21B), (0x259, 0x259), (0x2C6, 0x2DD), (0x300, 0x36F),
          (0x370, 0x3FF), (0x400, 0x45F), (0x490, 0x493), (0x49A, 0x49B), (0x4A2, 0x4A3), (0x4AE, 0x4B1), (0x4BA, 0x4BB), (0x4D8, 0x4D9), (0x4E8, 0x4E9), (0x1E80, 0x1E85), (0x1E9E, 0x1E9E), (0x1EA0, 0x1EF9),
          (0x2000, 0x2027), (0x202F, 0x203A), (0x2044, 0x2044), (0x205F, 0x2060), (0x2070, 0x2079), (0x2080, 0x2089), (0x20A9, 0x20AC), (0x20B4, 0x20BF), (0x2116, 0x2116), (0x2122, 0x2122),
          (0x2190, 0x2199), (0x2212, 0x2212), (0x221E, 0x221E), (0x2248, 0x2248), (0x2260, 0x2265), (0x25A0, 0x25FF), (0x2713, 0x2717)]
KEEP = ['GDEF', 'GPOS', 'OS/2', 'cmap', 'cvt ', 'fpgm', 'gasp', 'glyf', 'head', 'hhea', 'hmtx', 'loca', 'maxp', 'name', 'post', 'prep']

def u16(b, o): return struct.unpack_from('>H', b, o)[0]
def u32(b, o): return struct.unpack_from('>I', b, o)[0]

def tables(d): return {d[12 + 16 * i:16 + 16 * i].decode(): d[u32(d, 20 + 16 * i):u32(d, 20 + 16 * i) + u32(d, 24 + 16 * i)] for i in range(u16(d, 4))}

def characters(cmap):
    """Character to glyph, from the widest map of the font (format 12)."""
    for i in range(u16(cmap, 2)):
        o = u32(cmap, 8 + 8 * i)
        if u16(cmap, o) == 12:
            out = {}
            for g in range(u32(cmap, o + 12)):
                a, b, first = struct.unpack_from('>III', cmap, o + 16 + 12 * g)
                for c in range(a, b + 1): out[c] = first + c - a
            return out
    raise SystemExit('no map of format 12')

def parts(glyph):
    """The glyphs that a composed one is made of."""
    if len(glyph) < 10 or struct.unpack_from('>h', glyph, 0)[0] >= 0: return
    o = 10
    while True:
        flags, g = struct.unpack_from('>HH', glyph, o); yield g
        o += 4 + (4 if flags & 1 else 2) + (2 if flags & 8 else 4 if flags & 0x40 else 8 if flags & 0x80 else 0)
        if not flags & 0x20: return

def make_cmap(chars):
    """A map of format 4: one segment for each run where character and glyph go up together."""
    runs = []
    for c in sorted(chars):
        if runs and c == runs[-1][1] + 1 and chars[c] - c == runs[-1][2]: runs[-1][1] = c
        else: runs.append([c, c, chars[c] - c])
    runs.append([0xFFFF, 0xFFFF, 1]); n = len(runs); p = 1
    while p * 2 <= n: p *= 2
    pack = lambda f, v: struct.pack('>%d%s' % (n, f), *v)
    body = struct.pack('>HHHH', 2 * n, 2 * p, p.bit_length() - 1, 2 * (n - p)) + pack('H', [r[1] for r in runs]) + b'\0\0' + pack('H', [r[0] for r in runs]) + pack('H', [r[2] & 0xFFFF for r in runs]) + pack('H', [0] * n)
    return struct.pack('>HH', 0, 2) + struct.pack('>HHI', 0, 3, 20) + struct.pack('>HHI', 3, 1, 20) + struct.pack('>HHH', 4, 6 + len(body), 0) + body

def covered(g, o):
    """The glyphs of a coverage table, in order."""
    n = u16(g, o + 2); return [u16(g, o + 4 + 2 * i) for i in range(n)] if u16(g, o) == 1 else [x for i in range(n) for x in range(u16(g, o + 4 + 6 * i), u16(g, o + 6 + 6 * i) + 1)]

def fewer_pairs(g, keep):
    """The last table of GPOS lists distances pair by pair. The pairs with a glyph that was left out go, the others stay as they are."""
    ends = []
    for i in range(u16(g, u16(g, 8))):
        look = u16(g, 8) + u16(g, u16(g, 8) + 2 + 2 * i)
        for k in range(u16(g, look + 4)): at = look + u16(g, look + 6 + 2 * k); kind = u16(g, look); ends.append((at + u32(g, at + 4), u16(g, at + 2)) if kind == 9 else (at, kind))
    o, kind = max(ends); assert kind == 2 and u16(g, o) == 1 and u16(g, o + 6) == 0
    size = 2 + 2 * bin(u16(g, o + 4)).count('1'); sets = []
    for first, k in zip(covered(g, o + u16(g, o + 2)), range(u16(g, o + 8))):
        a = o + u16(g, o + 10 + 2 * k); pairs = [g[a + 2 + size * i:a + 2 + size * (i + 1)] for i in range(u16(g, a))]; pairs = [x for x in pairs if u16(x, 0) in keep]
        if first in keep and pairs: sets.append((first, struct.pack('>H', len(pairs)) + b''.join(pairs)))
    head = 10 + 2 * len(sets); cover = struct.pack('>HH%dH' % len(sets), 1, len(sets), *[f for f, _ in sets]); body, where = cover, {}
    for _, one in sets:
        if one not in where: where[one] = head + len(body); body += one
    return g[:o] + struct.pack('>HHHHH', 1, head, u16(g, o + 4), 0, len(sets)) + struct.pack('>%dH' % len(sets), *[where[one] for _, one in sets]) + body

def total(b): b += b'\0' * (-len(b) % 4); return sum(struct.unpack('>%dI' % (len(b) // 4), b)) & 0xFFFFFFFF

def subset(data):
    t = tables(data); chars = {c: g for c, g in characters(t['cmap']).items() if g and any(a <= c <= b for a, b in RANGES)}
    count = u16(t['maxp'], 4); at = [u32(t['loca'], 4 * i) for i in range(count + 1)] if u16(t['head'], 50) else [2 * u16(t['loca'], 2 * i) for i in range(count + 1)]
    glyph = lambda g: t['glyf'][at[g]:at[g + 1]]
    keep, todo = {0}, set(chars.values()) | {0}
    while todo: keep |= todo; todo = {p for g in todo for p in parts(glyph(g))} - keep
    glyf, loca = b'', [0]
    for g in range(count):
        if g in keep: one = glyph(g); glyf += one + b'\0' * (-len(one) % 2)
        loca.append(len(glyf))
    assert len(glyf) < 0x20000
    t['glyf'] = glyf; t['loca'] = struct.pack('>%dH' % len(loca), *[x // 2 for x in loca]); t['cmap'] = make_cmap(chars)
    t['post'] = struct.pack('>I', 0x30000) + t['post'][4:32]; head = bytearray(t['head']); struct.pack_into('>I', head, 8, 0); struct.pack_into('>H', head, 50, 0); t['head'] = bytes(head)
    os2 = bytearray(t['OS/2']); struct.pack_into('>HH', os2, 64, min(chars), max(chars)); t['OS/2'] = bytes(os2)
    t['GPOS'] = fewer_pairs(t['GPOS'], keep); names = [n for n in KEEP if n in t]; p = 1
    while p * 2 <= len(names): p *= 2
    out = struct.pack('>IHHHH', 0x10000, len(names), 16 * p, p.bit_length() - 1, 16 * (len(names) - p)); where = 12 + 16 * len(names); body = b''
    for n in names: b = t[n]; out += struct.pack('>4sIII', n.encode(), total(b), where + len(body), len(b)); body += b + b'\0' * (-len(b) % 4)
    font = bytearray(out + body); o = next(u32(font, 20 + 16 * i) for i in range(len(names)) if font[12 + 16 * i:16 + 16 * i] == b'head'); struct.pack_into('>I', font, o + 8, (0xB1B0AFBA - total(bytes(font))) & 0xFFFFFFFF)
    return bytes(font), len(chars), len(keep)

if __name__ == '__main__':
    here = os.path.dirname(os.path.abspath(__file__))
    for name in ('Inter-Regular.ttf', 'Inter-Medium.ttf'):
        data = open(os.path.join(sys.argv[1], name), 'rb').read(); font, chars, glyphs = subset(data); open(os.path.join(here, name), 'wb').write(font); print(name, len(data), 'to', len(font), 'bytes,', chars, 'characters,', glyphs, 'glyphs')
