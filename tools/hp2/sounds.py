"""HP2 Sound exporter: every Sound export -> .wav (XA decoded to PCM, WAV payloads copied).

python -I tools/hp2/sounds.py <outdir> <package> [<package> ...]
   e.g. ... work/hp2/sounds work/hp2/install/system/HPSounds.u work/hp2/install/Sounds/AllDialog.uax
             work/hp2/lang/fre/Sounds/AllDialog.FRE_uax ...

KnowWonder USound serialisation (v79, licensee 0; verified on all 3510 + overlay exports):
  UObject header + tagged properties (none set: 'None' tag first)
  compact  FName format         "XA" (EA-XA ADPCM) or "wav" (RIFF payload)
  i32      flags                observed 0x000 / 0x080 (wav), 0x104 / 0x184 (XA);
                                0x80 <=> a lip-sync array follows the data (all AllDialog sounds)
  f32      duration (seconds)
  i32      sample_count         (XA only; 0 for wav)
  i32      bits_per_sample      (XA: 16)
  i32      channels             (XA: 1)
  i32      sample_rate          (XA: 22050 or 44100)
  i32      skip_offset          absolute offset of the end of the data block (lazy array)
  compact  data_size, u8[data_size] data
  if flags & 0x80:  i32 skip_offset, compact count, u8[count] lip-sync mouth values, 50 per second
                    (count = ceil(duration*50); Engine.dll exports FLipSyncData::GetMouthPos(float))

EA-XA frames (decoder found in Core.dll at VA 0x1017AB80, coefficient table Core.dll@0x101D44D8
int16 pairs (0,0),(240,0),(460,-208),(392,-220)):
  15 bytes -> 28 mono samples. byte0: coef index = b>>4, shift = (b & 15) + 8.
  bytes 1..14: two nibbles each, HIGH nibble first.
  s = ((nibble << 28) as int32 >> shift) + c1*hist1 + c2*hist2;  s >>= 8 (arithmetic, no rounding);
  clamp to int16; hist2 = hist1; hist1 = s.  History carries across frames, starts at 0.
"""
from __future__ import annotations

import csv
import io
import json
import os
import struct
import sys
import wave

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fork_a_common import upkg, decode_props, safe_name  # noqa: E402

XA_COEF = np.array([[0, 0], [240, 0], [460, -208], [392, -220]], dtype=np.int64)


def read_sound(pkg, e):
    props, r = decode_props(pkg, e)
    end = e.offset + e.size
    s = {"format": pkg.names[r.index()], "flags": r.i32(), "duration": r.f32(),
         "samples": r.i32(), "bits": r.i32(), "channels": r.i32(), "rate": r.i32()}
    skip = r.i32()
    size = r.index()
    s["data"] = pkg.data[r.p:r.p + size]
    r.p += size
    if skip != r.p:
        raise ValueError(f"data skip offset {skip:#x} != {r.p:#x}")
    if s["flags"] & 0x80:
        skip2 = r.i32()
        n = r.index()
        s["lipsync"] = list(pkg.data[r.p:r.p + n])
        r.p += n
        if skip2 != r.p:
            raise ValueError("lipsync skip offset mismatch")
    s["trailing"] = end - r.p
    return s


