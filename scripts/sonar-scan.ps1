<#
.SYNOPSIS
    Runs the SonarCloud C# rule set (SonarAnalyzer.CSharp) locally via `dotnet build` and
    reports the issues that would fail the SonarCloud quality gate.

.DESCRIPTION
    The CI pipeline (.github/workflows/main.yml) runs a full SonarScanner analysis and a
    quality-gate check on every push. That feedback only arrives after a build in the cloud.

    A clean result doesn't guarantee that the gate passes: the public analyzer never reports the
    data-flow rules (such as S2259, S2583 and S2589), and this script leaves out S3904.

    This script reproduces the *rule set* locally: the same csharpsquid rules (e.g. S2219)
    run as Roslyn analyzers during `dotnet build`, wired in by Directory.Build.targets.
    It also mirrors the CI path exclusions (sonar.exclusions) so plugin/vendor code is
    ignored, and by default only reports issues in files changed on the current branch or
    working tree - matching the gate's "new code" (leak period) behaviour.

.PARAMETER All
    Report every Sonar warning in the whole solution, not just changed files.

.PARAMETER Hook
    Claude Code Stop-hook mode: read the hook JSON from stdin, avoid re-trigger loops, keep
    stdout limited to the hook JSON, and emit a `block` decision (surfacing the findings to
    the agent) when changed-file issues are found.

.EXAMPLE
    pwsh scripts/sonar-scan.ps1              # scan changed C# files
    pwsh scripts/sonar-scan.ps1 -All         # scan the entire solution
#>
param(
    [switch]$All,
    [switch]$Hook
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

# Keep in sync with .sonar/analyzers/.version and Directory.Build.targets.
$AnalyzerVersion = '10.28.0.143324'
$AnalyzerDir = Join-Path $repoRoot '.sonar/analyzers'
$AnalyzerDll = Join-Path $AnalyzerDir 'SonarAnalyzer.CSharp.dll'
# Newer Unity versions generate a .slnx, and can leave an outdated .sln behind.
$Solution    = @('Card-Game-Simulator.slnx', 'Card-Game-Simulator.sln') |
    ForEach-Object { Join-Path $repoRoot $_ } | Where-Object { Test-Path $_ } | Select-Object -First 1

# The project's SonarCloud quality profile, in the formats that the analyzer reads.
# Directory.Build.targets passes these files to the build.
$ProfileDir    = Join-Path $repoRoot '.sonar/profile'
$ProfileConfig = Join-Path $ProfileDir 'sonar.globalconfig'
$ProfileParams = Join-Path $ProfileDir 'SonarLint.xml'
# The projects that Directory.Build.targets marks as production code. SonarCloud treats the
# others as tests, and only reports test rules for them.
$ProductionProjects = '^(Cgs|FinolDigital\.Cgs|UnityExtensionMethods$)'
$ProfileMaxAge = [TimeSpan]::FromDays(1)
$SonarApi      = 'https://sonarcloud.io/api'
$SonarOrg      = 'finol-digital'
$SonarProject  = 'finol-digital_Card-Game-Simulator'

# Paths excluded by the CI Sonar scan (sonar.exclusions in .github/workflows/main.yml).
$ExcludedPatterns = @('*/Assets/Plugins/*', '*/docs/*', '*.css', '*.scss', '*.sass')

# In hook mode stdout must contain ONLY the final JSON, so route progress to stderr.
function Show-Note([string]$msg) {
    if ($Hook) { [Console]::Error.WriteLine($msg) } else { Write-Host $msg }
}

function Get-HookInput {
    if (-not $Hook) { return $null }
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { return $null }
    try { return $raw | ConvertFrom-Json } catch { return $null }
}

$hookInput = Get-HookInput
# Prevent infinite Stop-hook loops: if we already blocked once, let the session stop.
if ($Hook -and $hookInput -and $hookInput.stop_hook_active) { exit 0 }

function Confirm-Analyzer {
    if (Test-Path $AnalyzerDll) { return }
    Show-Note "Fetching SonarAnalyzer.CSharp $AnalyzerVersion ..."
    New-Item -ItemType Directory -Force -Path $AnalyzerDir | Out-Null
    $tmp = Join-Path $AnalyzerDir 'sonar.nupkg'
    $url = "https://api.nuget.org/v3-flatcontainer/sonaranalyzer.csharp/$AnalyzerVersion/sonaranalyzer.csharp.$AnalyzerVersion.nupkg"
    Invoke-WebRequest -Uri $url -OutFile $tmp
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($tmp)
    try {
        $entry = $zip.Entries | Where-Object { $_.FullName -eq 'analyzers/SonarAnalyzer.CSharp.dll' }
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $AnalyzerDll, $true)
    } finally { $zip.Dispose() }
    Remove-Item $tmp -Force
    Set-Content -Path (Join-Path $AnalyzerDir '.version') -Value $AnalyzerVersion
}

