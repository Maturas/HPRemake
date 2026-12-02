"""gsmem.py - minimal PS2 GS local-memory model for un-swizzling textures that were uploaded as PSMCT32
rectangles and are sampled as PSMT8 / PSMT4 (the usual PS2 "swizzled" texture trick).

Layout facts (GS User's Manual, page/block/column organisation):
  PSMCT32 page 64x32 px, 32 blocks of 8x8, block = 4 columns of 8x2 px (16 words each)
  PSMT8   page 128x64 px, 32 blocks of 16x16, block = 4 columns of 16x4 px (64 bytes each)
  PSMT4   page 128x128 px, 32 blocks of 32x16, block = 4 columns of 32x4 px (128 nibbles each)
All pages are 8 KiB; pages are laid out row-major, (buffer width / page width) pages per row.

API: ct32_to_index(data, up_w, up_h, dbw, psm, w, h, tbw) -> np.uint8 array (h, w) of palette indices.
"""
import numpy as np

BT32 = np.array([[0, 1, 4, 5, 16, 17, 20, 21], [2, 3, 6, 7, 18, 19, 22, 23],
                 [8, 9, 12, 13, 24, 25, 28, 29], [10, 11, 14, 15, 26, 27, 30, 31]])
BT4 = np.array([[0, 2, 8, 10], [1, 3, 9, 11], [4, 6, 12, 14], [5, 7, 13, 15],
                [16, 18, 24, 26], [17, 19, 25, 27], [20, 22, 28, 30], [21, 23, 29, 31]])
# word index inside an 8x8 PSMCT32 block
CT32 = np.array([[(y >> 1) * 16 + (x >> 1) * 4 + (y & 1) * 2 + (x & 1) for x in range(8)] for y in range(8)])

_C8_EVEN = np.array([[0, 4, 16, 20, 32, 36, 48, 52, 2, 6, 18, 22, 34, 38, 50, 54],
                     [8, 12, 24, 28, 40, 44, 56, 60, 10, 14, 26, 30, 42, 46, 58, 62],
                     [33, 37, 49, 53, 1, 5, 17, 21, 35, 39, 51, 55, 3, 7, 19, 23],
                     [41, 45, 57, 61, 9, 13, 25, 29, 43, 47, 59, 63, 11, 15, 27, 31]])
_C4_EVEN = np.array([
    [0, 8, 32, 40, 64, 72, 96, 104, 2, 10, 34, 42, 66, 74, 98, 106, 4, 12, 36, 44, 68, 76, 100, 108, 6, 14, 38, 46, 70, 78, 102, 110],
    [16, 24, 48, 56, 80, 88, 112, 120, 18, 26, 50, 58, 82, 90, 114, 122, 20, 28, 52, 60, 84, 92, 116, 124, 22, 30, 54, 62, 86, 94, 118, 126],
    [65, 73, 97, 105, 1, 9, 33, 41, 67, 75, 99, 107, 3, 11, 35, 43, 69, 77, 101, 109, 5, 13, 37, 45, 71, 79, 103, 111, 7, 15, 39, 47],
    [81, 89, 113, 121, 17, 25, 49, 57, 83, 91, 115, 123, 19, 27, 51, 59, 85, 93, 117, 125, 21, 29, 53, 61, 87, 95, 119, 127, 23, 31, 55, 63]])


def _col_table(even, unit):
    """Build the 4-column block table: odd columns swap the row pairs (and the half-unit offset)."""
    odd = np.vstack([even[2:] - 1, even[:2] + 1])
    rows = []
    for c in range(4):
        rows.append((even if c % 2 == 0 else odd) + c * unit)
    return np.vstack(rows)


C8 = _col_table(_C8_EVEN, 64)     # (16,16) byte offset inside a 256-byte block
C4 = _col_table(_C4_EVEN, 128)    # (16,32) nibble offset inside a 512-nibble block


def ct32_write(data, up_w, up_h, dbw, npages):
    """Place a linear PSMCT32 upload (up_w x up_h words, buffer width dbw*64) into GS memory (bytes)."""
    mem = np.zeros(npages * 8192, np.uint8)
    words = np.frombuffer(data, np.uint32, up_w * up_h).reshape(up_h, up_w)
    ys, xs = np.mgrid[0:up_h, 0:up_w]
    page = (ys >> 5) * max(dbw, 1) + (xs >> 6)
    blk = BT32[(ys >> 3) & 3, (xs >> 3) & 7]
    wd = CT32[ys & 7, xs & 7]
    addr = page * 2048 + blk * 64 + wd
    m32 = mem.view(np.uint32)
    m32[addr.ravel()] = words.ravel()
    return mem


def read_index(mem, psm, w, h, tbw):
    ys, xs = np.mgrid[0:h, 0:w]
    ppr = max(tbw // 2, 1)                      # PSMT8/PSMT4 pages are 128 px wide
    if psm == 0x13:
        page = (ys >> 6) * ppr + (xs >> 7)
        blk = BT32[(ys >> 4) & 3, (xs >> 4) & 7]
        b = page * 8192 + blk * 256 + C8[ys & 15, xs & 15]
        return mem[b]
    if psm == 0x14:
        page = (ys >> 7) * ppr + (xs >> 7)
        blk = BT4[(ys >> 4) & 7, (xs >> 5) & 3]
        n = page * 16384 + blk * 512 + C4[ys & 15, xs & 31]
        v = mem[n >> 1]
        return np.where(n & 1, v >> 4, v & 15).astype(np.uint8)
    raise ValueError('psm %#x' % psm)


def ct32_to_index(data, up_w, up_h, dbw, psm, w, h, tbw):
    rows_px = 64 if psm == 0x13 else 128
    ppr = max(tbw // 2, 1)
    npages = max(((h + rows_px - 1) // rows_px) * ppr, ((up_h + 31) // 32) * max(dbw, 1)) + 1
    return read_index(ct32_write(data, up_w, up_h, dbw, npages), psm, w, h, tbw)
