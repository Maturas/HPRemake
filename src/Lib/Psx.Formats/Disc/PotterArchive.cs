using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Psx.Formats.Disc
{
    public struct ArchiveEntry
    {
        public string Name;
        public int Size;
        public int Offset; // into POTTER.DAT, 2048-aligned
        public override string ToString() => Name + " " + Size + " @" + Offset.ToString("X");
    }

    /// <summary>
    /// POTTER.DIR / POTTER.DAT archive (HP1 and HP2 PS1). Port of tools/ps1/potter_dir.py.
    /// DIR: u32 count; count x { char name[12] (NUL padded); u32 size; u32 offset }.
    /// Files are read straight from the disc image (no extraction).
    /// </summary>
    public sealed class PotterArchive
    {
        readonly PsxDisc _disc;
        readonly DiscEntry _dat;
        public readonly List<ArchiveEntry> Entries = new List<ArchiveEntry>();
        readonly Dictionary<string, int> _byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public PotterArchive(PsxDisc disc)
        {
            _disc = disc;
            var dir = disc.Find("/POTTER.DIR") ?? throw new FileNotFoundException("POTTER.DIR not on disc");
            _dat = disc.Find("/POTTER.DAT") ?? throw new FileNotFoundException("POTTER.DAT not on disc");
            var d = disc.ReadFile(dir);
            int n = BitConverter.ToInt32(d, 0);
            if (4 + n * 20 != d.Length) throw new InvalidDataException("POTTER.DIR size mismatch");
            for (int i = 0; i < n; i++)
            {
                int p = 4 + i * 20, len = 0;
                while (len < 12 && d[p + len] != 0) len++;
                var e = new ArchiveEntry { Name = Encoding.ASCII.GetString(d, p, len), Size = BitConverter.ToInt32(d, p + 12), Offset = BitConverter.ToInt32(d, p + 16) };
                _byName[e.Name] = Entries.Count;
                Entries.Add(e);
            }
        }

        public bool Contains(string name) => _byName.ContainsKey(name);

        public ArchiveEntry Get(string name) =>
            _byName.TryGetValue(name, out int i) ? Entries[i] : throw new FileNotFoundException(name + " not in POTTER.DIR");

        public byte[] Read(string name) => Read(Get(name));

        public byte[] Read(ArchiveEntry e)
        {
            var o = new byte[e.Size];
            _disc.ReadUser(_dat.Lba, e.Offset, o, 0, e.Size);
            return o;
        }

        /// <summary>
        /// Level WAD names (T?L?M???.WAD, T?I?M???.WAD), distinct and sorted. HP2's directory lists T1L1M002.WAD and
        /// T1L5M006.WAD twice (entries 267/272 and 308/309, same sizes, different offsets: probably copies placed for
        /// seek time). Lookups by name return the last entry, like the tools' extraction (which copy the game reads is uncertain).
        /// </summary>
        public List<string> LevelWads()
        {
            var o = new List<string>();
            foreach (var e in Entries)
                if (e.Name.Length == 12 && e.Name[0] == 'T' && e.Name.EndsWith(".WAD", StringComparison.OrdinalIgnoreCase) && !o.Contains(e.Name)) o.Add(e.Name);
            o.Sort(StringComparer.Ordinal);
            return o;
        }
    }
}
