using System;
using System.Collections.Generic;
using System.IO;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script
{
    /// <summary>One script class known to a <see cref="ClassRegistry"/>.</summary>
    public sealed class ScriptClass
    {
        public string Name => Export.Name;
        public Package Package { get; internal set; }
        public ExportEntry Export { get; internal set; }
        public UClass Object { get; internal set; }
        /// <summary>Resolved superclass (null for Object, or when the super's package is missing).</summary>
        public ScriptClass Super { get; internal set; }
        /// <summary>Superclass name as referenced (also set when unresolved); "" for the root.</summary>
        public string SuperName { get; internal set; } = "";
        /// <summary>Own property declarations in Children (= declaration) order.</summary>
        public List<PropertyDecl> Properties { get; } = new List<PropertyDecl>();
        /// <summary>Structs declared in this class, by name (struct names are only unique per class; HP1.md §3).</summary>
        public Dictionary<string, ScriptStruct> Structs { get; } = new Dictionary<string, ScriptStruct>(StringComparer.OrdinalIgnoreCase);
        public List<UEnum> Enums { get; } = new List<UEnum>();
        /// <summary>"Package.Name".</summary>
        public string FullName => Package.Name + "." + Name;

        /// <summary>This class, then its superclasses (most derived first).</summary>
        public IEnumerable<ScriptClass> Chain()
        {
            int guard = 0;
            for (var c = this; c != null && guard < 256; c = c.Super, guard++) yield return c;
        }

        public bool IsA(string className)
        {
            foreach (var c in Chain())
                if (string.Equals(c.Name, className, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public override string ToString() => FullName;
    }

    /// <summary>One script struct (UStruct export of class "Struct").</summary>
    public sealed class ScriptStruct
    {
        public string Name => Export.Name;
        public Package Package { get; internal set; }
        public ExportEntry Export { get; internal set; }
        public UStruct Object { get; internal set; }
        /// <summary>Class the struct is declared in (null if the outer is not a class).</summary>
        public ScriptClass Owner { get; internal set; }
        public ScriptStruct Super { get; internal set; }
        /// <summary>Own fields in Children order.</summary>
        public List<PropertyDecl> Fields { get; } = new List<PropertyDecl>();
        public string FullName => Package.Name + "." + Export.Path;

        /// <summary>
        /// Fields in SerializeBin order: own fields, then the super-struct's (TFieldIterator order, Core.dll!0x29550
        /// UStruct::SerializeBin), as tools/hp1/defaults.py struct_fields.
        /// </summary>
        public IEnumerable<PropertyDecl> AllFields()
        {
            int guard = 0;
            for (var s = this; s != null && guard < 64; s = s.Super, guard++)
                foreach (var f in s.Fields) yield return f;
        }

        public override string ToString() => FullName;
    }

    /// <summary>A property declaration with its type references resolved across packages.</summary>
    public sealed class PropertyDecl
    {
        public UProperty Property { get; internal set; }
        public string Name { get; internal set; }
        public PropertyKind Kind { get; internal set; }
        public int ArrayDim { get; internal set; } = 1;
        public uint Flags { get; internal set; }
        public string Category { get; internal set; }
        /// <summary>Byte: enum name and entries (null for a plain byte).</summary>
        public string EnumName { get; internal set; }
        public IReadOnlyList<string> EnumValues { get; internal set; }
        /// <summary>Struct: resolved struct (null if unresolved) and its name.</summary>
        public ScriptStruct Struct { get; internal set; }
        public string StructName { get; internal set; }
        /// <summary>Object/Class: PropertyClass name; Class: MetaClass name.</summary>
        public string ClassName { get; internal set; }
        public string MetaClassName { get; internal set; }
        /// <summary>Array/FixedArray: element declaration.</summary>
        public PropertyDecl Inner { get; internal set; }
        /// <summary>FixedArray: element count.</summary>
        public int Count { get; internal set; }
        /// <summary>Class that declares the property (for a struct field: the struct's owner class), may be null.</summary>
        public ScriptClass OwnerClass { get; internal set; }
        /// <summary>Name of the declaring class or struct.</summary>
        public string OwnerName { get; internal set; }

        /// <summary>UnrealScript type text: int, float, byte, EPhysics, vector, class&lt;Actor&gt;, array&lt;int&gt; ...</summary>
        public string TypeText
        {
            get
            {
                switch (Kind)
                {
                    case PropertyKind.Byte: return EnumName ?? "byte";
                    case PropertyKind.Int: return "int";
                    case PropertyKind.Bool: return "bool";
                    case PropertyKind.Float: return "float";
                    case PropertyKind.Name: return "name";
                    case PropertyKind.Str: return "string";
                    case PropertyKind.String: return "string[fixed]";
                    case PropertyKind.Object: return ClassName ?? "Object";
                    case PropertyKind.Class: return "class<" + (MetaClassName ?? "Object") + ">";
                    case PropertyKind.Struct: return StructName ?? "struct";
                    case PropertyKind.Array: return "array<" + (Inner?.TypeText ?? "?") + ">";
                    case PropertyKind.FixedArray: return (Inner?.TypeText ?? "?") + "[" + Count + "]";
                    case PropertyKind.Delegate:
                    {
                        // UE2 compiler-generated "__F__Delegate" holder of `delegate F(...)`.
                        string n = Name ?? "";
                        if (n.StartsWith("__", StringComparison.Ordinal) && n.EndsWith("__Delegate", StringComparison.Ordinal) && n.Length > 12)
                            return "delegate<" + n.Substring(2, n.Length - 12) + ">";
                        return "delegate";
                    }
                    default: return Kind.ToString();
                }
            }
        }

        public override string ToString() => $"{TypeText} {OwnerName}.{Name}" + (ArrayDim > 1 ? $"[{ArrayDim}]" : "");
    }

    /// <summary>
    /// Cross-package registry of script classes, structs, enums and property declarations (port of
    /// tools/hp1/defaults.py Registry, with references resolved through <see cref="PackageSet"/> instead of by name).
    /// Also decodes tagged property lists against the declarations (see the other part of this class).
    /// </summary>
    public sealed partial class ClassRegistry
    {
        public PackageSet Packages { get; }
        /// <summary>Script packages in load order (System *.u sorted by file name, like the Python tools).</summary>
        public IReadOnlyList<Package> ScriptPackages => _packages;
        public IReadOnlyList<ScriptClass> Classes => _classList;
        /// <summary>Problems met while building (unresolved supers, unreadable fields). Empty on HP1.</summary>
        public List<string> Warnings { get; } = new List<string>();

        readonly List<Package> _packages = new List<Package>();
        readonly List<ScriptClass> _classList = new List<ScriptClass>();
        readonly Dictionary<ExportEntry, ScriptClass> _classByExport = new Dictionary<ExportEntry, ScriptClass>();
        readonly Dictionary<string, ScriptClass> _classByName = new Dictionary<string, ScriptClass>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, ScriptClass> _classByFullName = new Dictionary<string, ScriptClass>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<ExportEntry, ScriptStruct> _structByExport = new Dictionary<ExportEntry, ScriptStruct>();
        readonly Dictionary<string, ScriptStruct> _structByName = new Dictionary<string, ScriptStruct>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, UEnum> _enumByName = new Dictionary<string, UEnum>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<Package, UField[]> _fieldCache = new Dictionary<Package, UField[]>();
        readonly Dictionary<ExportEntry, PropertyDecl> _declCache = new Dictionary<ExportEntry, PropertyDecl>();
        Dictionary<int, UFunction> _natives;

        /// <summary>Builds the registry from the named script packages of <paramref name="packages"/>.</summary>
        public ClassRegistry(PackageSet packages, IEnumerable<string> scriptPackageNames)
        {
            Packages = packages;
            foreach (var name in scriptPackageNames)
            {
                var p = packages.Get(name);
                if (p == null) { Warnings.Add($"package {name} not found"); continue; }
                _packages.Add(p);
            }
            Build();
        }

        /// <summary>Registry over every System\*.u of the game (HP1: 29 packages, 1247 classes).</summary>
        public static ClassRegistry Load(GameData game) => new ClassRegistry(game.Packages, SystemScriptPackages(game));

        /// <summary>Names of the System\*.u packages, sorted ordinally by file name (as Python's sorted(glob)).</summary>
        public static List<string> SystemScriptPackages(GameData game)
        {
            string sys = game.SystemDir;
            var files = new List<string>();
            if (sys == null) return files;
            // Directory enumeration may preserve the caller's separators; compare canonical Windows paths.
            string systemDir = Path.GetFullPath(sys);
            foreach (var f in game.Packages.AllPackageFiles)
                if (string.Equals(Path.GetExtension(f), ".u", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.GetDirectoryName(Path.GetFullPath(f)), systemDir, StringComparison.OrdinalIgnoreCase))
                    files.Add(Path.GetFileName(f));
            files.Sort(StringComparer.Ordinal);
            return files.ConvertAll(Package.PackageNameFromFile);
        }

        // ------------------------------------------------------------------------------------------------
        // Field access

        /// <summary>Reads (and caches) a script field export; throws on malformed data.</summary>
        public UField Field(Package pkg, ExportEntry e)
        {
            if (!_fieldCache.TryGetValue(pkg, out var arr))
            {
                arr = new UField[pkg.Exports.Count];
                _fieldCache[pkg] = arr;
            }
            return arr[e.Index] ??= ScriptObjectReader.Read(pkg, e);
        }

        /// <summary>Resolves an object reference of <paramref name="pkg"/> to its defining export (across packages).</summary>
        public bool Resolve(Package pkg, int objRef, out Package defPkg, out ExportEntry export)
        {
            if (Packages != null) return Packages.Resolve(pkg, objRef, out defPkg, out export);
            defPkg = objRef > 0 ? pkg : null;
            export = objRef > 0 ? pkg.Exports[objRef - 1] : null;
            return objRef > 0;
        }

        /// <summary>Field object an object reference points to, or null when it cannot be resolved.</summary>
        public UField FieldRef(Package pkg, int objRef)
        {
            if (objRef == 0 || !Resolve(pkg, objRef, out var dp, out var de)) return null;
            return ScriptObjectReader.IsScriptField(de.ClassName) ? Field(dp, de) : null;
        }

        /// <summary>Children linked list of a struct/state/class (Children → Next ...).</summary>
        public IEnumerable<UField> ChildrenOf(UStruct s)
        {
            int guard = 0;
            var pkg = s.Package;
            for (int r = s.Children; r != 0 && guard < 100000; guard++)
            {
                var f = FieldRef(pkg, r);
                if (f == null) yield break;
                yield return f;
                pkg = f.Package;
                r = f.Next;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Build

        void Build()
        {
            // Pass 1: classes and structs of every package.
            foreach (var pkg in _packages)
            {
                foreach (var e in pkg.Exports)
                {
                    if (e.ClassName != "Class" && e.ClassName != "Struct" && e.ClassName != "Enum") continue;
                    try { Field(pkg, e); }
                    catch (UFormatException ex)
                    {
                        Warnings.Add($"{pkg.Name}.{e.Path} ({e.ClassName}): {ex.Message}");
                        continue;
                    }
                    if (e.ClassName == "Class")
                    {
                        var c = new ScriptClass { Package = pkg, Export = e, Object = (UClass)Field(pkg, e) };
                        _classByExport[e] = c;
                        _classList.Add(c);
                        if (!_classByName.ContainsKey(e.Name)) _classByName[e.Name] = c;
                        _classByFullName[pkg.Name + "." + e.Name] = c;
                    }
                    else if (e.ClassName == "Struct")
                    {
                        var s = new ScriptStruct { Package = pkg, Export = e, Object = (UStruct)Field(pkg, e) };
                        _structByExport[e] = s;
                        if (!_structByName.ContainsKey(e.Name)) _structByName[e.Name] = s;
                    }
                    else if (e.ClassName == "Enum")
                    {
                        if (!_enumByName.ContainsKey(e.Name)) _enumByName[e.Name] = (UEnum)Field(pkg, e);
                    }
                }
            }
            // Pass 2: supers, struct owners, enums per class.
            foreach (var c in _classList)
            {
                int sup = c.Object.SuperField;
                if (sup == 0) continue;
                c.SuperName = c.Package.ObjectName(sup);
                c.Super = ResolveClass(c.Package, sup) ?? FindClass(c.SuperName);
                if (c.Super == null) Warnings.Add($"{c.FullName}: superclass {c.Package.ObjectPath(sup)} not resolved");
            }
            foreach (var s in _structByExport.Values)
            {
                s.Owner = OwnerClass(s.Package, s.Export);
                if (s.Owner != null && !s.Owner.Structs.ContainsKey(s.Name)) s.Owner.Structs[s.Name] = s;
                if (s.Object.SuperField != 0)
                {
                    if (Resolve(s.Package, s.Object.SuperField, out var dp, out var de) && _structByExport.TryGetValue(de, out var ss))
                        s.Super = ss;
                    else Warnings.Add($"{s.FullName}: super struct {s.Package.ObjectPath(s.Object.SuperField)} not resolved");
                }
            }
            foreach (var pkg in _packages)
                foreach (var e in pkg.Exports)
                    if (e.ClassName == "Enum" && _fieldCache.TryGetValue(pkg, out var cached) && cached[e.Index] is UEnum en)
                        OwnerClass(pkg, e)?.Enums.Add(en);
            // Pass 3: property declarations (needs structs/enums resolved).
            foreach (var s in _structByExport.Values)
                CollectProperties(s.Object, s.Fields, s.Owner, s.Name);
            foreach (var c in _classList)
                CollectProperties(c.Object, c.Properties, c, c.Name);
        }

        void CollectProperties(UStruct owner, List<PropertyDecl> into, ScriptClass cls, string ownerName)
        {
            try
            {
                foreach (var f in ChildrenOf(owner))
                    if (f is UProperty p) into.Add(Decl(p, cls, ownerName));
            }
            catch (UFormatException ex)
            {
                Warnings.Add($"{owner.FullPath}: children: {ex.Message}");
            }
        }

        ScriptClass OwnerClass(Package pkg, ExportEntry e)
        {
            int guard = 0;
            for (int o = e.Outer; o > 0 && guard < 64; guard++)
            {
                var oe = pkg.Exports[o - 1];
                if (oe.ClassName == "Class") return _classByExport.TryGetValue(oe, out var c) ? c : null;
                o = oe.Outer;
            }
            return null;
        }

        /// <summary>
        /// Declaration of any property export (class variable, struct field, function parameter/local/return value),
        /// with its type references resolved like class properties. Owner = the declaring class.
        /// </summary>
        public PropertyDecl DeclOf(UProperty p) =>
            Decl(p, OwnerClass(p.Package, p.Export), p.Export.Outer > 0 ? p.Package.ObjectName(p.Export.Outer) : "");

        /// <summary>Property children of a function/state/struct (parameters, return value, locals) in declaration order.</summary>
        public List<PropertyDecl> PropertiesOf(UStruct s)
        {
            var list = new List<PropertyDecl>();
            foreach (var f in ChildrenOf(s))
                if (f is UProperty p) list.Add(DeclOf(p));
            return list;
        }

        PropertyDecl Decl(UProperty p, ScriptClass owner, string ownerName)
        {
            if (_declCache.TryGetValue(p.Export, out var d)) return d;
            d = new PropertyDecl
            {
                Property = p, Name = p.Name, Kind = p.PropertyKind, ArrayDim = p.ArrayDim, Flags = p.PropertyFlags,
                Category = p.Category, OwnerClass = owner, OwnerName = ownerName,
            };
            _declCache[p.Export] = d;
            var pkg = p.Package;
            switch (p.PropertyKind)
            {
                case PropertyKind.Byte:
                    if (p.Enum != 0)
                    {
                        d.EnumName = pkg.ObjectName(p.Enum);
                        var en = FieldRef(pkg, p.Enum) as UEnum ?? FindEnum(d.EnumName);
                        d.EnumValues = en?.Names;
                    }
                    break;
                case PropertyKind.Object:
                    d.ClassName = p.PropertyClass != 0 ? pkg.ObjectName(p.PropertyClass) : null;
                    break;
                case PropertyKind.Class:
                    d.ClassName = p.PropertyClass != 0 ? pkg.ObjectName(p.PropertyClass) : null;
                    d.MetaClassName = p.MetaClass != 0 ? pkg.ObjectName(p.MetaClass) : null;
                    break;
                case PropertyKind.Struct:
                    d.StructName = p.Struct != 0 ? pkg.ObjectName(p.Struct) : null;
                    if (p.Struct != 0 && Resolve(pkg, p.Struct, out _, out var se) && _structByExport.TryGetValue(se, out var ss))
                        d.Struct = ss;
                    else
                    {
                        d.Struct = FindStruct(d.StructName, owner);
                        if (d.Struct == null) Warnings.Add($"{p.FullPath}: struct {d.StructName} not resolved");
                    }
                    break;
                case PropertyKind.Array:
                case PropertyKind.FixedArray:
                    if (FieldRef(pkg, p.Inner) is UProperty ip)
                    {
                        d.Inner = Decl(ip, owner, ownerName);
                        d.Inner.ArrayDim = 1;
                    }
                    else Warnings.Add($"{p.FullPath}: inner property not resolved");
                    d.Count = p.Count;
                    break;
            }
            return d;
        }

        // ------------------------------------------------------------------------------------------------
        // Lookups

        /// <summary>Class by name; when two packages define the same name (HP1: 3 classes in HPModels and HProps),
        /// the first package in load order wins (as tools/hp1/defaults.py).</summary>
        public ScriptClass FindClass(string name) =>
            name != null && _classByName.TryGetValue(name, out var c) ? c : null;

        public ScriptClass FindClass(string packageName, string name) =>
            _classByFullName.TryGetValue(packageName + "." + name, out var c) ? c : null;

        /// <summary>Class that a class reference of <paramref name="pkg"/> points to (e.g. an export's ClassRef).</summary>
        public ScriptClass ResolveClass(Package pkg, int classRef)
        {
            if (classRef == 0) return null;
            if (Resolve(pkg, classRef, out _, out var e) && _classByExport.TryGetValue(e, out var c)) return c;
            return null;
        }

        /// <summary>Class of an object export (placed actor, Gesture, ...), resolved through its ClassRef.</summary>
        public ScriptClass ClassOf(Package pkg, ExportEntry e) =>
            ResolveClass(pkg, e.ClassRef) ?? FindClass(e.ClassName);

        public ScriptClass ClassOf(ExportEntry classExport) =>
            _classByExport.TryGetValue(classExport, out var c) ? c : null;

        /// <summary>Struct by name, searched through <paramref name="scope"/>'s class chain first, then globally.</summary>
        public ScriptStruct FindStruct(string name, ScriptClass scope = null)
        {
            if (name == null) return null;
            if (scope != null)
                foreach (var c in scope.Chain())
                    if (c.Structs.TryGetValue(name, out var s)) return s;
            return _structByName.TryGetValue(name, out var g) ? g : null;
        }

        public UEnum FindEnum(string name) => name != null && _enumByName.TryGetValue(name, out var e) ? e : null;

        /// <summary>Property declaration by name through the class chain (most derived first).</summary>
        public PropertyDecl FindProperty(ScriptClass cls, string name)
        {
            if (cls == null) return null;
            foreach (var c in cls.Chain())
                foreach (var p in c.Properties)
                    if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        /// <summary>
        /// Native function by iNative (first Function export with that index over the script packages in load
        /// order). Used by the disassembler to print native calls and operators.
        /// </summary>
        public UFunction NativeFunction(int index)
        {
            if (_natives == null)
            {
                var map = new Dictionary<int, UFunction>();
                foreach (var pkg in _packages)
                    foreach (var e in pkg.Exports)
                    {
                        if (e.ClassName != "Function") continue;
                        UFunction f;
                        try { f = (UFunction)Field(pkg, e); }
                        catch (UFormatException) { continue; }
                        if (f.NativeIndex != 0 && !map.ContainsKey(f.NativeIndex)) map[f.NativeIndex] = f;
                    }
                _natives = map;
            }
            return _natives.TryGetValue(index, out var fn) ? fn : null;
        }
    }
}
