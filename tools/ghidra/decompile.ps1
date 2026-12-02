# Decompile a native module of one of the original games with Ghidra headless.
# Output: work\<game>\decomp\<Module>\<address>_<name>.c + index.tsv (one file per function).
#
#   powershell -File tools\ghidra\decompile.ps1 -Game hp1 -Dll HP1\System\Engine.dll [-Filter physWalking]
#
# The Ghidra project is kept in work\ghidra\<game> so re-runs with a filter skip the analysis.
param(
    [Parameter(Mandatory = $true)][string]$Game,
    [Parameter(Mandatory = $true)][string]$Dll,
    [string]$Filter = ""
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$ghidra = Get-ChildItem (Join-Path $root "tools-ext") -Directory -Filter "ghidra_*_PUBLIC" | Select-Object -First 1
if (-not $ghidra) { throw "Ghidra not found under tools-ext\" }
if (-not $env:JAVA_HOME) {
    $jdk = Get-ChildItem "C:\Program Files\Java" -Directory -Filter "jdk-*" | Sort-Object Name -Descending | Select-Object -First 1
    if ($jdk) { $env:JAVA_HOME = $jdk.FullName }
}
$dllPath = Resolve-Path (Join-Path $root $Dll)
$module = [IO.Path]::GetFileNameWithoutExtension($dllPath)
$projDir = Join-Path $root "work\ghidra\$Game"
$outDir = Join-Path $root "work\$Game\decomp\$module"
New-Item -ItemType Directory -Force $projDir, $outDir | Out-Null

$headless = Join-Path $ghidra.FullName "support\analyzeHeadless.bat"
$scriptDir = $PSScriptRoot
$projName = $module
$args = @($projDir, $projName)
if (Test-Path (Join-Path $projDir "$projName.gpr")) {
    $args += @("-process", [IO.Path]::GetFileName($dllPath), "-noanalysis")
} else {
    $args += @("-import", $dllPath)
}
$args += @("-scriptPath", $scriptDir, "-postScript", "DecompileAll.java", $outDir)
if ($Filter) { $args += $Filter }
& $headless @args
