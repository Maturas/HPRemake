using System;
using System.Collections.Generic;
using System.IO;

namespace Unreal.Formats.Core
{
    public sealed class ImportEntry
    {
        public string ClassPackage;
        public string ClassName;
        /// <summary>Outer object reference (0 = top level).</summary>
        public int Outer;
        public string Name;
    }

    public sealed class ExportEntry
    {
        /// <summary>0-based position in the export table; the object reference is Index + 1.</summary>
        public int Index;
        public int ClassRef;
        public int SuperRef;
        public int Outer;
        public string Name;
        public uint Flags;
        public int SerialSize;
        public int SerialOffset;

        // Filled after the table is read.
        public string ClassName;
        public string Path;

        public int Ref => Index + 1;
        public bool HasStack => (Flags & ObjectFlags.HasStack) != 0;
        public override string ToString() => $"{ClassName} {Path}";
    }

    public static class ObjectFlags
    {
        public const uint Public = 0x00000004;
        public const uint Native = 0x04000000;
        /// <summary>RF_HasStack: the object body starts with an FStateFrame.</summary>
        public const uint HasStack = 0x02000000;
    }

    /// <summary>
    /// One Unreal package file (.u/.unr/.utx/.uax/.umx/.usx/.ukx), v61..v129.
    /// Verified on HP1 (v61-v76), HP2 (v61-v79) and HP3 (v99-v129); see docs/analysis.
    /// </summary>
    public sealed class Package
    {
        public const uint Tag = 0x9E2A83C1;

        public string FilePath { get; }
        /// <summary>Package name used for import resolution (file name without extension, e.g. "AllDialog" for AllDialog.eng_uax).</summary>
        public string Name { get; }
        public byte[] Data { get; }
        public int Version { get; private set; }
        public int Licensee { get; private set; }
        public uint PackageFlags { get; private set; }
        public byte[] Guid { get; private set; } = Array.Empty<byte>();

        public List<string> Names { get; } = new List<string>();
        public List<uint> NameFlags { get; } = new List<uint>();
        public List<ImportEntry> Imports { get; } = new List<ImportEntry>();
        public List<ExportEntry> Exports { get; } = new List<ExportEntry>();

        Dictionary<string, ExportEntry> _byPath;

        Package(string filePath, string name, byte[] data)
        {
            FilePath = filePath;
            Name = name;
            Data = data;
        }

        public static Package Load(string path) => Load(path, PackageNameFromFile(path));

        public static Package Load(string path, string name) => Parse(File.ReadAllBytes(path), path, name);

        /// <summary>"AllDialog.eng_uax" → "AllDialog"; "Lev_Tut1.unr" → "Lev_Tut1".</summary>
        public static string PackageNameFromFile(string path)
        {
            string f = System.IO.Path.GetFileName(path);
            int dot = f.IndexOf('.');
            return dot < 0 ? f : f.Substring(0, dot);
        }

        public static Package Parse(byte[] data, string path, string name)
        {
            var p = new Package(path, name, data);
            p.ReadTables();
            return p;
        }

        void ReadTables()
        {
            var r = new UReader(Data);
            uint tag = r.U32();
            if (tag != Tag) throw new UFormatException($"{FilePath}: not an Unreal package (tag 0x{tag:X8})");
            Version = r.U16();
            Licensee = r.U16();
            PackageFlags = r.U32();
            int nameCount = r.I32(), nameOffset = r.I32();
            int exportCount = r.I32(), exportOffset = r.I32();
            int importCount = r.I32(), importOffset = r.I32();
            if (Version >= 68) Guid = r.Bytes(16);
            // Generations (v>=68) / heritage table (older) are not needed by any reader.

            r.Position = nameOffset;
            for (int i = 0; i < nameCount; i++)
            {
                Names.Add(Version >= 64 ? r.FString() : r.CString());
                NameFlags.Add(r.U32());
            }

            r.Position = importOffset;
            for (int i = 0; i < importCount; i++)
            {
                var imp = new ImportEntry
                {
                    ClassPackage = NameAt(r.Index()),
                    ClassName = NameAt(r.Index()),
                    Outer = r.I32(),
                    Name = NameAt(r.Index()),
                };
                Imports.Add(imp);
            }

            r.Position = exportOffset;
            for (int i = 0; i < exportCount; i++)
            {
                var e = new ExportEntry
                {
                    Index = i,
                    ClassRef = r.Index(),
                    SuperRef = r.Index(),
                    Outer = r.I32(),
                    Name = NameAt(r.Index()),
                    Flags = r.U32(),
                };
                e.SerialSize = r.Index();
                e.SerialOffset = e.SerialSize > 0 ? r.Index() : 0;
                Exports.Add(e);
            }

            foreach (var e in Exports)
            {
                e.ClassName = e.ClassRef == 0 ? "Class" : ObjectName(e.ClassRef);
                e.Path = ObjectPath(e.Ref);
            }
        }

