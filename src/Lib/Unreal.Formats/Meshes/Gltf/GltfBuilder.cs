using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Unreal.Formats.Meshes.Gltf
{
    /// <summary>
    /// Builds a glTF 2.0 document with one binary buffer and writes it as .glb (glTF 2.0 spec §4.4: 12-byte header,
    /// JSON chunk padded with spaces, BIN chunk padded with zeros, all 4-byte aligned).
    /// Every accessor records min/max; buffer views are 4-byte aligned; <see cref="Validate"/> re-checks the
    /// structural rules before writing.
    /// </summary>
    public sealed class GltfBuilder
    {
        public const int Float = 5126, UnsignedShort = 5123, UnsignedInt = 5125, UnsignedByte = 5121;
        public const int ArrayBuffer = 34962, ElementArrayBuffer = 34963;

        readonly MemoryStream _bin = new MemoryStream();
        public readonly JArr BufferViews = new JArr();
        public readonly JArr Accessors = new JArr();
        public readonly JArr Nodes = new JArr();
        public readonly JArr Meshes = new JArr();
        public readonly JArr Materials = new JArr();
        public readonly JArr Textures = new JArr();
        public readonly JArr Images = new JArr();
        public readonly JArr Samplers = new JArr();
        public readonly JArr Skins = new JArr();
        public readonly JArr Animations = new JArr();
        public readonly JArr SceneNodes = new JArr();
        public JObj AssetExtras;
        public JObj SceneExtras;

        // Bookkeeping for Validate(): (view, byteOffset, count, elementBytes)
        readonly List<(int View, int Offset, int Count, int ElemBytes)> _accessorSpans = new List<(int, int, int, int)>();
        readonly List<(int Offset, int Length)> _views = new List<(int, int)>();

        // Small accessors (animation keys) are packed into one shared bufferView, created in BuildJson().
        readonly MemoryStream _pack = new MemoryStream();
        readonly List<(JObj Accessor, int Span)> _packed = new List<(JObj, int)>();
        bool _built;

        public int AddNode(JObj node)
        {
            Nodes.Add(node);
            return Nodes.Count - 1;
        }

        public int AddBufferView(byte[] data, int? target)
        {
            while (_bin.Length % 4 != 0) _bin.WriteByte(0);
            int offset = (int)_bin.Length;
            _bin.Write(data, 0, data.Length);
            var v = new JObj().Add("buffer", 0).Add("byteOffset", offset).Add("byteLength", data.Length).Add("target", target);
            BufferViews.Add(v);
            _views.Add((offset, data.Length));
            return BufferViews.Count - 1;
        }

        int AddAccessor(int view, int componentType, int count, string type, int elemBytes, object min, object max, bool normalized = false)
        {
            var a = new JObj().Add("bufferView", view).Add("componentType", componentType);
            if (normalized) a.Add("normalized", true);
            a.Add("count", count).Add("type", type).Add("min", min).Add("max", max);
            Accessors.Add(a);
            _accessorSpans.Add((view, 0, count, elemBytes));
            return Accessors.Count - 1;
        }

        static byte[] Bytes(float[] f)
        {
            var b = new byte[f.Length * 4];
            Buffer.BlockCopy(f, 0, b, 0, b.Length);
            if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("big-endian host");
            return b;
        }

        /// <summary>Float accessor of <paramref name="components"/>-wide elements (SCALAR/VEC2/VEC3/VEC4/MAT4).</summary>
        public int FloatAccessor(float[] data, int components, int? target = null, bool minMax = true)
        {
            if (data.Length % components != 0) throw new ArgumentException("data length is not a multiple of the component count");
            int count = data.Length / components;
            JArr min = null, max = null;
            if (minMax && count > 0)
            {
                var mn = new float[components];
                var mx = new float[components];
                for (int c = 0; c < components; c++) { mn[c] = float.MaxValue; mx[c] = float.MinValue; }
                for (int i = 0; i < data.Length; i++)
                {
                    float v = data[i];
                    if (float.IsNaN(v) || float.IsInfinity(v)) throw new ArgumentException("non-finite value in accessor data");
                    int c = i % components;
                    if (v < mn[c]) mn[c] = v;
                    if (v > mx[c]) mx[c] = v;
                }
                min = new JArr();
                max = new JArr();
                for (int c = 0; c < components; c++) { min.Add(mn[c]); max.Add(mx[c]); }
            }
            int view = AddBufferView(Bytes(data), target);
            return AddAccessor(view, Float, count, TypeName(components), components * 4, min, max);
        }

        /// <summary>Float accessor stored in the shared packed bufferView (no target; used for animation samplers).</summary>
        public int PackedFloatAccessor(float[] data, int components)
        {
            if (_built) throw new InvalidOperationException("document already built");
            int count = data.Length / components;
            var mn = new float[components];
            var mx = new float[components];
            for (int c = 0; c < components; c++) { mn[c] = float.MaxValue; mx[c] = float.MinValue; }
            for (int i = 0; i < data.Length; i++)
            {
                float v = data[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) throw new ArgumentException("non-finite value in accessor data");
                int c = i % components;
                if (v < mn[c]) mn[c] = v;
                if (v > mx[c]) mx[c] = v;
            }
            var min = new JArr();
            var max = new JArr();
            for (int c = 0; c < components; c++) { min.Add(mn[c]); max.Add(mx[c]); }
            int offset = (int)_pack.Length;
            var bytes = Bytes(data);
            _pack.Write(bytes, 0, bytes.Length);
            var a = new JObj().Add("byteOffset", offset).Add("componentType", Float).Add("count", count)
                .Add("type", TypeName(components)).Add("min", min).Add("max", max);
            Accessors.Add(a);
            _accessorSpans.Add((-1, offset, count, components * 4));
            _packed.Add((a, _accessorSpans.Count - 1));
            return Accessors.Count - 1;
        }

        public int UShortAccessor(ushort[] data, int components, int? target)
        {
            int count = data.Length / components;
            var b = new byte[data.Length * 2];
            Buffer.BlockCopy(data, 0, b, 0, b.Length);
            var mn = new int[components];
            var mx = new int[components];
            for (int c = 0; c < components; c++) { mn[c] = int.MaxValue; mx[c] = int.MinValue; }
            for (int i = 0; i < data.Length; i++)
            {
                int c = i % components;
                mn[c] = Math.Min(mn[c], data[i]);
                mx[c] = Math.Max(mx[c], data[i]);
            }
            JArr min = null, max = null;
            if (count > 0)
            {
                min = new JArr();
                max = new JArr();
                for (int c = 0; c < components; c++) { min.Add(mn[c]); max.Add(mx[c]); }
            }
            int view = AddBufferView(b, target);
            return AddAccessor(view, UnsignedShort, count, TypeName(components), components * 2, min, max);
        }

        /// <summary>Triangle indices: UNSIGNED_SHORT when every index fits, else UNSIGNED_INT.</summary>
        public int IndexAccessor(int[] indices)
        {
            int maxIdx = 0;
            foreach (int i in indices) maxIdx = Math.Max(maxIdx, i);
            if (maxIdx < 65535)
            {
                var u = new ushort[indices.Length];
                for (int i = 0; i < u.Length; i++) u[i] = (ushort)indices[i];
                return UShortAccessor(u, 1, ElementArrayBuffer);
            }
            var b = new byte[indices.Length * 4];
            Buffer.BlockCopy(indices, 0, b, 0, b.Length);
            int min = int.MaxValue;
            foreach (int i in indices) min = Math.Min(min, i);
            int view = AddBufferView(b, ElementArrayBuffer);
            return AddAccessor(view, UnsignedInt, indices.Length, "SCALAR", 4,
                indices.Length > 0 ? new JArr { min } : null, indices.Length > 0 ? new JArr { maxIdx } : null);
        }

        static string TypeName(int components) => components switch
        {
            1 => "SCALAR",
            2 => "VEC2",
            3 => "VEC3",
            4 => "VEC4",
            16 => "MAT4",
            _ => throw new ArgumentException($"unsupported component count {components}"),
        };

        public JObj BuildJson()
        {
            if (!_built && _packed.Count > 0)
            {
                int view = AddBufferView(_pack.ToArray(), null);
                foreach (var (acc, span) in _packed)
                {
                    acc.Add("bufferView", view);
                    var s = _accessorSpans[span];
                    _accessorSpans[span] = (view, s.Offset, s.Count, s.ElemBytes);
                }
            }
            _built = true;
            var asset = new JObj().Add("version", "2.0").Add("generator", "HPRemake Unreal.Formats.Meshes").Add("extras", AssetExtras);
            var root = new JObj()
                .Add("asset", asset)
                .Add("scene", 0)
                .Add("scenes", new JArr { new JObj().Add("nodes", SceneNodes).Add("extras", SceneExtras) })
                .Add("nodes", Nodes);
            if (Meshes.Count > 0) root.Add("meshes", Meshes);
            if (Materials.Count > 0) root.Add("materials", Materials);
            if (Textures.Count > 0) root.Add("textures", Textures);
            if (Images.Count > 0) root.Add("images", Images);
            if (Samplers.Count > 0) root.Add("samplers", Samplers);
            if (Skins.Count > 0) root.Add("skins", Skins);
            if (Animations.Count > 0) root.Add("animations", Animations);
            root.Add("accessors", Accessors).Add("bufferViews", BufferViews);
            while (_bin.Length % 4 != 0) _bin.WriteByte(0);
            root.Add("buffers", new JArr { new JObj().Add("byteLength", (int)_bin.Length) });
            return root;
        }

        /// <summary>Structural self-check (accessor/bufferView bounds and alignment). Returns a list of problems (empty = ok).</summary>
        public List<string> Validate()
        {
            var errs = new List<string>();
            long binLen = _bin.Length;
            for (int i = 0; i < _views.Count; i++)
            {
                var (off, len) = _views[i];
                if (off % 4 != 0) errs.Add($"bufferView {i} offset {off} not 4-aligned");
                if (off + len > binLen) errs.Add($"bufferView {i} [{off},{off + len}) exceeds buffer {binLen}");
            }
            for (int i = 0; i < _accessorSpans.Count; i++)
            {
                var (view, off, count, elem) = _accessorSpans[i];
                if (view < 0 || view >= _views.Count) { errs.Add($"accessor {i} bad view {view}"); continue; }
                if (off % 4 != 0) errs.Add($"accessor {i} offset {off} not 4-aligned");
                if (off + (long)count * elem > _views[view].Length) errs.Add($"accessor {i} overruns bufferView {view}");
            }
            return errs;
        }

        /// <summary>Writes the .glb container (glTF 2.0 §4.4).</summary>
        public byte[] ToGlb()
        {
            var json = BuildJson();
            var errs = Validate();
            if (errs.Count > 0) throw new InvalidOperationException("glTF self-check failed: " + string.Join("; ", errs));
            byte[] jsonBytes = Encoding.UTF8.GetBytes(JsonText.Serialize(json));
            int jsonPadded = (jsonBytes.Length + 3) & ~3;
            byte[] bin = _bin.ToArray();
            int binPadded = (bin.Length + 3) & ~3;
            int total = 12 + 8 + jsonPadded + (bin.Length > 0 ? 8 + binPadded : 0);
            using var ms = new MemoryStream(total);
            using var w = new BinaryWriter(ms);
            w.Write(0x46546C67u); // "glTF"
            w.Write(2u);
            w.Write((uint)total);
            w.Write((uint)jsonPadded);
            w.Write(0x4E4F534Au); // "JSON"
            w.Write(jsonBytes);
            for (int i = jsonBytes.Length; i < jsonPadded; i++) w.Write((byte)0x20);
            if (bin.Length > 0)
            {
                w.Write((uint)binPadded);
                w.Write(0x004E4942u); // "BIN\0"
                w.Write(bin);
                for (int i = bin.Length; i < binPadded; i++) w.Write((byte)0);
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