def xa_decode_batch(streams: list[tuple[bytes, int]]) -> list[np.ndarray]:
    """Decode several EA-XA mono streams at once (vectorised across streams)."""
    nf = [len(d) // 15 for d, _ in streams]
    F = max(nf) if nf else 0
    B = len(streams)
    raw = np.zeros((B, F, 15), np.uint8)
    for i, (d, _) in enumerate(streams):
        raw[i, :nf[i]] = np.frombuffer(d[:nf[i] * 15], np.uint8).reshape(nf[i], 15)
    hdr = raw[..., 0].astype(np.int64)
    idx = np.minimum(hdr >> 4, 3)  # >3 never occurs in HP2 data (checked); table has 4 entries
    c1 = XA_COEF[idx, 0]
    c2 = XA_COEF[idx, 1]
    shift = (hdr & 15) + 8
    nib = np.empty((B, F, 28), np.int64)
    nib[..., 0::2] = raw[..., 1:] >> 4
    nib[..., 1::2] = raw[..., 1:] & 15
    pre = ((nib << 28).astype(np.uint32).view(np.int32).astype(np.int64)) >> shift[..., None]
    out = np.zeros((B, F * 28), np.int16)
    h1 = np.zeros(B, np.int64)
    h2 = np.zeros(B, np.int64)
    for f in range(F):
        a, b = c1[:, f], c2[:, f]
        p = pre[:, f]
        for k in range(28):
            s = (p[:, k] + a * h1 + b * h2) >> 8
            np.clip(s, -32768, 32767, out=s)
            h2 = h1
            h1 = s
            out[:, f * 28 + k] = s
    return [out[i, :min(n, nf[i] * 28)] for i, (_, n) in enumerate(streams)]


def wav_bytes(pcm: np.ndarray, rate: int) -> bytes:
    bio = io.BytesIO()
    w = wave.open(bio, "wb")
    w.setnchannels(1)
    w.setsampwidth(2)
    w.setframerate(rate)
    w.writeframes(pcm.astype("<i2").tobytes())
    w.close()
    return bio.getvalue()


def riff_info(data: bytes) -> dict:
    if data[:4] != b"RIFF" or data[8:12] != b"WAVE":
        raise ValueError("payload is not RIFF/WAVE")
    p = 12
    info = {}
    while p + 8 <= len(data):
        cid, clen = data[p:p + 4], struct.unpack_from("<I", data, p + 4)[0]
        if cid == b"fmt ":
            tag, ch, rate, _br, _ba, bits = struct.unpack_from("<HHIIHH", data, p + 8)
            info.update(tag=tag, channels=ch, rate=rate, bits=bits)
        elif cid == b"data":
            info["data_bytes"] = clen
        p += 8 + clen + (clen & 1)
    if "tag" in info and "data_bytes" in info and info["bits"]:
        info["frames"] = info["data_bytes"] // max(1, info["channels"] * info["bits"] // 8)
    return info


def main(argv):
    outdir = argv[1]
    os.makedirs(outdir, exist_ok=True)
    rows = []
    for path in argv[2:]:
        pkg = upkg.load(path)
        pname = safe_name(os.path.basename(path))
        lips = {}
        pending = []  # (row, sound, outpath) for XA batch decoding
        for e in pkg.exports:
            if e.class_name != "Sound":
                continue
            row = {"package": pname, "path": e.path}
            out = os.path.join(outdir, pname, *[safe_name(x) for x in e.path.split(".")]) + ".wav"
            try:
                s = read_sound(pkg, e)
                row.update(format=s["format"], flags=hex(s["flags"]), duration=round(s["duration"], 4),
                           trailing=s["trailing"], lipsync=len(s.get("lipsync", [])),
                           stored_bytes=len(s["data"]))
                if "lipsync" in s:
                    lips[e.path] = s["lipsync"]
                if s["trailing"]:
                    raise ValueError(f"{s['trailing']} trailing bytes")
                if s["format"].lower() == "wav":
                    info = riff_info(s["data"])
                    row.update(rate=info.get("rate"), channels=info.get("channels"), bits=info.get("bits"),
                               wav_tag=info.get("tag"),
                               pcm_seconds=round(info.get("frames", 0) / max(1, info.get("rate", 1)), 4))
                    os.makedirs(os.path.dirname(out), exist_ok=True)
                    with open(out, "wb") as f:
                        f.write(s["data"])
                    row["status"] = "ok"
                elif s["format"] == "XA":
                    if s["channels"] != 1 or s["bits"] != 16:
                        raise ValueError(f"XA with {s['channels']} ch / {s['bits']} bits")
                    if len(s["data"]) != (s["samples"] + 27) // 28 * 15:
                        raise ValueError(f"XA size {len(s['data'])} != frames for {s['samples']} samples")
                    row.update(rate=s["rate"], channels=1, bits=16, samples=s["samples"],
                               pcm_seconds=round(s["samples"] / s["rate"], 4))
                    pending.append((row, s, out))
                else:
                    raise ValueError(f"unknown format {s['format']}")
            except Exception as ex:
                row["status"] = f"FAIL {ex}"
            rows.append(row)
        # decode XA in length-sorted batches
        pending.sort(key=lambda t: len(t[1]["data"]))
        B = 128
        for i in range(0, len(pending), B):
            chunk = pending[i:i + B]
            pcms = xa_decode_batch([(t[1]["data"], t[1]["samples"]) for t in chunk])
            for (row, s, out), pcm in zip(chunk, pcms):
                os.makedirs(os.path.dirname(out), exist_ok=True)
                with open(out, "wb") as f:
                    f.write(wav_bytes(pcm, s["rate"]))
                row["peak"] = int(np.abs(pcm.astype(np.int32)).max()) if len(pcm) else 0
                row["clip_frac"] = round(float((np.abs(pcm.astype(np.int32)) >= 32767).mean()), 6) if len(pcm) else 0
                row["status"] = "ok"
            print(f"  {pname}: decoded {min(i + B, len(pending))}/{len(pending)} XA", flush=True)
        if lips:
            os.makedirs(os.path.join(outdir, pname), exist_ok=True)
            with open(os.path.join(outdir, pname, "lipsync.json"), "w") as f:
                json.dump(lips, f)
    cols = ["package", "path", "format", "flags", "duration", "pcm_seconds", "rate", "channels", "bits", "samples",
            "wav_tag", "stored_bytes", "lipsync", "peak", "clip_frac", "trailing", "status"]
    mpath = os.path.join(outdir, "sounds_manifest.csv")
    with open(mpath, "w", newline="") as f:
        w = csv.DictWriter(f, cols, extrasaction="ignore")
        w.writeheader()
        w.writerows(rows)
    ok = sum(1 for r in rows if r.get("status") == "ok")
    print(f"sounds {len(rows)} ok {ok} failed {len(rows) - ok}")
    for r in rows:
        if r.get("status") != "ok":
            print("  ", r["package"], r["path"], r.get("status"))


if __name__ == "__main__":
    main(sys.argv)
