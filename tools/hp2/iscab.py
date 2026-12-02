"""InstallShield 5/6 cabinet reader/extractor (data1.hdr + data<N>.cab), clean-room.

Written for the HP2 (Chamber of Secrets) disc, whose setup\\ folder holds an InstallShield 6
cabinet set. Designed to be ported 1:1 to C# for the in-game importer, so it uses only struct,
zlib and hashlib and keeps every on-disk structure in one documented place.

Format (all little-endian; offsets verified on HP2 data1.hdr, see docs/analysis/HP2.md):

  Common header (20 bytes, at offset 0 of data1.hdr AND of every dataN.cab)
    +0x00 u32 signature 0x28635349 "ISc("
    +0x04 u32 version   HP2: 0x0100600C. Major version: if (v>>24)==1 -> (v>>12)&0xF (=6);
                        if (v>>24) in (2,4) -> (v&0xFFFF)//100; anything else -> treat as 5.
    +0x08 u32 volume_info
    +0x0C u32 cab_descriptor_offset   (HP2: 0x200)
    +0x10 u32 cab_descriptor_size     (HP2: 0x4DBF)

  Cab descriptor (at cab_descriptor_offset in the .hdr; every "offset" below that says
  "rel CD" is relative to the descriptor start)
    +0x0C u32 file_table_offset  (rel CD)
    +0x14 u32 file_table_size
    +0x18 u32 file_table_size2
    +0x1C u32 directory_count
    +0x28 u32 file_count
    +0x2C u32 file_table_offset2 (rel file table; v6 file descriptors start here)
    +0x3E u32[71] file group hash buckets (rel CD; 0 = empty)
    +0x15A u32[71] component hash buckets (rel CD)
  Each bucket heads a chain of 12-byte OffsetList nodes {u32 name_off, u32 descriptor_off,
  u32 next_off} (all rel CD).

  File table (at CD + file_table_offset)
    u32[directory_count]  offsets (rel file table) of NUL-terminated directory names
    v5: u32[file_count] offsets (rel file table) of 0x3A-byte v5 file descriptors
    v6: file descriptors packed at file_table + file_table_offset2, 0x57 bytes each:
      +0x00 u16 flags      1=SPLIT 2=OBFUSCATED 4=COMPRESSED 8=INVALID (placeholder, no data)
      +0x02 u64 expanded_size
      +0x0A u64 compressed_size
      +0x12 u64 data_offset          (absolute offset inside data<volume>.cab)
      +0x1A u8[16] md5 of the expanded file   (used here to verify every file)
      +0x2A u8[16] unknown
      +0x3A u32 name_offset          (rel file table)
      +0x3E u16 directory_index      (sub directory below the group's destination; 0 = "")
      +0x40 u8[12] unknown
      +0x4C u32 link_previous        (file index)
      +0x50 u32 link_next
      +0x54 u8  link_flags           1=LINK_PREV (data shared with file link_previous) 2=LINK_NEXT
      +0x55 u16 volume               (N of data<N>.cab)
    v5 (0x3A bytes, untested here; kept for completeness):
      +0x00 u32 name_offset, +0x04 u32 directory_index, +0x08 u16 flags, +0x0A u32 expanded,
      +0x0E u32 compressed, +0x12 skip 0x14, +0x26 u32 data_offset, +0x2A (v5 md5 follows if >=5)

  File group descriptor (rel CD), v6:
      +0x00 u32 name_offset, +0x04 u64 expanded total, +0x0C u64 compressed total,
      +0x14 u16 attributes, +0x16 u32 first_file, +0x1A u32 last_file,
      +0x26 u32 language string offset ("0009" English, "040c" French, "0007" German,
            "0013" Dutch, "" = language neutral),
      +0x3A u32 destination string offset ("<TARGETDIR>\\Maps", "<SUPPORTDIR>\\{GUID}", ...)
    v5: first/last file at +0x4C/+0x50 (name +0x00, skip 0x48).
  Component descriptor (rel CD): +0x00 u32 name_offset; v6: +0x6F u16 file_group_count,
      +0x71 u32 file_group_name_table (rel CD, u32 name offsets); v5: same at +0x74/+0x76.

  Volume header (in every data<N>.cab right after the 20-byte common header), v6:
      +0x14 u32 data_offset (+ u32 high), +0x1C u32 first_file_index, +0x20 u32 last_file_index,
      +0x24 u32 first_file_offset (+high), +0x2C u32 first_file_size_expanded (+high),
      +0x34 u32 first_file_size_compressed (+high), +0x3C u32 last_file_offset (+high),
      +0x44 u32 last_file_size_expanded (+high), +0x4C u32 last_file_size_compressed (+high)
    v5: same fields as single u32s at +0x14 data_offset, +0x18 unknown, +0x1C first index,
      +0x20 last index, +0x24 first offset, +0x28 first exp, +0x2C first comp, +0x30 last offset,
      +0x34 last exp, +0x38 last comp.

  File data
    Uncompressed: raw bytes. Compressed: a sequence of blocks, each = u16 block_length followed
    by block_length bytes of raw DEFLATE (RFC1951, no zlib header); every block is an
    independent deflate stream (decompress each with a fresh inflater, windowBits -15).
    The total of (2 + block_length) over all blocks equals compressed_size. A file may continue
    in the next volume (SPLIT): the current volume holds last_file_size_compressed bytes of it,
    the next one continues at its first_file_offset; the block stream is simply continued.
    Obfuscated data (flag 2) is de-obfuscated byte-wise before inflating:
      b = ror8(b ^ 0xD5, 2) - (seed % 0x47); seed++ (seed starts at 0 per file).

Usage:
  python -I iscab.py info    <data1.hdr>
  python -I iscab.py list    <data1.hdr>            # every file with group/dest/flags
  python -I iscab.py extract <data1.hdr> <outroot> [loose=install/rel/path ...]
      e.g. HP2:  ... extract data1.hdr work/hp2 hgame.u=install/system/hgame.u
"""
from __future__ import annotations

