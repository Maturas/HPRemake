"""Text tables of HP1/HP2 PS1.

  python -I text.py <game dir: work/hpN_ps1>

1. <LANGUAGE>.BIN (POTTER.DAT): front-end / system strings. HP1: sequence of { u32 byte_len; u16 chars[] (NUL
   terminated) }. HP2: the same sequence preceded by one u32 (= file size - 4).
2. 'XSPL' chunk of each level WAD (loader EURO1.GAM!0x000195C8): u32 nlang-1; u32 nstrings; u32 ?;
   u32 offsets[nstrings][nlang] (low bit masked off), relative to the end of the offset table; strings are
   NUL-terminated u16.
Character codes are font glyph indices: ASCII except 0x60..0x79 which are the lower-case letters 'a'..'z'
shifted down by one (observed on the English tables); codes >= 0x7B are accented / special glyphs
(**uncertain** mapping, written as <XX>).
Writes work/<game>/text/*.txt (never committed) and prints counts only.
"""
import glob
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import wad


def glyphs(codes):
    out = []
    for c in codes:
        if 0x60 <= c <= 0x79:
            out.append(chr(c + 1))
        elif 0x20 <= c < 0x60:
            out.append(chr(c))
        else:
            out.append('<%X>' % c)
    return ''.join(out)


def u16z(d, p):
    out = []
    while p + 2 <= len(d):
        c = struct.unpack_from('<H', d, p)[0]
        if c == 0:
            break
        out.append(c)
        p += 2
    return out


def lang_bin(path, hp2):
    d = open(path, 'rb').read()
    o = 4 if hp2 else 0
    strs = []
    while o + 4 <= len(d):
        n = struct.unpack_from('<I', d, o)[0]
        o += 4
        strs.append(glyphs(struct.unpack_from('<%dH' % (n // 2), d, o)[:-1] if n else ()))
        o += n
    return strs, o == len(d)


def xspl(d, off, size):
    nlang = struct.unpack_from('<I', d, off)[0] + 1
    nstr = struct.unpack_from('<I', d, off + 4)[0]
    tbl = off + 12
    base = tbl + nlang * nstr * 4
    out = []
    for s in range(nstr):
        row = []
        for l in range(nlang):
            o = struct.unpack_from('<I', d, tbl + (s * nlang + l) * 4)[0] & ~1
            row.append(glyphs(u16z(d, base + o)))
        out.append(row)
    return nlang, out


def main():
    game = sys.argv[1]
    hp2 = 'hp2' in os.path.basename(os.path.normpath(game))
    out = os.path.join(game, 'text')
    os.makedirs(out, exist_ok=True)
    for f in sorted(glob.glob(os.path.join(game, 'dat', '*.BIN'))):
        strs, ok = lang_bin(f, hp2)
        open(os.path.join(out, os.path.basename(f)[:-4] + '.txt'), 'w', encoding='utf-8').write('\n'.join(strs))
        print('%-14s %4d strings, parsed to EOF: %s' % (os.path.basename(f), len(strs), ok))
    tot = 0
    uniq = set()
    langs = set()
    nw = 0
    for f in sorted(glob.glob(os.path.join(game, 'dat', 'T*.WAD'))):
        d = open(f, 'rb').read()
        ch = wad.chunks(d)
        o, sz = ch['XSPL']
        if sz <= 12:
            continue
        nlang, rows = xspl(d, o, sz)
        langs.add(nlang)
        nw += 1
        tot += len(rows)
        uniq.update(r[0] for r in rows)
        with open(os.path.join(out, os.path.basename(f)[:-4] + '.txt'), 'w', encoding='utf-8') as fo:
            for i, r in enumerate(rows):
                fo.write('%d\t%s\n' % (i, '\t'.join(r)))
    print('level text: %d WADs with XSPL strings, %d string ids in total, %d distinct (language 0), languages per WAD %s'
          % (nw, tot, len(uniq), sorted(langs)))


if __name__ == '__main__':
    main()
