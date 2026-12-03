<#
.SYNOPSIS
  Builds a clean, publishable copy of the repository in <main checkout>\work\publish\ as a fresh git repository with a
  single commit (no earlier history, so no old blobs or author identities are carried over).

.DESCRIPTION
  - Source: the committed tree of -Ref (default HEAD) of the checkout this script lives in, taken with `git archive`.
    Only tracked, committed files are exported. The game folders (HP1\ HP2\ HP3\ work\ ...) are not tracked, and
    git archive reads the object database, so junctions/links in the working tree are never followed or copied.
  - Always excluded: docs/prototype/ (embeds box art and studio logos), plus the internal agent handover notes
    unless -IncludeInternalDocs is given. Optional switches exclude further groups (see the parameters).
  - Text files: machine-specific repository paths (the owner's drive-letter path of the HPRemake folder, with \ or /)
    are rewritten to <repo>.
  - Safety: the output folder is fixed to <main checkout>\work\publish. Before it is replaced, the script lists links
    inside it (dir /AL /S /B) and refuses to delete anything if it finds one, or if the folder itself is a link.
    Nothing outside work\publish is ever deleted. The audit report is written to work\publish-audit.txt.
  - Audit: file count, size, extension histogram, large files, binary types outside an allow-list, and a scan for
    absolute paths, user-profile paths, e-mail addresses, tokens and any extra -Forbid patterns. A finding sets the
    exit code to 1 (the export is still written so it can be inspected).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish\export-public.ps1
.EXAMPLE
  powershell -NoProfile -File tools\publish\export-public.ps1 -Forbid 'SomeName','someuser' -AuthorEmail 'me@users.noreply.github.com'
#>
[CmdletBinding()]
param(
    [string]$Ref = 'HEAD',
    [switch]$IncludeInternalDocs,      # keep HANDOVER_HP2.md and handover-legacy-game-remake*.md
    [switch]$ExcludeMilestones,        # drop docs/milestones/ (working logs, owner feedback lists)
    [switch]$ExcludeDocs,              # drop all of docs/ and PLAN.md (owner decision 2026-12-02: the public repo has no docs)
    [string]$Parent = '',              # optional commit to build on (e.g. the public repo's existing main); its LICENSE is kept
    [switch]$ExcludeGenerated,         # drop src/Lib/HP.Game.*/Generated/ (scaffolding derived from the game packages; export will not build)
    [switch]$ExcludePorted,            # drop src/Lib/HP.Game.*/Ported/ (hand ports of the original scripts; export will not build)
    [switch]$ExcludeReferenceTools,    # drop tools/reflauncher*/ and tools/ghidra/ (drive / decompile the original executables)
    [string[]]$Forbid = @(),           # extra case-insensitive regexes that must not occur (e.g. personal names); never stored in the repo
    [string]$AuthorName = 'HP Remake contributors',
    [string]$AuthorEmail = 'noreply@example.invalid',
    [string]$Message = 'Initial public release',
    [switch]$NoCommit
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

function Fail([string]$msg) { Write-Host "ERROR: $msg" -ForegroundColor Red; exit 2 }

# ---------------------------------------------------------------------------------------------------------------
# Locate the repository and the output folder
$repo = (& git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
if (-not $repo) { Fail 'not inside a git checkout' }
$repo = [System.IO.Path]::GetFullPath($repo)
$main = $repo
$wt = $main.IndexOf('\.claude\worktrees\', [StringComparison]::OrdinalIgnoreCase)
if ($wt -lt 0) { $wt = $main.IndexOf('/.claude/worktrees/', [StringComparison]::OrdinalIgnoreCase) }
if ($wt -ge 0) { $main = $main.Substring(0, $wt) }      # an agent worktree: write into the main checkout's work\
$workDir = Join-Path $main 'work'
$out = Join-Path $workDir 'publish'
$auditFile = Join-Path $workDir 'publish-audit.txt'
if (-not (Test-Path -LiteralPath $workDir -PathType Container)) { New-Item -ItemType Directory -Path $workDir | Out-Null }
Write-Host "source : $repo ($Ref)"
Write-Host "output : $out"

# ---------------------------------------------------------------------------------------------------------------
# Replace the output folder safely (links checked first; deletes only inside work\publish)
if (Test-Path -LiteralPath $out) {
    $item = Get-Item -LiteralPath $out -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { Fail "$out is itself a link/junction: remove it by hand (cmd /c rmdir)" }
    $links = & cmd /c "dir /AL /S /B `"$out`" 2>nul"
    if ($links) { Fail ("links found inside $out (unlink them with cmd /c rmdir first):`n" + ($links -join "`n")) }
    $full = [IO.Path]::GetFullPath($item.FullName).TrimEnd('\')
    if (-not $full.Equals([IO.Path]::GetFullPath($out).TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) { Fail 'output path mismatch' }
    Get-ChildItem -LiteralPath $out -Recurse -Force | ForEach-Object { if (-not $_.PSIsContainer) { $_.Attributes = 'Normal' } }
    Remove-Item -LiteralPath $out -Recurse -Force
}
New-Item -ItemType Directory -Path $out | Out-Null

# ---------------------------------------------------------------------------------------------------------------
# Export the committed tree
$exclude = New-Object System.Collections.Generic.List[string]
$exclude.Add('docs/prototype')
if (-not $IncludeInternalDocs) { $exclude.Add('HANDOVER_HP2.md'); $exclude.Add('handover-legacy-game-remake.md'); $exclude.Add('handover-legacy-game-remake-v2.md') }
if ($ExcludeMilestones) { $exclude.Add('docs/milestones') }
if ($ExcludeDocs) { $exclude.Add('docs'); $exclude.Add('PLAN.md') }
if ($ExcludeGenerated) { foreach ($g in 'HP1','HP2','HP3') { $exclude.Add("src/Lib/HP.Game.$g/Generated"); $exclude.Add("src/Lib/HP.Game.$g/Generated.meta") } }
if ($ExcludePorted) { foreach ($g in 'HP1','HP2','HP3') { $exclude.Add("src/Lib/HP.Game.$g/Ported"); $exclude.Add("src/Lib/HP.Game.$g/Ported.meta") } }
if ($ExcludeReferenceTools) { $exclude.Add('tools/reflauncher'); $exclude.Add('tools/reflauncher2'); $exclude.Add('tools/ghidra') }
$pathspec = @('.') + ($exclude | ForEach-Object { ":(exclude)$_" })

$tar = Join-Path ([IO.Path]::GetTempPath()) ("hpremake-export-" + [Guid]::NewGuid().ToString('N') + '.tar')
& git -C $repo archive --format=tar -o $tar $Ref -- @pathspec
if ($LASTEXITCODE -ne 0) { Fail 'git archive failed' }
$tarExe = Join-Path $env:SystemRoot 'System32\tar.exe'
& $tarExe -xf $tar -C $out
$tarCode = $LASTEXITCODE
Remove-Item -LiteralPath $tar -Force
if ($tarCode -ne 0) { Fail 'tar extraction failed' }
Write-Host ("excluded: " + ($exclude -join ', '))

# ---------------------------------------------------------------------------------------------------------------
# Rewrite machine-specific paths in text files
$textExt = '.md','.txt','.cs','.py','.bat','.ps1','.sh','.csproj','.props','.sln','.h','.cpp','.java','.json','.asmdef','.shader','.tss','.gitignore','.html'
$pathRx = [regex]'(?i)D:(\\\\|\\|/)HPRemake'
$rewritten = @{}
Get-ChildItem -LiteralPath $out -Recurse -File -Force | Where-Object { $textExt -contains $_.Extension.ToLowerInvariant() } | ForEach-Object {
    $bytes = [IO.File]::ReadAllBytes($_.FullName)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $text = [Text.Encoding]::UTF8.GetString($bytes, $(if ($bom) { 3 } else { 0 }), $bytes.Length - $(if ($bom) { 3 } else { 0 }))
    if ($pathRx.IsMatch($text)) {
        $n = $pathRx.Matches($text).Count
        $text = $pathRx.Replace($text, '<repo>')
        [IO.File]::WriteAllText($_.FullName, $text, (New-Object Text.UTF8Encoding($bom)))
        $rewritten[$_.FullName.Substring($out.Length + 1)] = $n
    }
}

# ---------------------------------------------------------------------------------------------------------------
# Audit
$report = New-Object System.Collections.Generic.List[string]
$findings = 0
$files = @(Get-ChildItem -LiteralPath $out -Recurse -File -Force | Where-Object { $_.FullName -notlike (Join-Path $out '.git\*') })
$total = ($files | Measure-Object Length -Sum).Sum
$report.Add("HP Remake public export audit, $(Get-Date -Format 'yyyy-MM-dd HH:mm')")
$report.Add("source $repo @ $Ref")
$report.Add("files $($files.Count), total $([math]::Round($total / 1MB, 2)) MB")
$report.Add("excluded: " + ($exclude -join ', '))
$report.Add('')
$report.Add('extensions:')
$files | Group-Object { if ($_.Extension) { $_.Extension.ToLowerInvariant() } else { '(none)' } } | Sort-Object Count -Descending |
    ForEach-Object { $report.Add(("  {0,6} {1}" -f $_.Count, $_.Name)) }

$report.Add('')
$report.Add("paths rewritten to <repo>: $($rewritten.Count) files, $(($rewritten.Values | Measure-Object -Sum).Sum) occurrences")
$codeRewrites = @($rewritten.Keys | Where-Object { $_ -match '\.(cs|py|bat|ps1|sh|h|cpp|java|csproj|props)$' })
foreach ($k in $codeRewrites) { $report.Add("  CODE FILE rewritten (check): $k"); $findings++ }

$report.Add('')
$report.Add('files over 1 MB:')
$files | Where-Object { $_.Length -gt 1MB } | ForEach-Object { $report.Add("  $([math]::Round($_.Length/1MB,2)) MB $($_.FullName.Substring($out.Length+1))"); $findings++ }

# Binary/media types: only these may appear (fonts with their OFL licence, the NVorbis library).
$allowedBinary = @('.ttf', '.dll')
# README screenshots (owner approval 2026-12-03): JPEGs directly in media/screenshots/ only, nothing in subfolders, no
# other image type there; every other image anywhere in the tree is still a finding. Kept under 1 MB each by the check above.
$allowedScreenshotRx = '^media\\screenshots\\[^\\]+\.jpg$'
$mediaRx = '^\.(png|jpe?g|gif|bmp|tga|dds|psd|wav|ogg|mp3|mp2|wma|bik|avi|mp4|mov|u|unr|utx|uax|umx|ukx|usx|ctm|wad|bin|cue|iso|img|cab|hdr|dat|big|exe|zip|7z|rar|pdf|fbx|obj|ttf|otf|dll)$'
$report.Add('')
$report.Add('binary / media files:')
$files | Where-Object { $_.Extension.ToLowerInvariant() -match $mediaRx } | ForEach-Object {
    $rel = $_.FullName.Substring($out.Length + 1)
    if ($allowedBinary -contains $_.Extension.ToLowerInvariant()) { $report.Add("  allowed  $rel") }
    elseif ($rel -match $allowedScreenshotRx) { $report.Add("  allowed (README screenshot)  $rel") }
    else { $report.Add("  NOT ALLOWED  $rel"); $findings++ }
}

$scan = [ordered]@{
    'absolute repo path'  = '(?i)[A-Z]:(\\\\|\\|/)HPRemake'
    'user profile path'   = '(?i)[A-Z]:(\\\\|\\|/)Users(\\\\|\\|/)'
    'e-mail address'      = '[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}'
    'token / key'         = '(?i)(ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|sk-[A-Za-z0-9]{20,}|AKIA[0-9A-Z]{16}|xox[bp]-[A-Za-z0-9-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY-----)'
    'secret assignment'   = '(?i)(api[_-]?key|client[_-]?secret|access[_-]?token|password)\s*[:=]\s*"[A-Za-z0-9+/=_\-]{12,}"'
}
$i = 0
# powershell -File passes 'a','b' as one string: accept comma-separated lists too.
foreach ($f in ($Forbid | ForEach-Object { $_ -split ',' } | Where-Object { $_ })) { $scan["forbidden pattern #$i"] = $f.Trim(); $i++ }
# Known, acceptable matches: the font designer's address in the OFL licence and example/no-reply placeholders.
$allowEmail = '(?i)^(info@ndiscovered\.com|noreply@example\.invalid|[^@]+@users\.noreply\.github\.com|noreply@anthropic\.com)$'
$report.Add('')
$report.Add('content scan:')
$textFiles = $files | Where-Object { $textExt -contains $_.Extension.ToLowerInvariant() -or $_.Extension -in '.asset','.meta','.unity','.uss','.uxml' }
$rxs = [ordered]@{}; $hits = @{}; $lines = @{}
foreach ($name in $scan.Keys) { $rxs[$name] = New-Object regex($scan[$name], 'Compiled'); $hits[$name] = 0; $lines[$name] = New-Object System.Collections.Generic.List[string] }
foreach ($tf in $textFiles) {
    $t = [IO.File]::ReadAllText($tf.FullName)
    foreach ($name in $scan.Keys) {
        foreach ($m in $rxs[$name].Matches($t)) {
            if ($name -eq 'e-mail address' -and ($m.Value -match $allowEmail -or $m.Value -match '\.(png|cs|uc|u|meta|asset)$')) { continue }
            if ($hits[$name] -lt 25) { $lines[$name].Add("  [$name] $($tf.FullName.Substring($out.Length+1)): $($m.Value)") }
            $hits[$name]++
        }
    }
}
foreach ($name in $scan.Keys) {
    foreach ($l in $lines[$name]) { $report.Add($l) }
    $report.Add("  $name : $($hits[$name])")
    $findings += $hits[$name]
}
$report.Add('')
$report.Add("FINDINGS: $findings")
[IO.File]::WriteAllLines($auditFile, $report, (New-Object Text.UTF8Encoding($false)))
Write-Host "files: $($files.Count), $([math]::Round($total / 1MB, 2)) MB; findings: $findings; audit: $auditFile"

# ---------------------------------------------------------------------------------------------------------------
# Fresh repository with one commit
if (-not $NoCommit) {
    & git -C $out init -q -b main
    if ($LASTEXITCODE -ne 0) { Fail 'git init failed' }
    if ($Parent) {
        # Build on an existing public history (e.g. https://github.com/<owner>/<repo>.git main): fetch it, keep its
        # LICENSE, and commit the export as a child of its tip so a plain (non-force) push works.
        & git -C $out fetch -q $Parent main
        if ($LASTEXITCODE -ne 0) { Fail "fetch of $Parent failed" }
        & git -C $out reset -q --soft FETCH_HEAD
        if (-not (Test-Path -LiteralPath (Join-Path $out 'LICENSE'))) { & git -C $out checkout FETCH_HEAD -- LICENSE 2>$null }
    }
    & git -C $out -c core.autocrlf=true add -A
    & git -C $out -c core.autocrlf=true -c "user.name=$AuthorName" -c "user.email=$AuthorEmail" commit -q -m $Message
    if ($LASTEXITCODE -ne 0) { Fail 'git commit failed' }
    Write-Host ("commit: " + (& git -C $out log --format='%h %an <%ae> %s' -1))
}
if ($findings -gt 0) { exit 1 } else { exit 0 }