        public string NameAt(int index) =>
            index >= 0 && index < Names.Count ? Names[index] : throw new UFormatException($"{FilePath}: bad name index {index}");

        /// <summary>Name of an object reference (&gt;0 export, &lt;0 import, 0 = None).</summary>
        public string ObjectName(int objRef)
        {
            if (objRef > 0) return Exports[objRef - 1].Name;
            if (objRef < 0) return Imports[-objRef - 1].Name;
            return "None";
        }

        public int OuterOf(int objRef) => objRef > 0 ? Exports[objRef - 1].Outer : objRef < 0 ? Imports[-objRef - 1].Outer : 0;

        /// <summary>Dotted path without the package name, e.g. "Harry.PlayerWalking.ProcessMove".</summary>
        public string ObjectPath(int objRef)
        {
            var parts = new List<string>();
            for (int guard = 0; objRef != 0 && guard < 64; guard++)
            {
                parts.Add(ObjectName(objRef));
                objRef = OuterOf(objRef);
            }
            parts.Reverse();
            return string.Join(".", parts);
        }

        /// <summary>Class name of the object an import or export reference points to.</summary>
        public string ClassNameOf(int objRef) =>
            objRef > 0 ? Exports[objRef - 1].ClassName : objRef < 0 ? Imports[-objRef - 1].ClassName : "None";

        public ExportEntry Export(int objRef) => objRef > 0 ? Exports[objRef - 1] : null;
        public ImportEntry Import(int objRef) => objRef < 0 ? Imports[-objRef - 1] : null;

        /// <summary>Finds an export by dotted path (case-insensitive); falls back to the first export with that name.</summary>
        public ExportEntry FindExport(string path, string className = null)
        {
            // Built into a local and published once complete: packages are shared between threads (parallel tests,
            // loader threads), and filling the shared field in place let two threads corrupt it.
            var byPath = _byPath;
            if (byPath == null)
            {
                byPath = new Dictionary<string, ExportEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in Exports)
                {
                    string key = e.ClassName + ":" + e.Path;
                    if (!byPath.ContainsKey(key)) byPath[key] = e;
                    if (!byPath.ContainsKey(e.Path)) byPath[e.Path] = e;
                }
                _byPath = byPath;
            }
            if (className != null)
            {
                if (byPath.TryGetValue(className + ":" + path, out var ce)) return ce;
            }
            else if (byPath.TryGetValue(path, out var pe)) return pe;

            foreach (var e in Exports)
                if (string.Equals(e.Name, path, StringComparison.OrdinalIgnoreCase) &&
                    (className == null || string.Equals(e.ClassName, className, StringComparison.OrdinalIgnoreCase)))
                    return e;
            return null;
        }

        public IEnumerable<ExportEntry> ExportsOfClass(string className)
        {
            foreach (var e in Exports)
                if (string.Equals(e.ClassName, className, StringComparison.OrdinalIgnoreCase))
                    yield return e;
        }

        /// <summary>Reader limited to one export's serialised bytes, positioned at its start.</summary>
        public UReader ReaderFor(ExportEntry e) => new UReader(Data, e.SerialOffset, e.SerialOffset + e.SerialSize);

        public override string ToString() => $"{Name} v{Version}/{Licensee}";
    }
}
