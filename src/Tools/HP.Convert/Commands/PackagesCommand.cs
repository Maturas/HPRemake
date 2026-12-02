using System;
using System.IO;
using System.Linq;
using Unreal.Formats.Core;

namespace HP.Convert.Commands
{
    /// <summary>Opens every package file and writes packages.csv (version, licensee, table sizes).</summary>
    public sealed class PackagesCommand : ICommand
    {
        public string Name => "packages";
        public string Description => "open every package; packages.csv with versions and table sizes";
        public int Order => 0;

        public int Run(ConvertContext ctx)
        {
            int ok = 0, failed = 0;
            using var csv = new StreamWriter(Path.Combine(ctx.OutDir, "packages.csv"));
            csv.WriteLine("file,name,version,licensee,names,imports,exports");
            foreach (var file in ctx.Game.Packages.AllPackageFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var p = Package.Load(file);
                    csv.WriteLine($"{Path.GetRelativePath(ctx.Game.Root, file)},{p.Name},{p.Version},{p.Licensee},{p.Names.Count},{p.Imports.Count},{p.Exports.Count}");
                    ok++;
                }
                catch (Exception ex)
                {
                    ctx.Fail(file, ex);
                    failed++;
                }
            }
            ctx.Log($"{ok} packages opened, {failed} failed");
            return failed;
        }
    }
}