import hashlib
import json
import os
import struct
import sys
import zlib
from dataclasses import dataclass, field

SIGNATURE = 0x28635349
MAX_GROUPS = 71
MAX_COMPONENTS = 71

FILE_SPLIT = 1
FILE_OBFUSCATED = 2
FILE_COMPRESSED = 4
FILE_INVALID = 8
LINK_PREV = 1
LINK_NEXT = 2

LANG_NAMES = {"0009": "eng", "040c": "fre", "0007": "ger", "0013": "dut", "0": ""}


@dataclass
class FileDesc:
    index: int
    name: str
    directory: str
    flags: int
    expanded_size: int
    compressed_size: int
    data_offset: int
    md5: bytes
    link_previous: int
    link_next: int
    link_flags: int
    volume: int


@dataclass
class FileGroup:
    name: str
    first_file: int
    last_file: int
    language: str
    destination: str


@dataclass
class Component:
    name: str
    groups: list = field(default_factory=list)


@dataclass
class VolumeHeader:
    data_offset: int
    first_file_index: int
    last_file_index: int
    first_file_offset: int
    first_file_size_expanded: int
    first_file_size_compressed: int
    last_file_offset: int
    last_file_size_expanded: int
    last_file_size_compressed: int


def major_version(v: int) -> int:
    if (v >> 24) == 1:
        return (v >> 12) & 0xF
    if (v >> 24) in (2, 4):
        return (v & 0xFFFF) // 100 if (v & 0xFFFF) else 0
    return 5


