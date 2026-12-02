using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Psx.Formats.Wad
{
    public struct WadChunk
    {
        public string Magic;
        public int Offset; // data offset in the WAD file
        public int Size;
    }

    /// <summary>
    /// Level WAD container (HP1/HP2 PS1). Port of tools/ps1/wad.py `chunks`; layout read from the loader
    /// (HP1 EURO1.GAM!0x17754, HP2 !0x17644): u32 total (= file size + 0x800), then chunks
    /// { char magic[4]; u32 size; data } in the order XSPT, XSPS, FINU, XSPL, XSPD, TROP, then ' DNE' whose size
    /// field is the length of the sector-aligned stream area that follows.
    /// </summary>
    public sealed class WadFile
    {
        public readonly string Name;
        public readonly byte[] Data;
        public readonly Dictionary<string, WadChunk> Chunks = new Dictionary<string, WadChunk>();
        public int StreamOffset { get; private set; }
        public int StreamSize { get; private set; }

        Xspt _xspt; Xsps _xsps; Xspd _xspd;

        public WadFile(string name, byte[] data)
        {
            Name = name;
            Data = data;
            int o = 4;
            while (o + 8 <= data.Length)
            {
                string m = Encoding.ASCII.GetString(data, o, 4);
                int sz = BitConverter.ToInt32(data, o + 4);
                Chunks[m] = new WadChunk { Magic = m, Offset = o + 8, Size = sz };
                o += 8 + sz;
                if (m == " DNE")
                {
                    // the ' DNE' size is the stream-area length; the area starts at the next 2048 boundary after the header
                    Chunks[m] = new WadChunk { Magic = m, Offset = o - sz, Size = sz };
                    int start = (o - sz + 2047) / 2048 * 2048;
                    StreamOffset = start;
                    StreamSize = data.Length - start;
                    break;
                }
            }
        }

        public bool Has(string magic) => Chunks.ContainsKey(magic);
        public WadChunk this[string magic] => Chunks.TryGetValue(magic, out var c) ? c : throw new InvalidDataException(Name + ": no " + magic + " chunk");

        public Xspt Textures => _xspt ?? (_xspt = new Xspt(Data, this["XSPT"].Offset));
        public Xsps Sounds => _xsps ?? (_xsps = new Xsps(Data, this["XSPS"].Offset));
        /// <summary>Level data; the XSPS flags decide whether an ambience block is present.</summary>
        public Xspd Level => _xspd ?? (_xspd = new Xspd(Data, this["XSPD"].Offset, this["XSPD"].Size, Sounds.Flags));
    }
}
