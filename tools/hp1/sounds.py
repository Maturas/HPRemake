"""Extract every HP1 Sound export (+ loose .wav files) and census codecs.

Usage: python -I tools/hp1/sounds.py [--decode] [HP1_ROOT] [OUT_ROOT]
Writes  OUT_ROOT/sounds/<PackageFile>/<Group.>Name.<wav|mp2>   raw payload, byte-exact
        OUT_ROOT/sounds_manifest.csv, OUT_ROOT/sounds_census.txt
--decode: additionally decode mp2 payloads to 16-bit PCM WAV under OUT_ROOT/sounds_pcm/ using an
          ffmpeg found on PATH (user-installed tool; not required for extraction).
Payload 'Format' FName is 'WAV' (RIFF file) or 'mp2' (raw MPEG audio Layer II elementary stream).
KnowWonder trailer (7 INTs after the payload, Engine.dll USound::Serialize RVA 0x80060), recorded as k0..k6:
  k0 bLooping (v>=70, FSoundData+0x2c = IsLooping), k1 bIsMP2? (v>=70, USound+0x6c), k2 StartPos (v>=70, data
  offset in payload), k3 Length (v>=70), k4 USound+0x70 (v>=71; forced to 1 at load), k5 uncompressed PCM bytes
  (v>=73, FSoundData+0x24), k6 bStereo (v>=74, FSoundData+0x28 = IsStereo). v<70 packages have no trailer
  (USound::SetupVarsForVersion70 derives them at load).
"""
from __future__ import annotations

import collections
import csv
import glob
import os
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assetlib as A  # noqa: E402


def describe(buf: bytes, fmt: str, row: dict, census):
    if buf[:4] == b"RIFF":
        w = A.parse_riff_wave(buf)
        tagn = {1: "PCM", 2: "MS-ADPCM", 0x11: "IMA-ADPCM", 0x50: "MPEG", 0x55: "MP3"}.get(w.get("tag"), w.get("tag"))
        row.update(container="RIFF/WAVE", codec=tagn, rate=w.get("rate"), bits=w.get("bits"),
                   channels=w.get("channels"), data_len=w.get("data_len"),
                   seconds=round(w.get("data_len", 0) / max(1, w.get("align", 1)) / max(1, w.get("rate", 1)), 3),
                   loops=";".join(f"type{t}:{s}-{e}x{c}" for t, s, e, c in w.get("smpl_loops", [])),
                   chunks=" ".join(w["chunks"]))
        census["codec"][f"WAV {tagn} {w.get('rate')}Hz {w.get('bits')}bit {w.get('channels')}ch"] += 1
        if w.get("smpl_loops"):
            census["wav_smpl"]["has smpl loop"] += 1
        return w
    m = A.walk_mpeg_audio(buf)
    if m:
        row.update(container="raw MPEG audio", codec=f"{m['version']} Layer {m['layer']}", rate=m["rate"],
                   bits=16, channels=m["channels"], seconds=round(m["seconds"], 3),
                   chunks=f"frames={m['frames']} kbps={m['kbps']} modes={m['modes']} trailing={m['trailing']}")
        census["codec"][f"{m['version']} L{m['layer']} {m['rate']}Hz {m['channels']}ch {m['kbps']}kbps"] += 1
        census["mp2_trailing_bytes"]["0" if m["trailing"] == 0 else ">0"] += 1
        return m
    row.update(container="UNKNOWN", codec=buf[:8].hex())
    census["codec"]["UNKNOWN"] += 1
    return None