class Cabinet:
    def __init__(self, hdr_path: str):
        self.hdr_path = hdr_path
        self.dir = os.path.dirname(os.path.abspath(hdr_path))
        base = os.path.basename(hdr_path)
        # "data1.hdr" -> prefix "data"
        self.prefix = base[:-5] if base.lower().endswith("1.hdr") else "data"
        with open(hdr_path, "rb") as f:
            self.d = f.read()
        sig, self.version, self.volume_info, self.cd_off, self.cd_size = struct.unpack_from("<5I", self.d, 0)
        if sig != SIGNATURE:
            raise ValueError(f"{hdr_path}: bad signature {sig:#x}")
        self.major = major_version(self.version)
        cd = self.cd_off
        (self.file_table_offset,) = struct.unpack_from("<I", self.d, cd + 0x0C)
        self.file_table_size, self.file_table_size2, self.directory_count = struct.unpack_from("<3I", self.d, cd + 0x14)
        self.file_count, self.file_table_offset2 = struct.unpack_from("<2I", self.d, cd + 0x28)
        self.group_buckets = struct.unpack_from(f"<{MAX_GROUPS}I", self.d, cd + 0x3E)
        self.component_buckets = struct.unpack_from(f"<{MAX_COMPONENTS}I", self.d, cd + 0x3E + 4 * MAX_GROUPS)
        self.ft = cd + self.file_table_offset
        self.directories = [self._str(self.ft + self._u32(self.ft + 4 * i)) for i in range(self.directory_count)]
        self.files = [self._file(i) for i in range(self.file_count)]
        self.groups = [self._group(o) for o in self._chain(self.group_buckets)]
        self.groups.sort(key=lambda g: g.first_file)
        self.components = [self._component(o) for o in self._chain(self.component_buckets)]
        self._vol_cache: dict[int, tuple] = {}

    # ---- primitive helpers ---------------------------------------------------------------
    def _u32(self, o: int) -> int:
        return struct.unpack_from("<I", self.d, o)[0]

    def _str(self, o: int) -> str:
        e = self.d.index(b"\0", o)
        return self.d[o:e].decode("cp1252", "replace")

    def _cd_str(self, rel: int) -> str:
        return self._str(self.cd_off + rel) if rel else ""

    def _chain(self, buckets):
        out = []
        for head in buckets:
            o = head
            while o:
                _name, desc, nxt = struct.unpack_from("<3I", self.d, self.cd_off + o)
                out.append(desc)
                o = nxt
        return out

    # ---- descriptors -----------------------------------------------------------------------
    def _file(self, i: int) -> FileDesc:
        d = self.d
        if self.major >= 6:
            p = self.ft + self.file_table_offset2 + i * 0x57
            flags, exp, comp, off = struct.unpack_from("<HQQQ", d, p)
            md5 = d[p + 0x1A:p + 0x2A]
            name_off, dir_idx = struct.unpack_from("<IH", d, p + 0x3A)
            lprev, lnext, lflags, vol = struct.unpack_from("<IIBH", d, p + 0x4C)
        else:  # v5 layout (not exercised by HP2)
            p = self.ft + self._u32(self.ft + 4 * (self.directory_count + i))
            name_off, dir_idx, flags, exp, comp = struct.unpack_from("<IIHII", d, p)
            off = self._u32(p + 0x26)
            md5 = d[p + 0x2A:p + 0x3A] if self.major == 5 else b""
            lprev = lnext = lflags = 0
            vol = 0
        name = self._str(self.ft + name_off) if name_off else ""
        dname = self.directories[dir_idx] if dir_idx < len(self.directories) else ""
        return FileDesc(i, name, dname, flags, exp, comp, off, md5, lprev, lnext, lflags, vol)

    def _group(self, rel: int) -> FileGroup:
        p = self.cd_off + rel
        name = self._cd_str(self._u32(p))
        if self.major >= 6:
            first, last = struct.unpack_from("<II", self.d, p + 0x16)
            lang = self._cd_str(self._u32(p + 0x26))
            dest = self._cd_str(self._u32(p + 0x3A))
        else:
            first, last = struct.unpack_from("<II", self.d, p + 0x4C)
            lang, dest = "", ""
        return FileGroup(name, first, last, lang, dest)

    def _component(self, rel: int) -> Component:
        p = self.cd_off + rel
        c = Component(self._cd_str(self._u32(p)))
        q = p + (0x6F if self.major >= 6 else 0x74)
        cnt = struct.unpack_from("<H", self.d, q)[0]
        tbl = self._u32(q + 2)
        for k in range(cnt):
            c.groups.append(self._cd_str(self._u32(self.cd_off + tbl + 4 * k)))
        return c

    # ---- volumes ---------------------------------------------------------------------------
    def volume_path(self, n: int) -> str:
        want = f"{self.prefix}{n}.cab".lower()
        for f in os.listdir(self.dir):
            if f.lower() == want:
                return os.path.join(self.dir, f)
        raise FileNotFoundError(f"volume {want} not found next to {self.hdr_path}")

    def volume(self, n: int):
        if n not in self._vol_cache:
            path = self.volume_path(n)
            fh = open(path, "rb")
            raw = fh.read(0x60)
            sig = struct.unpack_from("<I", raw, 0)[0]
            if sig != SIGNATURE:
                raise ValueError(f"{path}: bad signature")
            if self.major >= 6:
                v = struct.unpack_from("<QIIQQQQQQ", raw, 0x14)
                vh = VolumeHeader(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8])
            else:
                v = struct.unpack_from("<IIIIIIIIII", raw, 0x14)
                vh = VolumeHeader(v[0], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9])
            self._vol_cache[n] = (fh, vh)
        return self._vol_cache[n]

    def close(self):
        for fh, _ in self._vol_cache.values():
            fh.close()
        self._vol_cache.clear()

    def _raw_stream(self, fd: FileDesc):
        """Yield the file's stored (possibly compressed) bytes, crossing volume boundaries."""
        total = fd.compressed_size if fd.flags & FILE_COMPRESSED else fd.expanded_size
        vol = fd.volume
        remaining = total
        first = True
        while remaining > 0:
            fh, vh = self.volume(vol)
            comp = bool(fd.flags & FILE_COMPRESSED)
            if not first:
                # continuation of a split file: it is this volume's first file
                if fd.index != vh.first_file_index:
                    raise ValueError(f"{fd.name}: volume {vol} does not continue file {fd.index}")
                start = vh.first_file_offset
                in_vol = vh.first_file_size_compressed if comp else vh.first_file_size_expanded
            elif fd.flags & FILE_SPLIT and fd.index == vh.last_file_index and vh.last_file_offset != 0x7FFFFFFF:
                # last file of the volume: only last_file_size_* bytes live here
                start = fd.data_offset
                in_vol = vh.last_file_size_compressed if comp else vh.last_file_size_expanded
            else:
                start = fd.data_offset
                in_vol = remaining
            if in_vol <= 0:
                raise ValueError(f"{fd.name}: no bytes in volume {vol}")
            in_vol = min(in_vol, remaining)
            fh.seek(start)
            left = in_vol
            while left:
                chunk = fh.read(min(left, 1 << 20))
                if not chunk:
                    raise IOError(f"unexpected EOF in volume {vol} for {fd.name}")
                left -= len(chunk)
                yield chunk
            remaining -= in_vol
            vol += 1
            first = False

    def read_loose(self, fd: FileDesc) -> bytes:
        for f in os.listdir(self.dir):
            if f.lower() == fd.name.lower():
                with open(os.path.join(self.dir, f), "rb") as fh:
                    return fh.read()
        raise FileNotFoundError(f"loose file {fd.name} not found next to {self.hdr_path}")

    def resolve(self, fd: FileDesc) -> FileDesc:
        """Follow LINK_PREV chains: linked files share the data of an earlier descriptor."""
        guard = 0
        while fd.link_flags & LINK_PREV and guard < 1000:
            fd = self.files[fd.link_previous]
            guard += 1
        return fd

    def read_file(self, idx: int) -> bytes:
        fd = self.resolve(self.files[idx])
        if fd.flags & FILE_INVALID:
            raise ValueError(f"file {idx} {fd.name} is flagged INVALID (no data)")
        if is_loose(fd):
            return self.read_loose(fd)
        raw = b"".join(self._raw_stream(fd))
        if fd.flags & FILE_OBFUSCATED:
            raw = deobfuscate(raw)
        if not fd.flags & FILE_COMPRESSED:
            return raw
        out = bytearray()
        p = 0
        n = len(raw)
        while p < n:
            if p + 2 > n:
                raise ValueError(f"{fd.name}: truncated block header at {p}")
            blen = struct.unpack_from("<H", raw, p)[0]
            p += 2
            block = raw[p:p + blen]
            p += blen
            dec = zlib.decompressobj(-15)
            out += dec.decompress(block)
            out += dec.flush()
        return bytes(out)


