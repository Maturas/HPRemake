"""Bink movie headers for HP3/Movies/*.bik (and any .bik passed).

Usage: python -I tools/hp3/movies.py <HP3 root> <out.tsv>
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sounds import bink_header  # noqa: E402


def main(argv):
    root, out = argv[1], argv[2]
    d = os.path.join(root, "Movies")
    with open(out, "w", encoding="utf-8") as f:
        f.write("file\tbytes\tsig\twidth\theight\tframes\tfps\tduration_s\tvideo_flags\taudio_tracks\taudio\n")
        for fn in sorted(os.listdir(d)):
            b = open(os.path.join(d, fn), "rb").read(4096)
            h = bink_header(b)
            if not h:
                f.write(f"{fn}\t{os.path.getsize(os.path.join(d, fn))}\tnot bink\n")
                continue
            au = ";".join(f"{t['rate']}Hz {'stereo' if t['stereo'] else 'mono'} "
                          f"{'DCT' if t['dct'] else 'RDFT'} flags={t['flags']:#x}" for t in h["tracks"])
            f.write(f"{fn}\t{os.path.getsize(os.path.join(d, fn))}\t{h['sig']}\t{h['width']}\t{h['height']}\t"
                    f"{h['frames']}\t{h['fps']}\t{h['duration']:.2f}\t{h['video_flags']:#x}\t{h['audio_tracks']}\t{au}\n")
    print(open(out).read())


if __name__ == "__main__":
    main(sys.argv)
