"""Extract every HP1 Music export (Music\\*.umx and Music embedded in System\\*.u).

Usage: python -I tools/hp1/music.py [--decode] [HP1_ROOT] [OUT_ROOT]
Writes  OUT_ROOT/music/<ExportName>.<ext>  (prefixed with '<PackageStem>__' when the export name differs
        from the package file stem), OUT_ROOT/music_manifest.csv, OUT_ROOT/music_census.txt
Trailer after the payload (v>70..v>=75, Engine.dll UMusic::Serialize RVA 0x81340): INT Length, INT StartPos,
INT bStereo (v>=74), INT UncompressedLength (v>=75) -- fields of FSoundData at UMusic+0x28.
Payload format identified from magic bytes (not from the FName): MPEG audio frame sync / RIFF / IMPM / SCRM / XM / OggS.
--decode: also decode MPEG payloads to PCM WAV in OUT_ROOT/music_pcm/ via ffmpeg on PATH (optional).
"""
from __future__ import annotations

import collections
import csv
import hashlib
import os
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assetlib as A  # noqa: E402


def sniff(buf: bytes) -> str:
    if buf[:4] == b"RIFF":
        return "wav"
    if buf[:4] == b"OggS":
        return "ogg"
    if buf[:4] == b"IMPM":
        return "it"
    if buf[:17] == b"Extended Module: ":
        return "xm"
    if buf[44:48] == b"SCRM":
        return "s3m"
    if buf[1080:1084] in (b"M.K.", b"M!K!", b"4CHN", b"8CHN"):
        return "mod"
    if buf[:3] == b"ID3" or (buf[0] == 0xFF and buf[1] & 0xE0 == 0xE0):
        return "mpeg"
    return "bin"


def main(argv):
    decode = "--decode" in argv
    argv = [a for a in argv if a != "--decode"]
    root = argv[1] if len(argv) > 1 else A.HP1_ROOT
    out = argv[2] if len(argv) > 2 else A.WORK
    ffmpeg = shutil.which("ffmpeg") if decode else None
    os.makedirs(os.path.join(out, "music"), exist_ok=True)
    census = collections.defaultdict(collections.Counter)
    rows = []
    hashes = collections.defaultdict(list)
    for f in A.all_package_files(root):
        pkg = A.upkg.load(f)
        for e in pkg.exports:
            if e.class_name != "Music" or e.size <= 0:
                continue
            row = dict(package=os.path.basename(f), pkgver=pkg.version, path=e.path)
            try:
                s = A.read_sound_native(pkg, e)
                buf = pkg.data[s["payload_off"]:s["payload_off"] + s["payload_len"]]
                kind = sniff(buf)
                row.update(fname_format=s["format"], magic=buf[:4].hex(), container=kind, payload_len=len(buf),
                           props=repr(s["props"]) if s["props"] else "", tail=" ".join(map(str, s["tail_ints"] or [])))
                census["fname/container"][f"{s['format']} -> {kind} (v{pkg.version}, tail {len(s['tail'])}B)"] += 1
                m = None
                if kind == "mpeg":
                    m = A.walk_mpeg_audio(buf)
                    row.update(codec=f"{m['version']} Layer {m['layer']}", rate=m["rate"], channels=m["channels"],
                               kbps=" ".join(map(str, m["kbps"])), modes=" ".join(m["modes"]), frames=m["frames"],
                               seconds=round(m["seconds"], 3), trailing=m["trailing"])
                    census["codec"][f"{m['version']} L{m['layer']} {m['rate']}Hz {m['channels']}ch {m['kbps']}kbps {m['modes']}"] += 1
                    k = s["tail_ints"] or []
                    if len(k) == 4:
                        census["tail[0]==payload_len"][k[0] == len(buf)] += 1
                        census["tail[1] = StartPos"][k[1]] += 1
                        census["tail[2] = bStereo vs channels"][f"{k[2]} ch={m['channels']}"] += 1
                        pcm = m["samples"] * m["channels"] * 2
                        census["tail[3] = uncompressed PCM bytes, <= frames*1152*ch*2 and within 3 frames"][
                            0 <= pcm - k[3] < 3 * 1152 * m["channels"] * 2] += 1
                        row["pcm_bytes_tail"] = k[3]
                        row["seconds_tail"] = round(k[3] / (2 * m["channels"]) / m["rate"], 3)
                stem = os.path.splitext(os.path.basename(f))[0]
                name = e.name if e.name.lower() == stem.lower() else f"{stem}__{e.path}"
                ext = {"mpeg": "mp2" if (m and m["layer"] == "II") else "mp3"}.get(kind, kind)
                fn = os.path.join(out, "music", A.safe_name(name) + "." + ext)
                with open(fn, "wb") as fh:
                    fh.write(buf)
                row["file"] = os.path.relpath(fn, A.WORK)
                h = hashlib.md5(buf).hexdigest()
                hashes[h].append(row["file"])
                row["md5"] = h
                row["result"] = "ok"
                census["result"]["ok"] += 1
                if ffmpeg and m:
                    os.makedirs(os.path.join(out, "music_pcm"), exist_ok=True)
                    pfn = os.path.join(out, "music_pcm", A.safe_name(name) + ".wav")
                    rc = subprocess.run([ffmpeg, "-v", "error", "-y", "-f", "mp3", "-i", "pipe:0", "-c:a", "pcm_s16le", pfn],
                                        input=buf[:m["end"]], capture_output=True)
                    row["pcm"] = "ok" if rc.returncode == 0 and not rc.stderr else f"ffmpeg: {rc.stderr[:120]!r}"
                    census["ffmpeg decode"][row["pcm"][:40]] += 1
            except Exception as ex:
                row["result"] = f"FAIL: {ex}"
                census["result"]["FAIL"] += 1
            rows.append(row)
    for h, fl in hashes.items():
        if len(fl) > 1:
            census["identical payloads"][" == ".join(fl)] += 1
    fields = ["package", "pkgver", "path", "fname_format", "magic", "container", "codec", "rate", "channels", "kbps",
              "modes", "frames", "seconds", "seconds_tail", "pcm_bytes_tail", "trailing", "payload_len", "tail",
              "props", "md5", "file", "pcm", "result"]
    with open(os.path.join(out, "music_manifest.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=fields)
        w.writeheader()
        w.writerows(rows)
    with open(os.path.join(out, "music_census.txt"), "w", encoding="utf-8") as fh:
        fh.write(f"music exports: {len(rows)}\n")
        for k, c in census.items():
            fh.write(f"\n[{k}]\n")
            for n, v in sorted(c.items(), key=lambda kv: -kv[1]):
                fh.write(f"  {v:6d}  {n}\n")
    print(open(os.path.join(out, "music_census.txt"), encoding="utf-8").read())
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