def is_loose(fd: FileDesc) -> bool:
    """Uncompressed descriptors with data_offset 0 are not stored in any volume: they describe
    the loose files that sit next to data1.hdr on the disc (HP2: Setup.exe, Setup.ini,
    setup.inx, layout.bin, data1.hdr, data1.cab of the <Disk1> groups). Their md5 matches the
    loose copy (verified)."""
    return not fd.flags & FILE_COMPRESSED and fd.data_offset == 0


def deobfuscate(buf: bytes, seed: int = 0) -> bytes:
    out = bytearray(len(buf))
    for i, b in enumerate(buf):
        x = b ^ 0xD5
        x = ((x >> 2) | (x << 6)) & 0xFF
        out[i] = (x - ((seed + i) % 0x47)) & 0xFF
    return bytes(out)


# ---- installed layout ---------------------------------------------------------------------
def _canon(path_parts: list[str], seen: dict) -> list[str]:
    """Case-insensitive directory canonicalisation (Windows treats 'system' == 'System')."""
    out = []
    key = ""
    for part in path_parts:
        key = key + "/" + part.lower()
        if key not in seen:
            seen[key] = part
        out.append(seen[key])
    return out


def install_path(cab: Cabinet, g: FileGroup, fd: FileDesc, seen: dict) -> str:
    """Relative output path. Layout under <outroot>:
         install/...              <TARGETDIR> groups that are language-neutral or English
         lang/<fre|ger|dut>/...   <TARGETDIR> groups of the other languages (overlays)
         setup_support/...        <SUPPORTDIR>, <COMMONFILES>, <DISK1TARGET> (installer only)
    """
    dest = g.destination.replace("/", "\\")
    if dest.upper().startswith("<TARGETDIR>"):
        rest = [p for p in dest[len("<TARGETDIR>"):].split("\\") if p]
        lang = LANG_NAMES.get(g.language.lower(), g.language)
        root = ["install"] if lang in ("", "eng") else ["lang", lang]
    else:
        tok = dest.split("\\")[0].strip("<>").lower() if dest else "nodest"
        rest = [p for p in dest.split("\\")[1:] if p]
        lang = LANG_NAMES.get(g.language.lower(), g.language)
        root = ["setup_support", tok] + ([lang] if lang else [])
    sub = [p for p in fd.directory.replace("/", "\\").split("\\") if p]
    parts = _canon(rest + sub, seen)
    return "/".join(root + parts + [fd.name])