def main(argv):
    decode = "--decode" in argv
    argv = [a for a in argv if a != "--decode"]
    root = argv[1] if len(argv) > 1 else A.HP1_ROOT
    out = argv[2] if len(argv) > 2 else A.WORK
    ffmpeg = shutil.which("ffmpeg") if decode else None
    census = collections.defaultdict(collections.Counter)
    rows = []
    for f in A.all_package_files(root):
        pkg = A.upkg.load(f)
        snds = [e for e in pkg.exports if e.class_name == "Sound" and e.size > 0]
        if not snds:
            continue
        census["packages"][f"{os.path.basename(f)} v{pkg.version}"] = len(snds)
        outdir = os.path.join(out, "sounds", A.out_dir_name(f))
        os.makedirs(outdir, exist_ok=True)
        used = {}
        for e in snds:
            row = dict(package=os.path.basename(f), path=e.path, pkgver=pkg.version)
            try:
                s = A.read_sound_native(pkg, e)
                buf = pkg.data[s["payload_off"]:s["payload_off"] + s["payload_len"]]
                row.update(fname_format=s["format"], payload_len=s["payload_len"], tail_len=len(s["tail"]))
                if s["props"]:
                    row["props"] = repr(s["props"])
                if s["tail_ints"]:
                    for i, v in enumerate(s["tail_ints"]):
                        row[f"k{i}"] = v
                info = describe(buf, s["format"], row, census)
                census["fname_format"][f"{s['format']} v{pkg.version} tail={len(s['tail'])}"] += 1
                ext = ".wav" if buf[:4] == b"RIFF" else ".mp2" if info else ".bin"
                name = A.safe_name(e.path)
                if name.lower() in used:
                    used[name.lower()] += 1
                    name += f"__{used[name.lower()]}"
                else:
                    used[name.lower()] = 0
                fn = os.path.join(outdir, name + ext)
                with open(fn, "wb") as fh:
                    fh.write(buf)
                row["file"] = os.path.relpath(fn, A.WORK)
                # cross-checks of the KnowWonder trailer
                k = s["tail_ints"] or []
                if len(k) == 7:
                    if ext == ".mp2" and k[3]:
                        census["check k3==payload_len (mp2)"][k[3] == s["payload_len"]] += 1
                        pcm = info["samples"] * info["channels"] * 2
                        census["check k5 = uncompressed PCM bytes: 0 <= frames*1152*ch*2 - k5 < 3 frames"][
                            0 <= pcm - k[5] < 3 * 1152 * 2 * info["channels"]] += 1
                        census["check k6 vs channels"][f"k6={k[6]} ch={info['channels']}"] += 1
                    if ext == ".wav":
                        census["check k2==data_off k3==data_len (wav)"][(k[2] == info.get("data_off"), k[3] == info.get("data_len"))] += 1
                        census["check k6 vs channels"][f"k6={k[6]} ch={info.get('channels')}"] += 1
                    census["k0 bLooping"][k[0]] += 1
                    census["k1 (1=mp2)"][f"k1={k[1]} {ext}"] += 1
                    census["k4"][k[4]] += 1
                row["result"] = "ok"
                census["result"]["ok"] += 1
                if ffmpeg and ext == ".mp2":
                    pdir = os.path.join(out, "sounds_pcm", A.out_dir_name(f))
                    os.makedirs(pdir, exist_ok=True)
                    pfn = os.path.join(pdir, name + ".wav")
                    # feed only the whole frames (the payload ends with 1 NUL byte after the last frame)
                    rc = subprocess.run([ffmpeg, "-v", "error", "-y", "-f", "mp3", "-i", "pipe:0", "-c:a", "pcm_s16le", pfn],
                                        input=buf[:info["end"]], capture_output=True)
                    row["pcm"] = "ok" if rc.returncode == 0 and not rc.stderr else f"ffmpeg: {rc.stderr[:120]!r}"
                    census["ffmpeg decode"][row["pcm"][:40]] += 1
            except Exception as ex:
                row["result"] = f"FAIL: {ex}"
                census["result"]["FAIL"] += 1
            rows.append(row)
    # loose wav files
    for fn in sorted(glob.glob(os.path.join(root, "Sounds", "*.wav")) + glob.glob(os.path.join(root, "Sounds", "wavs", "*.wav"))):
        buf = open(fn, "rb").read()
        row = dict(package="(loose)", path=os.path.relpath(fn, root), payload_len=len(buf))
        describe(buf, "WAV", row, census)
        dst = os.path.join(out, "sounds", "_loose", os.path.basename(fn))
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        shutil.copyfile(fn, dst)
        row["file"] = os.path.relpath(dst, A.WORK)
        row["result"] = "ok (loose)"
        census["result"]["ok (loose)"] += 1
        rows.append(row)
    fields = ["package", "path", "pkgver", "fname_format", "container", "codec", "rate", "bits", "channels",
              "seconds", "payload_len", "data_len", "loops", "chunks", "tail_len"] + [f"k{i}" for i in range(7)] + \
             ["props", "file", "pcm", "result"]
    with open(os.path.join(out, "sounds_manifest.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=fields)
        w.writeheader()
        w.writerows(rows)
    with open(os.path.join(out, "sounds_census.txt"), "w", encoding="utf-8") as fh:
        fh.write(f"sound rows: {len(rows)}\n")
        for k, c in census.items():
            fh.write(f"\n[{k}]\n")
            for n, v in sorted(c.items(), key=lambda kv: -kv[1]):
                fh.write(f"  {v:6d}  {n}\n")
    print(open(os.path.join(out, "sounds_census.txt"), encoding="utf-8").read())
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
