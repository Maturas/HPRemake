"""One-off: create the M2 projects (HP.Sim, HP.Game.HP1, HP.Scaffold, HP.Sim.Tests) and per-agent build dirs.
Usage: python -I tools/dev/setup_m2_projects.py <repo>/src
"""
import json
import os
import sys

src = sys.argv[1]
os.chdir(src)


def write(path, text):
    os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


# Per-agent obj/bin trees via the HP_AGENT environment variable.
p = "Directory.Build.props"
s = open(p, encoding="utf-8").read()
if "HP_AGENT" not in s:
    s = s.replace("build\\obj\\$(MSBuildProjectName)", "build\\obj\\$(HP_AGENT)\\$(MSBuildProjectName)")
    s = s.replace("build\\bin\\$(MSBuildProjectName)", "build\\bin\\$(HP_AGENT)\\$(MSBuildProjectName)")
    s = s.replace("can double as Unity packages. -->",
                  "can double as Unity packages.\n       Parallel agents set the environment variable HP_AGENT=<name> to get separate obj/bin trees. -->")
    write(p, s)

# Unreal.Formats without the Unity importer helpers (Content) when -p:ExcludeContent=true.
p = "Lib/Unreal.Formats.csproj"
s = open(p, encoding="utf-8").read()
if "ExcludeContent" not in s:
    line = '    <Compile Include="Unreal.Formats\\**\\*.cs" />\n'
    s = s.replace(line, line + "    <!-- -p:ExcludeContent=true builds without the Unity importer helpers (parallel agents). -->\n"
                  '    <Compile Remove="Unreal.Formats/Content/**/*.cs" Condition="\'$(ExcludeContent)\' == \'true\'" />\n')
    write(p, s)


def lib(name, refs, pkg, desc, asm_refs):
    items = "".join(f'    <ProjectReference Include="{r}" />\n' for r in refs)
    write(f"Lib/{name}.csproj", f"""<Project Sdk="Microsoft.NET.Sdk">
  <!-- {desc} Sources in {name}/ (also a Unity package). -->
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <RootNamespace>{name}</RootNamespace>
    <AssemblyName>{name}</AssemblyName>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="{name}/**/*.cs" />
  </ItemGroup>
  <ItemGroup>
{items}  </ItemGroup>
</Project>
""")
    write(f"Lib/{name}/package.json", json.dumps({"name": pkg, "version": "0.1.0", "displayName": name,
                                                  "description": desc, "unity": "6000.3"}, indent=2) + "\n")
    write(f"Lib/{name}/{name}.asmdef", json.dumps({
        "name": name, "rootNamespace": name, "references": asm_refs, "includePlatforms": [], "excludePlatforms": [],
        "allowUnsafeCode": False, "overrideReferences": False, "precompiledReferences": [], "autoReferenced": True,
        "defineConstraints": [], "versionDefines": [], "noEngineReferences": True}, indent=4) + "\n")
    ns = name
    write(f"Lib/{name}/Placeholder.cs", f"namespace {ns}\n{{\n    /// <summary>Placeholder until the first real code lands.</summary>\n"
                                        f"    internal static class Placeholder {{ }}\n}}\n")


lib("HP.Sim", ["Unreal.Formats.csproj"], "com.hpremake.sim",
    "Engine-free deterministic simulation core (actor model, collision, UE1 physics, snapshots).", ["Unreal.Formats"])
lib("HP.Game.HP1", ["Unreal.Formats.csproj", "HP.Sim.csproj"], "com.hpremake.game.hp1",
    "Ported HP1 gameplay classes on HP.Sim.", ["Unreal.Formats", "HP.Sim"])

write("Tools/HP.Scaffold/HP.Scaffold.csproj", """<Project Sdk="Microsoft.NET.Sdk">
  <!-- Generates C# scaffolding (classes, fields, defaults with citations, states, signatures) from the original packages. -->
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net9.0</TargetFramework>
    <RootNamespace>HP.Scaffold</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../Lib/Unreal.Formats.csproj" />
  </ItemGroup>
</Project>
""")
write("Tools/HP.Scaffold/Program.cs", """namespace HP.Scaffold
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            System.Console.WriteLine("HP.Scaffold: not implemented yet");
            return 0;
        }
    }
}
""")
write("Tests/HP.Sim.Tests/HP.Sim.Tests.csproj", """<Project Sdk="Microsoft.NET.Sdk">
  <!-- Simulation tests incl. golden traces recorded from the original engine (skip when data is absent). -->
  <PropertyGroup>
    <TargetFramework>net9.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
    <LangVersion>latest</LangVersion>
    <Nullable>annotations</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
    <PackageReference Include="Xunit.SkippableFact" Version="1.5.85" />
    <Using Include="Xunit" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="../Unreal.Formats.Tests/TestData.cs" Link="TestData.cs" />
    <ProjectReference Include="../../Lib/Unreal.Formats.csproj" />
    <ProjectReference Include="../../Lib/HP.Sim.csproj" />
    <ProjectReference Include="../../Lib/HP.Game.HP1.csproj" />
  </ItemGroup>
</Project>
""")
print("ok")
