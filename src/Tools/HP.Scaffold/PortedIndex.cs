using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HP.Scaffold
{
    /// <summary>
    /// Members that hand-ported partial files (src/Lib/HP.Game.HP1/Ported/**) already declare, so the generator leaves
    /// them out of the .g.cs files (regeneration never overwrites or duplicates a hand port). A light C# scanner:
    /// namespaces, (nested) type declarations and, per type body, the first "identifier (" of each member declaration.
    /// Keys are "Namespace.Type[.Nested]" (no global::); members are case-sensitive C# names.
    /// </summary>
    public sealed class PortedIndex
    {
        readonly Dictionary<string, HashSet<string>> _members = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        readonly HashSet<string> _types = new HashSet<string>(StringComparer.Ordinal);

        public static readonly PortedIndex Empty = new PortedIndex();

        public bool HasMember(string typeFullName, string member) =>
            _members.TryGetValue(typeFullName, out var s) && s.Contains(member);

        public bool HasType(string typeFullName) => _types.Contains(typeFullName);

        /// <summary>The members a hand-ported type declares (empty when none); used by the HP1 coverage report.</summary>
        public IEnumerable<string> MembersOf(string typeFullName) =>
            _members.TryGetValue(typeFullName, out var s) ? (IEnumerable<string>)s : Array.Empty<string>();

        public IEnumerable<string> Types => _types;

        public static PortedIndex Scan(string dir)
        {
            var idx = new PortedIndex();
            if (dir == null || !Directory.Exists(dir)) return idx;
            var files = new List<string>(Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories));
            files.Sort(StringComparer.Ordinal);
            foreach (var f in files) idx.ScanSource(File.ReadAllText(f));
            return idx;
        }

        public void ScanSource(string src)
        {
            var toks = Tokenize(src);
            // scope stack: kind 'n' namespace, 't' type, 'b' block; name = full name for n/t
            var stack = new List<(char kind, string name)>();
            string pendingNs = null, pendingType = null;
            bool stmtHasMember = false;
            int bracketDepth = 0;
            for (int i = 0; i < toks.Count; i++)
            {
                string t = toks[i];
                if (t == "[") { bracketDepth++; continue; }
                if (t == "]") { if (bracketDepth > 0) bracketDepth--; continue; }
                if (bracketDepth > 0) continue;
                if (t == "namespace" && i + 1 < toks.Count)
                {
                    var sb = new StringBuilder();
                    int j = i + 1;
                    while (j < toks.Count && toks[j] != "{" && toks[j] != ";") sb.Append(toks[j++]);
                    pendingNs = sb.ToString();
                    i = j - 1;
                    continue;
                }
                if ((t == "class" || t == "struct" || t == "interface" || t == "enum" || t == "record") && i + 1 < toks.Count && IsIdent(toks[i + 1]))
                {
                    if (pendingType == null) pendingType = toks[i + 1];
                    continue;
                }
                if (t == "{")
                {
                    if (pendingNs != null)
                    {
                        string outer = CurrentNs(stack);
                        stack.Add(('n', outer.Length > 0 ? outer + "." + pendingNs : pendingNs));
                        pendingNs = null;
                    }
                    else if (pendingType != null)
                    {
                        string outer = CurrentScopeName(stack);
                        string full = outer.Length > 0 ? outer + "." + pendingType : pendingType;
                        _types.Add(full);
                        if (stack.Count > 0 && stack[stack.Count - 1].kind == 't') Add(stack[stack.Count - 1].name, pendingType);
                        stack.Add(('t', full));
                        pendingType = null;
                    }
                    else stack.Add(('b', null));
                    stmtHasMember = false;
                    continue;
                }
                if (t == "}")
                {
                    if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                    stmtHasMember = false;
                    pendingType = null;
                    continue;
                }
                if (t == ";")
                {
                    if (pendingNs != null) { stack.Add(('n', pendingNs)); pendingNs = null; }
                    stmtHasMember = false;
                    pendingType = null;
                    continue;
                }
                if (stack.Count > 0 && stack[stack.Count - 1].kind == 't' && !stmtHasMember && pendingType == null &&
                    IsIdent(t) && i + 1 < toks.Count && toks[i + 1] == "(" && (i == 0 || toks[i - 1] != "new"))
                {
                    Add(stack[stack.Count - 1].name, t);
                    stmtHasMember = true;
                }
                if (t == "=>" || t == "=") stmtHasMember = true; // expression bodies / initialisers are not declarations
            }
        }

        void Add(string type, string member)
        {
            if (!_members.TryGetValue(type, out var s)) _members[type] = s = new HashSet<string>(StringComparer.Ordinal);
            s.Add(member);
        }

        static string CurrentNs(List<(char kind, string name)> st)
        {
            for (int i = st.Count - 1; i >= 0; i--) if (st[i].kind == 'n') return st[i].name;
            return "";
        }

        static string CurrentScopeName(List<(char kind, string name)> st)
        {
            for (int i = st.Count - 1; i >= 0; i--) if (st[i].kind != 'b') return st[i].name;
            return "";
        }

        static bool IsIdent(string t) => t.Length > 0 && (char.IsLetter(t[0]) || t[0] == '_' || t[0] == '@');

        static List<string> Tokenize(string s)
        {
            var res = new List<string>();
            int i = 0, n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < n && s[i + 1] == '*') { i += 2; while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++; i += 2; continue; }
                if (c == '#') { while (i < n && s[i] != '\n') i++; continue; }
                if (c == '"' || (c == '@' && i + 1 < n && s[i + 1] == '"') || (c == '$' && i + 1 < n && (s[i + 1] == '"' || s[i + 1] == '@')))
                {
                    bool verbatim = c == '@' || (c == '$' && s[i + 1] == '@');
                    while (i < n && s[i] != '"') i++;
                    i++;
                    while (i < n)
                    {
                        if (!verbatim && s[i] == '\\') { i += 2; continue; }
                        if (s[i] == '"')
                        {
                            if (verbatim && i + 1 < n && s[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    res.Add("\"\"");
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < n && s[i] != '\'') { if (s[i] == '\\') i++; i++; }
                    i++;
                    res.Add("''");
                    continue;
                }
                if (char.IsLetterOrDigit(c) || c == '_' || c == '@')
                {
                    int st = i;
                    i++;
                    while (i < n && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    res.Add(s.Substring(st, i - st).TrimStart('@'));
                    continue;
                }
                if (c == '=' && i + 1 < n && s[i + 1] == '>') { res.Add("=>"); i += 2; continue; }
                if (c == '=' && i + 1 < n && s[i + 1] == '=') { res.Add("=="); i += 2; continue; }
                res.Add(c.ToString());
                i++;
            }
            return res;
        }
    }
}
