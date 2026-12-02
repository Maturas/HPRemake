"""Reference renderer for the M1 lighting comparison (local research tool).

Renders the BSP of a map from a viewpoint with our rebuilt lightmaps only (white texture x lightmap, the value the
original shows with -whitetex), and compares it with a capture of the original engine made by
reflauncher -view=... -whitetex -noactors (sidecar <shot>.txt holds the view, FovAngle and client size).

Inputs (written by `HP.Convert lighting`): work/convert/hp1/lighting/<map>_geom.bin (polygons with atlas UVs) and
<map>_page<N>.png (atlas pages, value = 2*L7).

Display model of HP1's D3D device (D3DDrv.dll!0x92c0 SetBlending: the lightmap pass of PF_Modulated uses
SRCBLEND=DESTCOLOR, DESTBLEND=SRCCOLOR, i.e. 2*src*dst; multitexture stage 1 uses D3DTOP_MODULATE2X): the lightmap
texel (7-bit L7, uploaded as ~2*L7) modulates the texture at 2x, so a white texture shows min(255, 4*L7) =
min(255, 2 * atlas byte). The gamma ramp (D3DDrv.dll!0x2e00, exponent 1/(2.5*Brightness)) is identity at the
default WinDrv Brightness 0.4.

usage: python -I lightview.py <shot.png> [--out <dir>]
prints per-shot agreement and writes <name>_ours.png, <name>_diff.png next to the shot (or in --out).
"""
import struct, sys, os, math
import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))
LIGHTING = os.path.join(ROOT, 'work', 'convert', 'hp1', 'lighting')

# PolyFlags (Engine PolyFlags; see src/Lib/Unreal.Formats/Levels/PolyFlags.cs)
PF_Invisible, PF_Masked, PF_Translucent, PF_Modulated, PF_FakeBackdrop = 0x1, 0x2, 0x4, 0x40, 0x80
PF_Unlit, PF_Portal = 0x400000, 0x4000000
IGNORE = PF_Masked | PF_Translucent | PF_Modulated | PF_FakeBackdrop | PF_Portal | PF_Invisible


def read_geom(path):
    data = open(path, 'rb').read()
    assert data[:4] == b'LGEO'
    page_size, n = struct.unpack_from('<ii', data, 4)
    o = 12
    polys = []
    for _ in range(n):
        surf, page, flags, nv = struct.unpack_from('<iiIi', data, o)
        o += 16
        v = np.frombuffer(data, dtype='<f4', count=nv * 5, offset=o).reshape(nv, 5).astype(np.float64)
        o += nv * 20
        polys.append((surf, page, flags, v))
    return page_size, polys


def read_view(txt):
    d = {}
    for line in open(txt):
        if '=' in line:
            k, v = line.strip().split('=', 1)
            d[k] = v
    x, y, z, p, yw, r = [float(t) for t in d['view'].split(',')]
    w, h = [int(t) for t in d['client'].split('x')]
    return d['map'], (x, y, z), (p, yw, r), float(d['fov']), w, h


