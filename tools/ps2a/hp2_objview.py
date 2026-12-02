"""hp2_objview.py <in.obj> <out.png> [axis=z|x|y] [size] - headless flat-shaded orthographic preview of an OBJ
(painter's algorithm with Pillow), used only to check decoded geometry by eye."""
import sys
import numpy as np
from PIL import Image, ImageDraw
V = []; F = []
for l in open(sys.argv[1]):
    if l.startswith('v '): V.append([float(x) for x in l.split()[1:4]])
    elif l.startswith('f '): F.append([int(x.split('/')[0]) - 1 for x in l.split()[1:4]])
V = np.array(V); F = np.array(F)
ax = sys.argv[3] if len(sys.argv) > 3 else 'z'; S = int(sys.argv[4]) if len(sys.argv) > 4 else 700
if ax == 'z': X, Y, Z = V[:, 0], V[:, 1], V[:, 2]
elif ax == 'x': X, Y, Z = V[:, 2], V[:, 1], V[:, 0]
else: X, Y, Z = V[:, 0], -V[:, 2], V[:, 1]
sc = (S - 20) / max(np.ptp(X), np.ptp(Y)); px = (X - X.min()) * sc + 10; py = S - 10 - (Y - Y.min()) * sc
tri = V[F]; n = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]); ln = np.linalg.norm(n, axis=1); ln[ln == 0] = 1; n = n / ln[:, None]
light = np.abs(n @ np.array([0.3, 0.5, 0.8])); order = np.argsort(Z[F].mean(1))
im = Image.new('RGB', (S, S), (30, 30, 40)); dr = ImageDraw.Draw(im)
for i in order:
    a, b, c = F[i]; g = int(60 + 190 * min(1, light[i]))
    dr.polygon([(px[a], py[a]), (px[b], py[b]), (px[c], py[c])], fill=(g, g, g))
im.save(sys.argv[2]); print('verts', len(V), 'tris', len(F))
