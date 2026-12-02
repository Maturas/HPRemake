"""refpack.py - EA RefPack / QFS LZ decoder.

decode(src, pos, end, out)  headerless stream (HP1 PS2 HOG blocks)
unpack(data)                stream with header: u16 BE flags|0xFB (0x10FB: 3-byte BE unpacked size;
                            bit 0x0100 = extra compressed-size field first; bit 0x8000 = 4-byte sizes).
                            Returns data unchanged if the header is not RefPack (HP2 PS2 BIG entries are
                            a mix of packed and raw files).
is_packed(data)
"""


def refpack(src, pos, end, out):
    """Decode one headerless RefPack stream src[pos:end] appending to bytearray out."""
    while pos < end:
        c0 = src[pos]
        if c0 < 0x80:
            c1 = src[pos + 1]; pos += 2
            lit = c0 & 3; ln = ((c0 & 0x1c) >> 2) + 3; off = ((c0 & 0x60) << 3) + c1 + 1
        elif c0 < 0xc0:
            c1, c2 = src[pos + 1], src[pos + 2]; pos += 3
            lit = c1 >> 6; ln = (c0 & 0x3f) + 4; off = ((c1 & 0x3f) << 8) + c2 + 1
        elif c0 < 0xe0:
            c1, c2, c3 = src[pos + 1], src[pos + 2], src[pos + 3]; pos += 4
            lit = c0 & 3; ln = ((c0 & 0x0c) << 6) + c3 + 5; off = ((c0 & 0x10) << 12) + (c1 << 8) + c2 + 1
        elif c0 < 0xfc:
            n = ((c0 & 0x1f) << 2) + 4; pos += 1
            out += src[pos:pos + n]; pos += n
            continue
        else:
            n = c0 & 3; pos += 1
            out += src[pos:pos + n]; pos += n
            break
        if lit:
            out += src[pos:pos + lit]; pos += lit
        start = len(out) - off
        if start < 0: raise ValueError('bad back reference')
        if off >= ln:
            out += out[start:start + ln]
        else:
            for i in range(ln): out.append(out[start + i])
    return pos



def is_packed(d):
    return len(d) > 5 and d[1] == 0xfb and (d[0] & 0x3e) == 0x10


def unpack(d):
    if not is_packed(d): return d
    fl = d[0]; pos = 2; n = 4 if fl & 0x80 else 3
    if fl & 0x01: pos += n
    usize = int.from_bytes(d[pos:pos + n], 'big'); pos += n
    out = bytearray()
    refpack(d, pos, len(d), out)
    if len(out) != usize: raise ValueError('refpack size mismatch %d != %d' % (len(out), usize))
    return bytes(out)

decode = refpack
