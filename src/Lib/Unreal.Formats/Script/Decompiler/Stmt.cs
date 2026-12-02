using System.Collections.Generic;
using System.Text;

namespace Unreal.Formats.Script.Decompiler
{
    public enum StmtKind
    {
        /// <summary>Expression statement (assignment, call); <see cref="Stmt.Text"/>.</summary>
        Expr,
        If, While, For, DoUntil, Switch, ForEach,
        /// <summary>State-code label "Name:".</summary>
        Label,
        /// <summary>Unstructured jump left over (fallback): "goto Lxxxx"; counted in <see cref="FunctionDecompiler.Fallbacks"/>.</summary>
        Goto,
        Break, Continue, Return, Stop,
        /// <summary>Text the structurer could not place (printed as a comment).</summary>
        Comment,
    }

    /// <summary>One structured statement of a decompiled function or state body.</summary>
    public sealed class Stmt
    {
        public StmtKind Kind;
        /// <summary>Expression text / condition / label / return value / foreach iterator call / switch value.</summary>
        public string Text;
        /// <summary>For: init and step expressions.</summary>
        public string Init, Step;
        public List<Stmt> Body, Else;
        public List<SwitchCase> Cases;
        /// <summary>In-memory bytecode offset of the first token.</summary>
        public int Offset;

        public override string ToString()
        {
            var sb = new StringBuilder();
            StmtWriter.Write(sb, new List<Stmt> { this }, 0);
            return sb.ToString();
        }
    }

    public sealed class SwitchCase
    {
        /// <summary>Case value text; null for default.</summary>
        public string Value;
        public List<Stmt> Body = new List<Stmt>();
    }

    /// <summary>Prints statements as UnrealScript (tabs, K&amp;R-free Unreal brace style).</summary>
    public static class StmtWriter
    {
        public static void Write(StringBuilder sb, List<Stmt> list, int depth)
        {
            foreach (var s in list) WriteOne(sb, s, depth);
        }

        static void Line(StringBuilder sb, int depth, string text) => sb.Append('\t', depth).Append(text).Append('\n');

        static void Block(StringBuilder sb, List<Stmt> body, int depth)
        {
            Line(sb, depth, "{");
            Write(sb, body, depth + 1);
            Line(sb, depth, "}");
        }

        static void WriteOne(StringBuilder sb, Stmt s, int depth)
        {
            switch (s.Kind)
            {
                case StmtKind.Expr: Line(sb, depth, s.Text + ";"); break;
                case StmtKind.Label: Line(sb, depth > 0 ? depth - 1 : 0, s.Text + ":"); break;
                case StmtKind.Goto: Line(sb, depth, "goto " + s.Text + ";"); break;
                case StmtKind.Break: Line(sb, depth, "break;"); break;
                case StmtKind.Continue: Line(sb, depth, "continue;"); break;
                case StmtKind.Stop: Line(sb, depth, "stop;"); break;
                case StmtKind.Return: Line(sb, depth, s.Text == null ? "return;" : "return " + s.Text + ";"); break;
                case StmtKind.Comment: Line(sb, depth, "// " + s.Text); break;
                case StmtKind.If:
                {
                    Line(sb, depth, "if ( " + s.Text + " )");
                    Block(sb, s.Body, depth);
                    var els = s.Else;
                    while (els != null && els.Count > 0)
                    {
                        // else-if chain: the else block is exactly one if statement.
                        if (els.Count == 1 && els[0].Kind == StmtKind.If)
                        {
                            Line(sb, depth, "else if ( " + els[0].Text + " )");
                            Block(sb, els[0].Body, depth);
                            els = els[0].Else;
                            continue;
                        }
                        Line(sb, depth, "else");
                        Block(sb, els, depth);
                        break;
                    }
                    break;
                }
                case StmtKind.While:
                    Line(sb, depth, "while ( " + s.Text + " )");
                    Block(sb, s.Body, depth);
                    break;
                case StmtKind.For:
                    Line(sb, depth, "for ( " + s.Init + "; " + s.Text + "; " + s.Step + " )");
                    Block(sb, s.Body, depth);
                    break;
                case StmtKind.DoUntil:
                    Line(sb, depth, "do");
                    Block(sb, s.Body, depth);
                    Line(sb, depth, "until ( " + s.Text + " );");
                    break;
                case StmtKind.ForEach:
                    Line(sb, depth, "foreach " + s.Text);
                    Block(sb, s.Body, depth);
                    break;
                case StmtKind.Switch:
                    Line(sb, depth, "switch ( " + s.Text + " )");
                    Line(sb, depth, "{");
                    foreach (var c in s.Cases)
                    {
                        Line(sb, depth + 1, c.Value == null ? "default:" : "case " + c.Value + ":");
                        Write(sb, c.Body, depth + 2);
                    }
                    Line(sb, depth, "}");
                    break;
            }
        }
    }
}
