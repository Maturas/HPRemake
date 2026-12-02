using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Textures
{
    /// <summary>One FMipmap. The pixel bytes stay in the package buffer (<see cref="Source"/> at <see cref="DataOffset"/>).</summary>
    public sealed class Mipmap
    {
        public byte[] Source { get; }
        /// <summary>Absolute offset of the pixel data in the package file.</summary>
        public int DataOffset { get; }
        public int DataLength { get; }
        public int USize { get; }
        public int VSize { get; }
        public byte UBits { get; }
        public byte VBits { get; }
        /// <summary>Lazy-array skip offset (v&gt;=63), -1 when absent (v61).</summary>
        public int SkipOffset { get; }

        public Mipmap(byte[] source, int dataOffset, int dataLength, int uSize, int vSize, byte uBits, byte vBits, int skipOffset)
        {
            Source = source;
            DataOffset = dataOffset;
            DataLength = dataLength;
            USize = uSize;
            VSize = vSize;
            UBits = uBits;
            VBits = vBits;
            SkipOffset = skipOffset;
        }

        public bool IsEmpty => DataLength == 0;

        /// <summary>Copy of the pixel bytes (P8: one palette index per pixel, row-major).</summary>
        public byte[] GetData()
        {
            var b = new byte[DataLength];
            Buffer.BlockCopy(Source, DataOffset, b, 0, DataLength);
            return b;
        }

        /// <summary>
        /// TArray&lt;FMipmap&gt;: compact count, then per mip
        /// [INT SkipOffset, v&gt;=63] + compact byte count + bytes + INT USize + INT VSize + BYTE UBits + BYTE VBits.
        /// The skip INT is the absolute file offset of the end of the byte data (TLazyArray); v61 has none.
        /// // Engine.dll!0x121a20 (TArray&lt;FMipmap&gt; serialiser called twice by UTexture::Serialize Engine.dll!0x1217f0),
        /// docs/analysis/HP1.md §3 "Texture mips"; e.g. HP_Skins.utx Skin.DUMB_SKIN03 @56634, v61 Detail.utx paint1 @15597.
        /// Same layout in UE2 v99..v129 (tools/hp3/textures.py).
        /// </summary>
        public static List<Mipmap> ReadArray(Package pkg, UReader r)
        {
            int n = r.Index();
            if (n < 0 || n > 16) throw new UFormatException($"bad mip count {n} at 0x{r.Position - 1:X}");
            var list = new List<Mipmap>(n);
            for (int i = 0; i < n; i++)
            {
                int skip = pkg.Version >= 63 ? r.I32() : -1;
                int len = r.Index();
                int off = r.Position;
                r.Skip(len);
                if (skip > 0 && skip != r.Position) // 0 tolerated like tools/hp3/textures.py; every HP1 mip has a real offset
                    throw new UFormatException($"mip skip offset {skip} != data end {r.Position}");
                int u = r.I32(), v = r.I32();
                byte ub = r.U8(), vb = r.U8();
                list.Add(new Mipmap(pkg.Data, off, len, u, v, ub, vb, skip));
            }
            return list;
        }
    }
}