# The analyzer's default rules differ from the rules that the quality gate uses, so download
# those (the API is public). Offline, keep using the last download, or else the defaults.
function Update-RuleProfile {
    if ((Test-Path $ProfileConfig) -and (Test-Path $ProfileParams) -and
        ((Get-Date) - (Get-Item $ProfileConfig).LastWriteTime) -lt $ProfileMaxAge) { return }
    Show-Note "Fetching the SonarCloud quality profile ..."
    try {
        $request = @{ TimeoutSec = 30; ErrorAction = 'Stop' }
        $key = (Invoke-RestMethod "$SonarApi/qualityprofiles/search?organization=$SonarOrg&project=$SonarProject" @request).profiles |
            Where-Object { $_.language -eq 'cs' } | Select-Object -First 1 -ExpandProperty key
        $rules = Invoke-RestMethod "$SonarApi/rules/search?organization=$SonarOrg&qprofile=$key&activation=true&repositories=csharpsquid&ps=500&f=actives,scope" @request
        $active = @($rules.actives.PSObject.Properties)
        if ($active.Count -eq 0 -or $active.Count -lt $rules.total) {
            throw "got $($active.Count) of $($rules.total) rules"
        }

        $testRules = @($rules.rules | Where-Object { $_.scope -eq 'TEST' } | ForEach-Object { $_.key -replace '^csharpsquid:', '' })
        $config = @('is_global = true', "# test rules: $($testRules -join ' ')")
        $xml = @('<?xml version="1.0" encoding="UTF-8"?>', '<AnalysisInput><Rules>')
        foreach ($rule in $active) {
            $id = $rule.Name -replace '^csharpsquid:', ''
            $config += "dotnet_diagnostic.$id.severity = warning"
            $parameters = @($rule.Value | ForEach-Object { $_.params } | Where-Object { $_ })
            if ($parameters.Count -eq 0) { continue }
            $xml += "<Rule><Key>$id</Key><Parameters>"
            foreach ($parameter in $parameters) {
                $value = [System.Security.SecurityElement]::Escape($parameter.value)
                $xml += "<Parameter><Key>$($parameter.key)</Key><Value>$value</Value></Parameter>"
            }
            $xml += '</Parameters></Rule>'
        }
        $xml += '</Rules></AnalysisInput>'
        New-Item -ItemType Directory -Force -Path $ProfileDir | Out-Null
        Set-Content -Path $ProfileParams -Value $xml
        Set-Content -Path $ProfileConfig -Value $config
    } catch {
        $fallback = if (Test-Path $ProfileConfig) { 'the last downloaded profile' } else { "the analyzer's default rules" }
        Show-Note "Could not fetch the quality profile, so using ${fallback}: $($_.Exception.Message)"
    }
}

# Tells the analyzer that a project is production code. Directory.Build.targets picks the projects.
function Write-ProjectConfig {
    New-Item -ItemType Directory -Force -Path $ProfileDir | Out-Null
    Set-Content -Path (Join-Path $ProfileDir 'SonarProjectConfig.xml') -Value @(
        '<?xml version="1.0" encoding="UTF-8"?>'
        '<SonarProjectConfig xmlns="http://www.sonarsource.com/msbuild/analyzer/2021/1"><ProjectType>Product</ProjectType></SonarProjectConfig>')
}

# The IDs of the rules in the profile, or nothing when it has never been downloaded.
function Get-ActiveRules {
    if (-not (Test-Path $ProfileConfig)) { return @() }
    return @(Select-String -Path $ProfileConfig -Pattern '^dotnet_diagnostic\.(S\d+)\.' | ForEach-Object { $_.Matches[0].Groups[1].Value })
}

function Get-TestRules {
    if (-not (Test-Path $ProfileConfig)) { return @() }
    $line = Select-String -Path $ProfileConfig -Pattern '^# test rules: (.*)$' | Select-Object -First 1
    if (-not $line) { return @() }
    return @($line.Matches[0].Groups[1].Value -split ' ')
}

# SonarCloud itself applies NOSONAR comments, so the analyzer still reports those lines.
function Test-Suppressed([string]$file, [int]$line) {
    $path = Join-Path $repoRoot $file
    if (-not (Test-Path $path)) { return $false }
    return (Get-Content $path -TotalCount $line | Select-Object -Last 1) -like '*NOSONAR*'
}

# Parse one `git diff --unified=0` output, recording the new-side line numbers of each
# hunk into $map (path -> HashSet[int]). A $null map value is left untouched (whole file).
function Add-DiffLines([hashtable]$map, [string[]]$diff) {
    $current = $null
    foreach ($ln in $diff) {
        if ($ln -match '^\+\+\+ b/(.*)$') {
            $current = ($matches[1] -replace '\\', '/')
            if (-not $map.ContainsKey($current)) { $map[$current] = New-Object System.Collections.Generic.HashSet[int] }
        }
        elseif ($ln -match '^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@') {
            if ($null -eq $current -or $null -eq $map[$current]) { continue }
            $start = [int]$matches[1]
            $count = if ($matches[2]) { [int]$matches[2] } else { 1 }
            for ($i = 0; $i -lt $count; $i++) { [void]$map[$current].Add($start + $i) }
        }
    }
}

