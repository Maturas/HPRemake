using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Unreal.Formats.Script.Decompiler
{
    /// <summary>A lexical token of UnrealScript text.</summary>
    public struct SrcTok
    {
        public char Kind; // i = identifier, n = number, s = string, q = name/object literal, p = punctuation
        public string Text;
        public override string ToString() => Text;
    }

    /// <summary>
    /// Statement-level view of UnrealScript bodies, used to compare decompiled code with original source:
    /// splits a class source into function / state-code bodies and a body into "items" (one per simple statement
    /// plus one per control header: <c>if c</c>, <c>while c</c>, <c>for</c> = init + <c>while c</c> + step,
    /// <c>until c</c>, <c>switch v</c>, <c>case v</c>, <c>foreach call</c>, labels). Items are normalised:
    /// comments, whitespace, parentheses, casts and <c>self.</c> removed, identifiers lower-cased, numbers
    /// canonical, consts and enum names replaced by their values, object literals reduced to the object name.
    /// The same code splits and normalises both sides, so the decompiler is judged on the text it prints.
    /// </summary>
    public sealed class SourceStatements
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        static readonly HashSet<string> Casts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "int", "float", "byte", "bool", "string", "name", "vector", "rotator" };
        static readonly HashSet<string> FunctionWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "function", "event", "operator", "preoperator", "postoperator", "delegate" };

        readonly Dictionary<string, string> _consts;
        readonly Dictionary<string, int> _enums;
        /// <summary>Consts visible in the class being compared (class chain, most derived first); checked before the global table.</summary>
        public Dictionary<string, string> ScopeConsts { get; set; }

        /// <summary>Consts of a class and its superclasses (most derived wins).</summary>
        public static Dictionary<string, string> ClassConsts(ClassRegistry reg, ScriptClass cls)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cls.Chain())
                foreach (var e in c.Package.Exports)
                {
                    if (e.ClassName != "Const" || e.Outer != c.Export.Ref || map.ContainsKey(e.Name)) continue;
                    try { if (reg.Field(c.Package, e) is UConst k) map[k.Name] = (k.Value ?? "").Trim(); }
                    catch (Core.UFormatException) { }
                }
            return map;
        }

        /// <summary>Enum type names ("EInputKey"): "EInputKey.IK_Enter" is the value alone.</summary>
        public HashSet<string> EnumTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Static array dimension by property name (unique names only): ArrayCount(X) is a compile-time constant.</summary>
        public Dictionary<string, int> ArrayDims { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <param name="consts">Const name → value text (lower-case keys).</param>
        /// <param name="enumValues">Enum value name → index (lower-case keys).</param>
        public SourceStatements(Dictionary<string, string> consts, Dictionary<string, int> enumValues)
        {
            _consts = new Dictionary<string, string>(consts ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            _enums = new Dictionary<string, int>(enumValues ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Global const and enum tables of a registry; names defined twice with different values are dropped.</summary>
        /// <param name="scope">Packages whose consts/enums are visible (null = all script packages).</param>
        public static SourceStatements FromRegistry(ClassRegistry reg, ICollection<Core.Package> scope = null)
        {
            var consts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var badC = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var enums = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var badE = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pkg in reg.ScriptPackages)
            {
                if (scope != null && !scope.Contains(pkg)) continue;
                foreach (var e in pkg.Exports)
                {
                    if (e.ClassName != "Const" && e.ClassName != "Enum") continue;
                    UField f;
                    try { f = reg.Field(pkg, e); }
                    catch (Core.UFormatException) { continue; }
                    if (f is UConst k)
                    {
                        string v = (k.Value ?? "").Trim();
                        if (consts.TryGetValue(k.Name, out var old) && old != v) badC.Add(k.Name);
                        else consts[k.Name] = v;
                    }
                    else if (f is UEnum en)
                        for (int i = 0; i < en.Names.Count; i++)
                        {
                            if (enums.TryGetValue(en.Names[i], out int oi) && oi != i) badE.Add(en.Names[i]);
                            else enums[en.Names[i]] = i;
                        }
                }
            }
            foreach (var b in badC) consts.Remove(b);
            foreach (var b in badE) enums.Remove(b);
            var ss = new SourceStatements(consts, enums);
            var badD = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pkg in reg.ScriptPackages)
                foreach (var e in pkg.Exports)
                {
                    if (e.ClassName == "Enum") ss.EnumTypes.Add(e.Name);
                    if (!e.ClassName.EndsWith("Property", StringComparison.Ordinal)) continue;
                    UProperty p;
                    try { p = reg.Field(pkg, e) as UProperty; }
                    catch (Core.UFormatException) { continue; }
                    if (p == null || p.ArrayDim <= 1) continue;
                    if (ss.ArrayDims.TryGetValue(p.Name, out int old) && old != p.ArrayDim) badD.Add(p.Name);
                    else ss.ArrayDims[p.Name] = p.ArrayDim;
                }
            foreach (var b in badD) ss.ArrayDims.Remove(b);
            return ss;
        }

        // ------------------------------------------------------------------------------------------------
        // Lexer

        static readonly string[] MultiOps =
            { ">>>", "==", "!=", "<=", ">=", "&&", "||", "^^", "++", "--", "+=", "-=", "*=", "/=", "$=", "@=", "<<", ">>", "**", "~=" };

        public static List<SrcTok> Lex(string text)
        {
            var list = new List<SrcTok>();
            int n = text.Length, i = 0;
            bool lineStart = true;
            while (i < n)
            {
                char c = text[i];
                if (c == '\n') { lineStart = true; i++; continue; }
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (lineStart && c == '#') { while (i < n && text[i] != '\n') i++; continue; } // #exec directives
                lineStart = false;
                if (c == '/' && i + 1 < n && text[i + 1] == '/') { while (i < n && text[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < n && text[i + 1] == '*')
                {
                    int e = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = e < 0 ? n : e + 2;
                    continue;
                }
                if (c == '"')
                {
                    var sb = new StringBuilder();
                    i++;
                    while (i < n && text[i] != '"')
                    {
                        if (text[i] == '\\' && i + 1 < n) { sb.Append(text[i + 1]); i += 2; continue; }
                        if (text[i] == '\n') break;
                        sb.Append(text[i++]);
                    }
                    i++;
                    list.Add(new SrcTok { Kind = 's', Text = sb.ToString() });
                    continue;
                }
                if (c == '\'')
                {
                    int e = text.IndexOf('\'', i + 1);
                    int nl = text.IndexOf('\n', i + 1);
                    if (e < 0 || (nl >= 0 && nl < e)) { i++; continue; }
                    list.Add(new SrcTok { Kind = 'q', Text = text.Substring(i + 1, e - i - 1).Trim() });
                    i = e + 1;
                    continue;
                }
                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(text[i + 1])))
                {
                    int s = i;
                    if (c == '0' && i + 1 < n && (text[i + 1] == 'x' || text[i + 1] == 'X'))
                    {
                        i += 2;
                        while (i < n && Uri.IsHexDigit(text[i])) i++;
                    }
                    else
                    {
                        while (i < n && (char.IsDigit(text[i]) || text[i] == '.')) i++;
                        if (i < n && (text[i] == 'e' || text[i] == 'E') && i + 1 < n && (char.IsDigit(text[i + 1]) || text[i + 1] == '-' || text[i + 1] == '+'))
                        {
                            i += 2;
                            while (i < n && char.IsDigit(text[i])) i++;
                        }
                        if (i < n && (text[i] == 'f' || text[i] == 'F')) i++;
                    }
                    list.Add(new SrcTok { Kind = 'n', Text = text.Substring(s, i - s) });
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    int s = i;
                    while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    list.Add(new SrcTok { Kind = 'i', Text = text.Substring(s, i - s) });
                    continue;
                }
                string op = null;
                foreach (var m in MultiOps)
                    if (string.CompareOrdinal(text, i, m, 0, m.Length) == 0) { op = m; break; }
                op = op ?? c.ToString();
                list.Add(new SrcTok { Kind = 'p', Text = op });
                i += op.Length;
            }
            return list;
        }

        // ------------------------------------------------------------------------------------------------
        // Class source → bodies

        static bool Is(List<SrcTok> t, int i, string s) => i < t.Count && string.Equals(t[i].Text, s, StringComparison.OrdinalIgnoreCase) && t[i].Kind != 's' && t[i].Kind != 'q';

        static int Match(List<SrcTok> t, int open, string o, string c)
        {
            int depth = 0;
            for (int i = open; i < t.Count; i++)
            {
                if (t[i].Kind != 'p') continue;
                if (t[i].Text == o) depth++;
                else if (t[i].Text == c && --depth == 0) return i;
            }
            return t.Count - 1;
        }

        static int Skip(List<SrcTok> t, int i, string what)
        {
            while (i < t.Count && !Is(t, i, what)) i++;
            return i;
        }

        /// <summary>
        /// Bodies of a class source: key "Func", "State.Func" or "State.&lt;code&gt;" (lower-case) → body tokens
        /// (inside the braces). Native declarations without a body are left out.
        /// </summary>
        public static Dictionary<string, List<SrcTok>> Bodies(string source)
        {
            var t = Lex(source);
            var map = new Dictionary<string, List<SrcTok>>(StringComparer.OrdinalIgnoreCase);
            Scope(t, 0, t.Count, null, map);
            return map;
        }

        static void Scope(List<SrcTok> t, int from, int to, string state, Dictionary<string, List<SrcTok>> map)
        {
            int i = from;
            while (i < to)
            {
                if (Is(t, i, "{") || Is(t, i, "}") || Is(t, i, ";")) { i++; continue; }
                if (Is(t, i, "defaultproperties") || Is(t, i, "replication") || Is(t, i, "cpptext"))
                {
                    int o = Skip(t, i, "{");
                    i = Match(t, o, "{", "}") + 1;
                    continue;
                }
                if (state == null && (Is(t, i, "struct") || Is(t, i, "enum")))
                {
                    int o = Skip(t, i, "{");
                    int semi = Skip(t, i, ";");
                    i = semi < o ? semi + 1 : Match(t, o, "{", "}") + 1;
                    continue;
                }
                if (state != null && Is(t, i, "ignores")) { i = Skip(t, i, ";") + 1; continue; }
                // Declarations: scan modifiers up to a keyword.
                int j = i;
                while (j < to && t[j].Kind == 'i' && !FunctionWords.Contains(t[j].Text) && !Is(t, j, "state") &&
                       !Is(t, j, "var") && !Is(t, j, "const") && !Is(t, j, "class") && j - i < 8 &&
                       (Is(t, j, "static") || Is(t, j, "final") || Is(t, j, "simulated") || Is(t, j, "singular") ||
                        Is(t, j, "native") || Is(t, j, "latent") || Is(t, j, "iterator") || Is(t, j, "exec") || Is(t, j, "auto") ||
                        Is(t, j, "private") || Is(t, j, "protected") || Is(t, j, "public")))
                {
                    j++;
                    if (Is(t, j, "(")) j = Match(t, j, "(", ")") + 1; // native(123)
                }
                if (j < to && t[j].Kind == 'i' && FunctionWords.Contains(t[j].Text))
                {
                    int p = j + 1;
                    if (Is(t, p, "(")) p = Match(t, p, "(", ")") + 1; // operator(16)
                    int open = p;
                    while (open < to && !Is(t, open, "(")) open++;
                    string name = open - 1 > j ? t[open - 1].Text : "?";
                    int close = Match(t, open, "(", ")");
                    int k = close + 1;
                    if (Is(t, k, ";")) { i = k + 1; continue; }
                    while (k < to && !Is(t, k, "{") && !Is(t, k, ";")) k++;
                    if (Is(t, k, ";")) { i = k + 1; continue; }
                    int end = Match(t, k, "{", "}");
                    map[(state != null ? state + "." : "") + name] = t.GetRange(k + 1, end - k - 1);
                    i = end + 1;
                    continue;
                }
                if (state == null && j < to && Is(t, j, "state"))
                {
                    int p = j + 1;
                    if (Is(t, p, "(")) p = Match(t, p, "(", ")") + 1;
                    string name = p < to ? t[p].Text : "?";
                    int o = Skip(t, p, "{");
                    int end = Match(t, o, "{", "}");
                    Scope(t, o + 1, end, name, map);
                    i = end + 1;
                    continue;
                }
                if (state != null)
                {
                    // Everything else up to the state's closing brace is state code.
                    map[state + ".<code>"] = t.GetRange(i, to - i);
                    return;
                }
                i = Skip(t, i, ";") + 1;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Body → normalised items

        public List<string> Items(List<SrcTok> t) => Items(t, 0, t.Count);

        public List<string> Items(List<SrcTok> t, int from, int to)
        {
            var items = new List<string>();
            int i = from;
            while (i < to)
            {
                var k = t[i];
                if (k.Kind == 'p' && (k.Text == "{" || k.Text == "}" || k.Text == ";")) { i++; continue; }
                if (k.Kind == 'i')
                {
                    string w = k.Text.ToLowerInvariant();
                    switch (w)
                    {
                        case "local": i = Skip(t, i, ";") + 1; continue;
                        case "else": case "do": i++; continue;
                        case "if": case "while": case "switch": case "until":
                            if (Is(t, i + 1, "("))
                            {
                                int c = Match(t, i + 1, "(", ")");
                                items.Add(w + " " + Norm(t, i + 2, c));
                                i = c + 1;
                                continue;
                            }
                            break;
                        case "for":
                            if (Is(t, i + 1, "("))
                            {
                                int c = Match(t, i + 1, "(", ")");
                                var parts = SplitTop(t, i + 2, c, ";");
                                if (parts.Count == 3)
                                {
                                    if (parts[0].Item2 > parts[0].Item1) items.Add(Norm(t, parts[0].Item1, parts[0].Item2));
                                    items.Add("while " + Norm(t, parts[1].Item1, parts[1].Item2));
                                    if (parts[2].Item2 > parts[2].Item1) items.Add(Norm(t, parts[2].Item1, parts[2].Item2));
                                }
                                i = c + 1;
                                continue;
                            }
                            break;
                        case "foreach":
                        {
                            int o = i + 1;
                            while (o < to && !Is(t, o, "(")) o++;
                            int c = Match(t, o, "(", ")");
                            items.Add("foreach " + Norm(t, i + 1, c + 1));
                            i = c + 1;
                            continue;
                        }
                        case "case":
                        {
                            int c = i + 1;
                            while (c < to && !Is(t, c, ":")) c++;
                            items.Add("case " + Norm(t, i + 1, c));
                            i = c + 1;
                            continue;
                        }
                        case "default":
                            if (Is(t, i + 1, ":")) { items.Add("default"); i += 2; continue; }
                            break;
                    }
                    if (Is(t, i + 1, ":") && !Is(t, i + 2, ":"))
                    {
                        items.Add("label " + w);
                        i += 2;
                        continue;
                    }
                }
                // Simple statement up to ';' (or a closing brace) at parenthesis depth 0.
                int s = i, depth = 0;
                while (i < to)
                {
                    var x = t[i];
                    if (x.Kind == 'p')
                    {
                        if (x.Text == "(" || x.Text == "[") depth++;
                        else if (x.Text == ")" || x.Text == "]") depth--;
                        else if (depth <= 0 && (x.Text == ";" || x.Text == "}" || x.Text == "{")) break;
                    }
                    i++;
                }
                string item = Norm(t, s, i);
                if (item.Length > 0) items.Add(item);
            }
            return items;
        }

        static List<Tuple<int, int>> SplitTop(List<SrcTok> t, int from, int to, string sep)
        {
            var parts = new List<Tuple<int, int>>();
            int depth = 0, s = from;
            for (int i = from; i < to; i++)
            {
                if (t[i].Kind != 'p') continue;
                if (t[i].Text == "(" || t[i].Text == "[") depth++;
                else if (t[i].Text == ")" || t[i].Text == "]") depth--;
                else if (depth == 0 && t[i].Text == sep) { parts.Add(Tuple.Create(s, i)); s = i + 1; }
            }
            parts.Add(Tuple.Create(s, to));
            return parts;
        }

        /// <summary>Normalised text of tokens [from, to).</summary>
        public string Norm(List<SrcTok> t, int from, int to)
        {
            var o = new List<string>();
            for (int i = from; i < to; i++)
            {
                var k = t[i];
                switch (k.Kind)
                {
                    case 'i':
                    {
                        string w = k.Text.ToLowerInvariant();
                        if (w == "arraycount" && Is(t, i + 1, "("))
                        {
                            int c = Match(t, i + 1, "(", ")");
                            string last = c - 1 > i + 1 && t[c - 1].Kind == 'i' ? t[c - 1].Text : null;
                            if (last != null && ArrayDims.TryGetValue(last, out int dim)) { o.Add(dim.ToString(CI)); i = c; continue; }
                        }
                        if (EnumTypes.Contains(w) && Is(t, i + 1, ".") && i + 2 < t.Count && t[i + 2].Kind == 'i' && _enums.ContainsKey(t[i + 2].Text))
                        {
                            i++; // "EEnum.Value" → the value
                            continue;
                        }
                        if (Casts.Contains(w) && Is(t, i + 1, "(")) continue;
                        if (w == "self" && Is(t, i + 1, ".")) { i++; continue; }
                        // UE2 `static.F()` (call the class's own static function) compiles like `F()`.
                        if (w == "static" && Is(t, i + 1, ".") && (i == from || !Is(t, i - 1, "."))) { i++; continue; }
                        if (w == "super" && Is(t, i + 1, "("))
                        {
                            o.Add("super");
                            i = Match(t, i + 1, "(", ")");
                            continue;
                        }
                        if (!Is(t, i + 1, "(") && !(i > 0 && Is(t, i - 1, ".")) &&
                            (ScopeConsts != null && ScopeConsts.TryGetValue(w, out var cv) || _consts.TryGetValue(w, out cv)))
                        {
                            var ct = Lex(cv);
                            string norm = Norm(ct, 0, ct.Count);
                            if (norm.Length > 0) o.Add(norm);
                            continue;
                        }
                        if (_enums.TryGetValue(w, out int ev))
                        {
                            // "Obj.EnumValue" / "Obj.EEnum.Value" compile to the constant alone.
                            while (o.Count >= 2 && o[o.Count - 1] == "." && o[o.Count - 2].Length > 0 && char.IsLetter(o[o.Count - 2][0]))
                                o.RemoveRange(o.Count - 2, 2);
                            o.Add(ev.ToString(CI));
                            continue;
                        }
                        o.Add(w);
                        break;
                    }
                    case 'p':
                        if (k.Text == "(" || k.Text == ")") continue;
                        // Unary plus is a no-op the compiler drops.
                        if (k.Text == "+" && (i == from || Is(t, i - 1, "(") || Is(t, i - 1, ",") || Is(t, i - 1, "="))) continue;
                        // Unary minus on a number literal is the negative constant (`-32768` == `0xFFFF8000`).
                        if (k.Text == "-" && i + 1 < to && t[i + 1].Kind == 'n' && (i == from || (t[i - 1].Kind == 'p' && t[i - 1].Text != ")" && t[i - 1].Text != "]")))
                        {
                            string num = Canon(t[i + 1], null);
                            o.Add(num.StartsWith("-", StringComparison.Ordinal) ? num.Substring(1) : num == "0" ? "0" : "-" + num);
                            i++;
                            continue;
                        }
                        // KnowWonder named argument "[Name] value" after "(" or ",": the name is dropped.
                        if (k.Text == "[" && i > 0 && (Is(t, i - 1, "(") || Is(t, i - 1, ",")) && i + 2 < to && t[i + 1].Kind == 'i' && Is(t, i + 2, "]"))
                        {
                            i += 2;
                            continue;
                        }
                        // Empty argument slots: "f(a, , b)" and "f(a, [N] b)" both normalise to "f a , b".
                        if (k.Text == "," && (i + 1 >= to || Is(t, i + 1, ",") || Is(t, i + 1, ")") || (i > 0 && Is(t, i - 1, "(")))) continue;
                        o.Add(k.Text);
                        break;
                    case 'q':
                    {
                        // Object literal (class'X', Sound'Pkg.Group.Name'): the class word is dropped (source may name a
                        // base class, e.g. Mesh'X' for a SkeletalMesh), the path reduced to the object name.
                        var prev = i > 0 ? (SrcTok?)t[i - 1] : null;
                        if (prev.HasValue && prev.Value.Kind == 'i' && !IsOperatorWord(prev.Value.Text.ToLowerInvariant()) && o.Count > 0)
                        {
                            o.RemoveAt(o.Count - 1);
                            string v = k.Text.ToLowerInvariant();
                            int dot = v.LastIndexOf('.');
                            o.Add("'" + (dot >= 0 ? v.Substring(dot + 1) : v) + "'");
                            break;
                        }
                        o.Add(Canon(k, null));
                        break;
                    }
                    default:
                        o.Add(Canon(k, i > 0 ? (SrcTok?)t[i - 1] : null));
                        break;
                }
            }
            return string.Join(" ", o);
        }

        static string Canon(SrcTok k, SrcTok? prev)
        {
            switch (k.Kind)
            {
                case 'n':
                {
                    string s = k.Text;
                    double d;
                    if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!long.TryParse(s.Substring(2), NumberStyles.HexNumber, CI, out long h)) return s;
                        d = (int)h; // UnrealScript ints are 32-bit (0xFFFFFFFF = -1)
                    }
                    else if (!double.TryParse(s.TrimEnd('f', 'F'), NumberStyles.Float, CI, out d)) return s;
                    float f = (float)d;
                    if (f == Math.Floor(f) && Math.Abs(f) < 1e9) return ((long)f).ToString(CI);
                    return f.ToString("R", CI);
                }
                case 's': return "\"" + k.Text + "\"";
                case 'q':
                {
                    // Object literal (class'X', Sound'Pkg.Group.Name') → object name; name literal → lower-case.
                    bool obj = prev.HasValue && prev.Value.Kind == 'i' && !IsOperatorWord(prev.Value.Text.ToLowerInvariant());
                    string v = k.Text.ToLowerInvariant();
                    if (obj) { int dot = v.LastIndexOf('.'); if (dot >= 0) v = v.Substring(dot + 1); }
                    else if (v == "none") v = "";
                    return "'" + v + "'";
                }
                case 'i': return k.Text.ToLowerInvariant();
                default: return k.Text;
            }
        }

        static bool IsOperatorWord(string w) => w == "return" || w == "case" || w == "goto" || w == "dot" || w == "cross";
    }
}
