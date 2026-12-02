# Decompile a PS2 ELF with Ghidra headless (no window). One C file per function + index.tsv.
#   powershell -File tools\ps2a\ghidra_ps2.ps1 -Game hp1_ps2 -Elf work\hp1_ps2\disc\SLES_520.55 [-Filter name]
# Language: MIPS:LE:64:64-32addr, compiler n32 (Ghidra has no stock R5900 language: the EE's 128-bit MMI
# and COP2/VU0 macro instructions do not decode; see the report for the count of bad instructions).
# Project: work\<game>\ghidra\proj ; output: work\<game>\ghidra\decomp
param(
    [Parameter(Mandatory = $true)][string]$Game,
    [Parameter(Mandatory = $true)][string]$Elf,
    [string]$Filter = ""
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$ghidra = Get-ChildItem (Join-Path $root "tools-ext") -Directory -Filter "ghidra_*_PUBLIC" | Select-Object -First 1
if (-not $env:JAVA_HOME) {
    $jdk = Get-ChildItem "C:\Program Files\Java" -Directory -Filter "jdk-*" | Sort-Object Name -Descending | Select-Object -First 1
    if ($jdk) { $env:JAVA_HOME = $jdk.FullName }
}
$elfPath = Resolve-Path (Join-Path $root $Elf)
$projDir = Join-Path $root "work\$Game\ghidra\proj"
$outDir = Join-Path $root "work\$Game\ghidra\decomp"
New-Item -ItemType Directory -Force $projDir, $outDir | Out-Null
$headless = Join-Path $ghidra.FullName "support\analyzeHeadless.bat"
$scriptDir = Join-Path $root "tools\ghidra"
$a = @($projDir, "elf")
if (Test-Path (Join-Path $projDir "elf.gpr")) {
    $a += @("-process", [IO.Path]::GetFileName($elfPath), "-noanalysis")
} else {
    $a += @("-import", $elfPath, "-processor", "MIPS:LE:64:64-32addr", "-cspec", "n32")
}
$a += @("-scriptPath", $scriptDir, "-postScript", "DecompileAll.java", $outDir)
if ($Filter) { $a += $Filter }
& $headless @a