# Build a map of repo-relative path -> set of changed (new-side) line numbers, mirroring
# SonarCloud's "new code" behaviour so we only flag issues on lines this branch touched.
# A $null value means "every line is new" (untracked file).
function Get-ChangedLines {
    $map = @{}
    Add-DiffLines $map (git diff --unified=0 2>$null)
    Add-DiffLines $map (git diff --cached --unified=0 2>$null)
    $base = (git merge-base origin/main HEAD 2>$null)
    if (-not $base) { $base = (git merge-base main HEAD 2>$null) }
    if ($base) { Add-DiffLines $map (git diff --unified=0 "$base...HEAD" 2>$null) }

    (git ls-files --others --exclude-standard 2>$null) | ForEach-Object {
        if ($_ -like '*.cs') { $map[($_ -replace '\\', '/')] = $null }
    }
    return $map
}

function Test-Excluded([string]$path) {
    $p = $path -replace '\\', '/'
    foreach ($pat in $ExcludedPatterns) { if ($p -like $pat) { return $true } }
    return $false
}

# --- main -------------------------------------------------------------------

if (-not $Solution) {
    Show-Note "Sonar scan skipped: no Card-Game-Simulator.slnx or .sln found. Generate it from Unity (Assets > Open C# Project, or RiderScriptEditor.SyncSolution)."
    exit 0
}

$changedLines = Get-ChangedLines
$changedCs = @($changedLines.Keys | Where-Object { $_ -like '*.cs' -and -not (Test-Excluded $_) })

if (-not $All -and $changedCs.Count -eq 0) {
    Show-Note "No changed C# files to scan."
    exit 0
}

Confirm-Analyzer
Update-RuleProfile
Write-ProjectConfig
$activeRules = Get-ActiveRules
$testRules = Get-TestRules

Show-Note "Running local Sonar analysis (dotnet build)..."
$buildOutput = & dotnet build $Solution --no-incremental -v q -clp:NoSummary --tl:off 2>&1

# After a failed build most findings are missing, so the result would be misleading.
if ($LASTEXITCODE -ne 0) {
    $buildOutput | Where-Object { $_ -match '\berror [A-Z]+\d+:' } | ForEach-Object { ($_ -replace '\s+\[[^\[\]]+\]$', '').Trim() } |
        Select-Object -Unique -First 5 | ForEach-Object { Show-Note "  $_" }
    Show-Note "Sonar scan incomplete: the build failed. If a package file is missing, regenerate the project files in Unity (Settings > External Tools)."
    if ($Hook) { exit 0 }
    exit 1
}

$regex = [regex]'\((?<line>\d+),\d+\):\s+warning\s+(?<rule>S\d+):\s+(?<msg>.+)\s+\[(?<project>[^\[\]]+)\.csproj'
$findings = @()
foreach ($line in $buildOutput) {
    $clean = ($line.ToString()) -replace "`e\[[0-9;]*m", ''   # strip ANSI colour codes
    $m = $regex.Match($clean)
    if (-not $m.Success) { continue }
    $file = ($clean -split '\(', 2)[0]
    if (Test-Excluded $file) { continue }
    if ($activeRules.Count -gt 0 -and $activeRules -notcontains $m.Groups['rule'].Value) { continue }
    $project = Split-Path -Leaf $m.Groups['project'].Value
    if ($project -notmatch $ProductionProjects -and $testRules -notcontains $m.Groups['rule'].Value) { continue }
    $rel = ($file -replace [regex]::Escape($repoRoot), '').TrimStart('\', '/') -replace '\\', '/'
    $lineNo = [int]$m.Groups['line'].Value
    if (-not $All) {
        $key = $changedCs | Where-Object { $rel -like "*$_" } | Select-Object -First 1
        if (-not $key) { continue }
        $lines = $changedLines[$key]
        # $null => whole (untracked) file counts; otherwise require the exact line to be new.
        if ($null -ne $lines -and -not $lines.Contains($lineNo)) { continue }
    }
    if (Test-Suppressed $rel $lineNo) { continue }
    $findings += [pscustomobject]@{
        File = $rel; Line = $lineNo; Rule = $m.Groups['rule'].Value; Message = $m.Groups['msg'].Value
    }
}
$findings = @($findings | Sort-Object File, Line, Rule -Unique)

if ($findings.Count -eq 0) {
    Show-Note "No Sonar issues in scanned code."
    exit 0
}

$report = ($findings | ForEach-Object { "  {0}:{1}  {2}  {3}" -f $_.File, $_.Line, $_.Rule, $_.Message }) -join "`n"
$scope = if ($All) { 'the solution' } else { 'changed files' }
$summary = "Local Sonar found $($findings.Count) issue(s) in $scope that would fail the SonarCloud quality gate:`n$report"

if ($Hook) {
    $reason = "$summary`n`nFix these before finishing (they mirror the SonarCloud gate that must pass on merge to main), or explain why they are acceptable."
    [Console]::Out.WriteLine((@{ decision = 'block'; reason = $reason } | ConvertTo-Json -Compress))
    exit 0
}

Write-Host $summary
exit 1
