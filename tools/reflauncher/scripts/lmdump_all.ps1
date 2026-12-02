# Dump the original engine's lightmaps for every map (M1 lighting reference). Windowed, exits by itself.
# Prerequisite: HP.Convert lighting (writes work\convert\hp1\lighting\<map>_surfs.txt).
# Output: work\ref\hp1\lightmaps\<map>_ref.bin (compared by HP.Convert lighting on its next run).
param([string]$Only = "", [int]$Frame = 120)
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..\..")
$exe = Join-Path $root "build\reflauncher\reflauncher.exe"
$surfDir = Join-Path $root "work\convert\hp1\lighting"
Get-ChildItem $surfDir -Filter "*_surfs.txt" | Where-Object { $_.Name -like "*$Only*" } | ForEach-Object {
    $map = $_.Name -replace "_surfs\.txt$", ""
    $args = @("-map=$map", "-renderer=D3D", "-fixeddt=1/60", "-nosound", "-exitafter=$($Frame + 10)", "-lmdump=$Frame",
              "-lmsurfs=$($_.FullName)", "-lmdumpname=${map}_ref")
    $p = Start-Process -FilePath $exe -ArgumentList $args -PassThru -Wait
    $line = Select-String -Path (Join-Path $root "work\ref\hp1\overlay\System\HP.log") -Pattern "lmdump:" | Select-Object -Last 1
    Write-Output "$map exit=$($p.ExitCode) $($line.Line)"
}
