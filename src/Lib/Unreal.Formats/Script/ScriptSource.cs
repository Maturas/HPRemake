using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script
{
    /// <summary>One TextBuffer of a package and the object that owns it (usually a class).</summary>
    public sealed class ScriptTextEntry
    {
        /// <summary>Name of the outer object (the class for ScriptText).</summary>
        public string Owner;
        /// <summary>Export name of the buffer: "ScriptText" for class source, other names for misc texts.</summary>
        public string BufferName;
        public UTextBuffer Buffer;
        public bool IsClassSource => string.Equals(BufferName, "ScriptText", StringComparison.OrdinalIgnoreCase);
        /// <summary>True for HP2's stripped buffers (12-byte exports holding a single blank character).</summary>
        public bool IsStripped => string.IsNullOrWhiteSpace(Buffer.Text);
        /// <summary>Source with \r\n normalised to \n.</summary>
        public string Text => Buffer.Text.Replace("\r\n", "\n");
    }

    /// <summary>
    /// Embedded UnrealScript source (TextBuffer exports). HP1 ships the source of all 1259 classes
    /// (docs/analysis/HP1.md §4.1); HP2 keeps it only for Core/Editor/Engine (docs/analysis/HP2.md §4).
    /// Port of tools/hp1/srcdump.py.
    /// </summary>
    public static class ScriptSource
    {
        /// <summary>Every non-empty TextBuffer of a package with its owner name.</summary>
        public static List<ScriptTextEntry> ReadAll(Package pkg)
        {
            var list = new List<ScriptTextEntry>();
            foreach (var e in pkg.Exports)
            {
                if (e.ClassName != "TextBuffer" || e.SerialSize <= 0) continue;
                list.Add(new ScriptTextEntry
                {
                    Owner = pkg.ObjectName(e.Outer),
                    BufferName = e.Name,
                    Buffer = ScriptObjectReader.ReadTextBuffer(pkg, e),
                });
            }
            return list;
        }

        /// <summary>Source text of a class through its UStruct.ScriptText reference; null if absent or empty.</summary>
        public static string ClassSource(UClass cls)
        {
            var pkg = cls.Package;
            if (cls.ScriptText <= 0) return null;
            var e = pkg.Exports[cls.ScriptText - 1];
            if (e.SerialSize <= 0) return null;
            var t = ScriptObjectReader.ReadTextBuffer(pkg, e).Text;
            return string.IsNullOrWhiteSpace(t) ? null : t.Replace("\r\n", "\n");
        }
    }
}