def camera_axes(rot):
    """UE1 view axes for a rotator (left-handed, X forward, Y right, Z up): forward, right, up (roll ignored if 0)."""
    p, y, r = [a * math.pi / 32768.0 for a in rot]
    cp, sp, cy, sy, cr, sr = math.cos(p), math.sin(p), math.cos(y), math.sin(y), math.cos(r), math.sin(r)
    fwd = np.array([cp * cy, cp * sy, sp])
    right = np.array([sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp])
    up = np.array([-(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp])
    return fwd, right, up


def clip_near(cam, near=1.0):
    """Sutherland-Hodgman against z >= near; cam rows = (x, y, z, u, v)."""
    out = []
    n = len(cam)
    for i in range(n):
        a, b = cam[i], cam[(i + 1) % n]
        ina, inb = a[2] >= near, b[2] >= near
        if ina:
            out.append(a)
        if ina != inb:
            t = (near - a[2]) / (b[2] - a[2])
            out.append(a + (b - a) * t)
    return np.array(out) if len(out) >= 3 else None


def render(map_name, loc, rot, fov, W, H):
    page_size, polys = read_geom(os.path.join(LIGHTING, map_name + '_geom.bin'))
    pages = {}
    fwd, right, up = camera_axes(rot)
    loc = np.array(loc)
    fx2, fy2 = W * 0.5, H * 0.5
    proj = fx2 / math.tan(fov * math.pi / 360.0)
    zbuf = np.zeros((H, W))            # 1/z, 0 = empty
    img = np.zeros((H, W, 3))
    ign = np.zeros((H, W), dtype=bool)
    sid = np.full((H, W), -1, dtype=np.int64)   # surface index per pixel (for inspection)
    ys, xs = np.mgrid[0:H, 0:W]
    px, py = xs + 0.5, ys + 0.5         # pixel centres
    for surf, page, flags, v in polys:
        rel = v[:, :3] - loc
        cam = np.stack([rel @ right, -(rel @ up), rel @ fwd, v[:, 3], v[:, 4]], axis=1)
        cam = clip_near(cam)
        if cam is None:
            continue
        sx = fx2 + cam[:, 0] * proj / cam[:, 2]
        sy = fy2 + cam[:, 1] * proj / cam[:, 2]
        iz = 1.0 / cam[:, 2]
        if page >= 0 and page not in pages:
            pages[page] = np.asarray(Image.open(os.path.join(LIGHTING, f'{map_name}_page{page}.png')).convert('RGB'), dtype=np.float64)
        for k in range(1, len(cam) - 1):
            tri = [0, k, k + 1]
            x0, x1 = int(max(0, math.floor(sx[tri].min()))), int(min(W, math.ceil(sx[tri].max()) + 1))
            y0, y1 = int(max(0, math.floor(sy[tri].min()))), int(min(H, math.ceil(sy[tri].max()) + 1))
            if x0 >= x1 or y0 >= y1:
                continue
            ax, ay, bx, by, cx, cy = sx[0], sy[0], sx[k], sy[k], sx[k + 1], sy[k + 1]
            den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
            if abs(den) < 1e-12:
                continue
            X, Y = px[y0:y1, x0:x1], py[y0:y1, x0:x1]
            w0 = ((by - cy) * (X - cx) + (cx - bx) * (Y - cy)) / den
            w1 = ((cy - ay) * (X - cx) + (ax - cx) * (Y - cy)) / den
            w2 = 1 - w0 - w1
            inside = (w0 >= -1e-9) & (w1 >= -1e-9) & (w2 >= -1e-9)
            if not inside.any():
                continue
            izp = w0 * iz[0] + w1 * iz[k] + w2 * iz[k + 1]
            zb = zbuf[y0:y1, x0:x1]
            upd = inside & (izp > zb)
            if not upd.any():
                continue
            zb[upd] = izp[upd]
            sid[y0:y1, x0:x1][upd] = surf
            if flags & IGNORE:
                ign[y0:y1, x0:x1][upd] = True
                continue
            ign[y0:y1, x0:x1][upd] = False
            if page < 0 or (flags & PF_Unlit):
                img[y0:y1, x0:x1][upd] = 255.0
                continue
            u = (w0 * cam[0, 3] * iz[0] + w1 * cam[k, 3] * iz[k] + w2 * cam[k + 1, 3] * iz[k + 1]) / izp
            vv = (w0 * cam[0, 4] * iz[0] + w1 * cam[k, 4] * iz[k] + w2 * cam[k + 1, 4] * iz[k + 1]) / izp
            img[y0:y1, x0:x1][upd] = np.minimum(255.0, 2.0 * bilinear(pages[page], u[upd] * page_size - 0.5, vv[upd] * page_size - 0.5))
    valid = (zbuf > 0) & ~ign
    render.surf_ids = sid
    return img, valid


def bilinear(tex, x, y):
    h, w = tex.shape[:2]
    x = np.clip(x, 0, w - 1.001)
    y = np.clip(y, 0, h - 1.001)
    x0, y0 = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = (x - x0)[:, None], (y - y0)[:, None]
    a, b = tex[y0, x0], tex[y0, x0 + 1]
    c, d = tex[y0 + 1, x0], tex[y0 + 1, x0 + 1]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def main():
    shot = sys.argv[1]
    out = sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else os.path.dirname(shot)
    base = os.path.splitext(shot)[0]
    map_name, loc, rot, fov, W, H = read_view(base + '.txt')
    orig = np.asarray(Image.open(shot).convert('RGB'), dtype=np.float64)
    H, W = orig.shape[:2]
    ours, valid = render(map_name, loc, rot, fov, W, H)
    name = os.path.basename(base)
    Image.fromarray(np.clip(ours, 0, 255).astype(np.uint8)).save(os.path.join(out, name + '_ours.png'))
    diff = np.abs(ours - orig)
    dimg = np.clip(diff * 4, 0, 255).astype(np.uint8)
    dimg[~valid] = (0, 0, 64)
    Image.fromarray(dimg).save(os.path.join(out, name + '_diff.png'))
    d = diff[valid]
    n = d.shape[0]
    mean = d.mean() if n else float('nan')
    w4 = (d.max(axis=1) <= 4).mean() * 100 if n else 0
    w8 = (d.max(axis=1) <= 8).mean() * 100 if n else 0
    w16 = (d.max(axis=1) <= 16).mean() * 100 if n else 0
    # Pearson correlation of luminance as a scale-free check.
    lo, lr = orig[valid].mean(axis=1), ours[valid].mean(axis=1)
    corr = np.corrcoef(lo, lr)[0, 1] if n > 2 else float('nan')
    # Same statistics on "flat" pixels (ours constant within +-1 over a 5x5 window): insensitive to sub-pixel
    # differences of the rasterisers at polygon and shadow edges.
    from numpy.lib.stride_tricks import sliding_window_view as swv
    g = ours.mean(axis=2)
    win = swv(g, (5, 5))
    flat = np.zeros_like(valid)
    flat[2:-2, 2:-2] = (win.max(axis=(2, 3)) - win.min(axis=(2, 3))) <= 2
    fm = flat & valid
    df = diff[fm]
    nf = df.shape[0]
    f4 = (df.max(axis=1) <= 4).mean() * 100 if nf else 0
    f8 = (df.max(axis=1) <= 8).mean() * 100 if nf else 0
    ratio = (lo.sum() / lr.sum()) if n and lr.sum() > 0 else float('nan')
    print(f'{name}: {n} compared pixels ({100.0 * n / (W * H):.1f}% of {W}x{H}); mean |diff| {mean:.2f}/255; '
          f'max channel diff <=4: {w4:.1f}%, <=8: {w8:.1f}%, <=16: {w16:.1f}%; luminance corr {corr:.4f}, orig/ours {ratio:.3f}; '
          f'flat areas ({nf} px): mean |diff| {df.mean() if nf else float("nan"):.2f}, <=4: {f4:.1f}%, <=8: {f8:.1f}%')


if __name__ == '__main__':
    main()