def extract_all(hdr: str, outroot: str, extra_copies=()) -> dict:
    cab = Cabinet(hdr)
    seen: dict = {}
    owner = {}
    for g in cab.groups:
        for i in range(g.first_file, g.last_file + 1):
            owner.setdefault(i, g)
    results = []
    written: dict[str, str] = {}
    ok = fail = skipped = 0
    for fd in cab.files:
        g = owner.get(fd.index)
        rec = {"index": fd.index, "name": fd.name, "dir": fd.directory, "flags": fd.flags,
               "link_flags": fd.link_flags, "volume": fd.volume, "expanded_size": fd.expanded_size,
               "compressed_size": fd.compressed_size, "group": g.name if g else None,
               "dest": g.destination if g else None, "language": g.language if g else None}
        if g is None:
            rec["status"] = "no-group"
            skipped += 1
            results.append(rec)
            continue
        rel = install_path(cab, g, fd, seen)
        rec["path"] = rel
        if fd.flags & FILE_INVALID or cab.resolve(fd).flags & FILE_INVALID:
            rec["status"] = "invalid-placeholder"
            skipped += 1
            results.append(rec)
            continue
        try:
            data = cab.read_file(fd.index)
        except Exception as ex:  # report and continue
            rec["status"] = f"FAIL {ex}"
            fail += 1
            results.append(rec)
            continue
        md5 = hashlib.md5(data).hexdigest()
        src = cab.resolve(fd)
        rec["md5"] = md5
        problems = []
        loose_unsized = is_loose(fd) and fd.expanded_size == 0
        if is_loose(fd):
            rec["loose"] = True
        if len(data) != fd.expanded_size and not loose_unsized:
            problems.append(f"size {len(data)} != {fd.expanded_size}")
        if src.md5 and any(src.md5) and md5 != src.md5.hex() and not loose_unsized:
            problems.append(f"md5 {md5} != descriptor {src.md5.hex()}")
        if problems:
            rec["status"] = "FAIL " + "; ".join(problems)
            fail += 1
        else:
            rec["status"] = "ok"
            ok += 1
        out = os.path.join(outroot, *rel.split("/"))
        os.makedirs(os.path.dirname(out), exist_ok=True)
        key = rel.lower()
        if key in written and written[key] != md5:
            rec["overwrites_different"] = written[key]
        written[key] = md5
        with open(out, "wb") as f:
            f.write(data)
        results.append(rec)
    # Files the setup script (setup.inx) copies from the disc's setup\ folder itself rather
    # than from the cabinet. HP2: setup.inx@0xCD5B "System!" "hgame.u" (EA_XCopyFile) puts the
    # loose setup\hgame.u into <TARGETDIR>\System. Given as (loose name, install-relative path).
    for loose, rel in extra_copies:
        src = os.path.join(cab.dir, loose)
        if not os.path.exists(src):
            results.append({"name": loose, "path": rel, "status": "FAIL loose source missing"})
            fail += 1
            continue
        with open(src, "rb") as fh:
            data = fh.read()
        out = os.path.join(outroot, *rel.split("/"))
        os.makedirs(os.path.dirname(out), exist_ok=True)
        with open(out, "wb") as f:
            f.write(data)
        results.append({"name": loose, "path": rel, "status": "ok", "loose": True, "setup_script_copy": True,
                        "expanded_size": len(data), "md5": hashlib.md5(data).hexdigest()})
        ok += 1
    cab.close()
    summary = {"hdr": os.path.abspath(hdr), "version": hex(cab.version), "major": cab.major,
               "files": cab.file_count, "ok": ok, "failed": fail, "skipped": skipped,
               "groups": [g.__dict__ for g in cab.groups],
               "components": [c.__dict__ for c in cab.components],
               "directories": cab.directories, "results": results}
    with open(os.path.join(outroot, "iscab_manifest.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=1)
    return summary


def main(argv):
    if len(argv) < 3:
        print(__doc__)
        return 1
    cmd, hdr = argv[1], argv[2]
    if cmd == "info":
        cab = Cabinet(hdr)
        print(f"version {cab.version:#x} (major {cab.major})  files {cab.file_count}  dirs {cab.directories}")
        for g in cab.groups:
            print(f"group {g.name:50s} files {g.first_file:4d}-{g.last_file:4d} lang {g.language or '-':5s} dest {g.destination}")
        for c in cab.components:
            print(f"component {c.name:30s} groups {c.groups}")
        for n in (1, 2, 3):
            try:
                _, vh = cab.volume(n)
                print(f"volume {n}: {vh}")
            except FileNotFoundError:
                break
        cab.close()
    elif cmd == "list":
        cab = Cabinet(hdr)
        for fd in cab.files:
            print(f"{fd.index:4d} fl={fd.flags:#04x} lk={fd.link_flags} v={fd.volume} exp={fd.expanded_size:10d} "
                  f"comp={fd.compressed_size:10d} off={fd.data_offset:#010x} {fd.directory + '/' if fd.directory else ''}{fd.name}")
    elif cmd == "extract":
        extra = [tuple(a.split("=", 1)) for a in argv[4:] if "=" in a]
        s = extract_all(hdr, argv[3], extra)
        print(f"files {s['files']}  ok {s['ok']}  failed {s['failed']}  skipped {s['skipped']}")
        for r in s["results"]:
            if r["status"] != "ok":
                print(f"  {r['index']:4d} {r['name']:40s} {r['status']}")
            if "overwrites_different" in r:
                print(f"  {r['index']:4d} {r['path']} overwrote a DIFFERENT earlier file at the same path")
    else:
        print(__doc__)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
