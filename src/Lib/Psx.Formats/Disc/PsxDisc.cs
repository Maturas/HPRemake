using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Psx.Formats.Disc
{
    /// <summary>One file or directory of the ISO9660 tree.</summary>
    public sealed class DiscEntry
    {
        public string Path;      // "/POTTER.DAT", "/MOVIES/EA.STR"
        public string Name;
        public int Lba;
        public int Size;
        public bool IsDirectory;
        public int? XaAttributes; // big-endian u16 of the CD-XA system-use field, null when absent
        public bool IsForm2;      // Mode 2 Form 2 / interleaved (STR, XA): read raw with ReadRaw
        public override string ToString() => Path + " lba=" + Lba + " size=" + Size;
    }

    /// <summary>
    /// Raw-sector PS1 disc image (BIN, 2352-byte Mode 2 sectors) with an ISO9660 reader.
    /// Port of tools/ps1/psxdisc.py. Form 1 user data = sector bytes 24..2072. The image is opened read-only.
    /// </summary>
    public sealed class PsxDisc : IDisposable
    {
        public const int SectorSize = 2352;
        public const int UserSize = 2048;
        const int UserOffset = 24;

        readonly Stream _s;
        readonly byte[] _sector = new byte[SectorSize];
        readonly List<DiscEntry> _entries = new List<DiscEntry>();
        public readonly long SectorCount;
        public readonly string VolumeId;
        public IReadOnlyList<DiscEntry> Entries => _entries;

        public PsxDisc(string binPath) : this(new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)) { }

        public PsxDisc(Stream s)
        {
            _s = s;
            SectorCount = s.Length / SectorSize;
            var pvd = ReadUser(16, 1);
            if (pvd[1] != 'C' || pvd[2] != 'D' || pvd[3] != '0' || pvd[4] != '0' || pvd[5] != '1')
                throw new InvalidDataException("no ISO9660 primary volume descriptor at sector 16");
            VolumeId = Encoding.ASCII.GetString(pvd, 40, 32).Trim();
            int rootLba = BitConverter.ToInt32(pvd, 156 + 2), rootSize = BitConverter.ToInt32(pvd, 156 + 10);
            var stack = new Stack<(string, int, int)>();
            stack.Push(("", rootLba, rootSize));
            while (stack.Count > 0)
            {
                var (path, lba, size) = stack.Pop();
                foreach (var e in ReadDir(path, lba, size))
                {
                    _entries.Add(e);
                    if (e.IsDirectory) stack.Push((e.Path, e.Lba, e.Size));
                }
            }
            _entries.Sort((a, b) => a.Lba.CompareTo(b.Lba));
        }

        /// <summary>Exact path lookup, case-insensitive ("/POTTER.DAT").</summary>
        public DiscEntry Find(string path)
        {
            foreach (var e in _entries)
                if (string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }

        /// <summary>The raw 2352-byte sector.</summary>
        public byte[] ReadRawSector(long lba)
        {
            lock (_s)
            {
                _s.Position = lba * SectorSize;
                ReadExactly(_s, _sector, 0, SectorSize);
                return (byte[])_sector.Clone();
            }
        }

        /// <summary>n Form-1 sectors of user data (2048 bytes each).</summary>
        public byte[] ReadUser(long lba, int n)
        {
            var o = new byte[n * UserSize];
            ReadUser(lba, 0, o, 0, o.Length);
            return o;
        }

        /// <summary>Reads <paramref name="count"/> bytes of Form-1 user data starting <paramref name="byteOffset"/> bytes after sector <paramref name="lba"/>.</summary>
        public void ReadUser(long lba, long byteOffset, byte[] dst, int dstOffset, int count)
        {
            lock (_s)
            {
                long sec = lba + byteOffset / UserSize;
                int inSec = (int)(byteOffset % UserSize);
                while (count > 0)
                {
                    _s.Position = sec * SectorSize;
                    ReadExactly(_s, _sector, 0, SectorSize);
                    int n = Math.Min(UserSize - inSec, count);
                    Buffer.BlockCopy(_sector, UserOffset + inSec, dst, dstOffset, n);
                    dstOffset += n; count -= n; inSec = 0; sec++;
                }
            }
        }

        /// <summary>A Form-1 file's bytes.</summary>
        public byte[] ReadFile(DiscEntry e)
        {
            if (e.IsForm2) throw new InvalidOperationException(e.Path + " is a Form 2 / XA file: use ReadRaw2336");
            var o = new byte[e.Size];
            ReadUser(e.Lba, 0, o, 0, e.Size);
            return o;
        }

        /// <summary>Raw 2336-byte sectors (subheader + data, sector bytes 16..2352) of an XA/STR file.</summary>
        public byte[] ReadRaw2336(DiscEntry e)
        {
            int n = (e.Size + UserSize - 1) / UserSize;
            var o = new byte[n * 2336];
            for (int i = 0; i < n; i++) Buffer.BlockCopy(ReadRawSector(e.Lba + i), 16, o, i * 2336, 2336);
            return o;
        }

        IEnumerable<DiscEntry> ReadDir(string path, int lba, int size)
        {
            var data = ReadUser(lba, (size + UserSize - 1) / UserSize);
            int pos = 0;
            while (pos < size)
            {
                int len = data[pos];
                if (len == 0) { pos = (pos / UserSize + 1) * UserSize; continue; }
                int r = pos;
                pos += len;
                int extLba = BitConverter.ToInt32(data, r + 2), extSize = BitConverter.ToInt32(data, r + 10);
                int flags = data[r + 25], nlen = data[r + 32];
                if (nlen == 1 && (data[r + 33] == 0 || data[r + 33] == 1)) continue;
                string name = Encoding.ASCII.GetString(data, r + 33, nlen);
                int semi = name.IndexOf(';');
                if (semi >= 0) name = name.Substring(0, semi);
                int su = r + 33 + nlen + (1 - nlen % 2);
                int? xa = null;
                if (r + len - su >= 14 && data[su + 6] == 'X' && data[su + 7] == 'A') xa = (data[su + 4] << 8) | data[su + 5];
                var e = new DiscEntry
                {
                    Path = path + "/" + name, Name = name, Lba = extLba, Size = extSize,
                    IsDirectory = (flags & 2) != 0, XaAttributes = xa,
                };
                if (!e.IsDirectory)
                {
                    int x = xa ?? 0;
                    e.IsForm2 = (x & 0x7000) != 0;
                    if (!e.IsForm2 && e.Size > 0) e.IsForm2 = (ReadRawSector(e.Lba)[18] & 0x20) != 0; // subheader submode Form 2 bit
                }
                yield return e;
            }
        }

        static void ReadExactly(Stream s, byte[] b, int o, int n)
        {
            while (n > 0)
            {
                int k = s.Read(b, o, n);
                if (k <= 0) throw new EndOfStreamException();
                o += k; n -= k;
            }
        }

        public void Dispose() => _s.Dispose();
    }
}
