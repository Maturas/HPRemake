"""Creates an isolated build sandbox for one M0 area so parallel agents never compile each other's
half-written files. build/agents/<area>/ gets: a library project (Core + the area folder), a test project
(TestData.cs + the area's test file) and a CLI project (Program/ICommand + the area's command file).
Usage: python -I tools/dev/make_agent_sandbox.py <repo> <Area> <TestFile> <CommandFile>
"""
import os
import sys

repo, area, test_file, cmd_file = sys.argv[1:5]
src = os.path.join(repo, "src").replace("\\", "/")
base = os.path.join(repo, "build", "agents", area.lower())
os.makedirs(base, exist_ok=True)

LIB = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <AssemblyName>Unreal.Formats</AssemblyName>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="SRC/Lib/Unreal.Formats/Core/**/*.cs" />
    <Compile Include="SRC/Lib/Unreal.Formats/AREA/**/*.cs" />
  </ItemGroup>
</Project>
"""

TESTS = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net9.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
    <PackageReference Include="Xunit.SkippableFact" Version="1.5.85" />
    <Using Include="Xunit" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="SRC/Tests/Unreal.Formats.Tests/TestData.cs" />
    <Compile Include="SRC/Tests/Unreal.Formats.Tests/TESTFILE" />
    <ProjectReference Include="Lib.csproj" />
  </ItemGroup>
</Project>
"""

CONVERT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net9.0</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <AssemblyName>HP.Convert</AssemblyName>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <ServerGarbageCollection>true</ServerGarbageCollection>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="SRC/Tools/HP.Convert/Program.cs" />
    <Compile Include="SRC/Tools/HP.Convert/ICommand.cs" />
    <Compile Include="SRC/Tools/HP.Convert/Commands/CMDFILE" />
    <ProjectReference Include="Lib.csproj" />
  </ItemGroup>
</Project>
"""


def write(name, text):
    text = text.replace("SRC", src).replace("AREA", area).replace("TESTFILE", test_file).replace("CMDFILE", cmd_file)
    with open(os.path.join(base, name), "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


PROPS = """<Project>
  <!-- The three sandbox projects need separate obj dirs (one project.assets.json each). -->
  <PropertyGroup>
    <BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)obj/$(MSBuildProjectName)/</BaseIntermediateOutputPath>
  </PropertyGroup>
</Project>
"""

write("Directory.Build.props", PROPS)
write("Lib.csproj", LIB)
write("Tests.csproj", TESTS)
write("Convert.csproj", CONVERT)
print("sandbox:", base)
