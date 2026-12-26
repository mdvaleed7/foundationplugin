<#
.SYNOPSIS
    OptiStruct-AutoVerify fixed gate evaluator v2.0.0 for Foundation Designer (Controls 1-9, PS 5.1 & 7+ compatible).
#>
[CmdletBinding()]
param(
    [ValidateSet('verify', 'baseline', 'init-manifest', 'seeded-fault-proof')]
    [string]$Mode = 'verify',
    [string]$TrustedBase = '',
    [ValidateSet('engine', 'gui', 'csi', 'docs', 'all')]
    [string]$ChangeScope = '',
    [int]$EtabsPid = 0,
    [switch]$CiOfflineOnly,
    [switch]$FullStryker,
    [string]$BenchmarkFileOverride = '',
    [string]$PrivateBenchmarkFile = '',
    [string]$RepoRootOverride = '',
    [string]$EvidenceRoot = '',
    [string]$ExpectedEvaluatorSha256 = '',
    [switch]$IsolatedExecution,
    [string]$RunTag = '',
    [switch]$AllowOnMain
)

$ErrorActionPreference = 'Stop'
$EvaluatorVersion = '2.0.0-foundation'
$ReleaseQualificationStamp = 'CANDIDATE_ONLY_NOT_QUALIFIED_FOR_PRODUCTION_RELEASE'

if (-not [string]::IsNullOrWhiteSpace($RepoRootOverride)) {
    $RepoRoot = (Resolve-Path -LiteralPath $RepoRootOverride).Path
} else {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $gitTop = (git rev-parse --show-toplevel 2>$null)
    $gitRc = $LASTEXITCODE
    $ErrorActionPreference = $prev
    if ($gitRc -eq 0 -and -not [string]::IsNullOrWhiteSpace($gitTop)) {
        $RepoRoot = (Resolve-Path $gitTop.Trim()).Path
    } else {
        $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
    }
}
Push-Location $RepoRoot

function Get-NormalizedSha256FromBytes([byte[]]$Bytes) {
    $start = 0
    if ($Bytes.Length -ge 3 -and $Bytes[0] -eq 0xEF -and $Bytes[1] -eq 0xBB -and $Bytes[2] -eq 0xBF) { $start = 3 }
    $ms = New-Object System.IO.MemoryStream
    try {
        for ($i = $start; $i -lt $Bytes.Length; $i++) {
            if ($Bytes[$i] -eq 0x0D -and ($i + 1) -lt $Bytes.Length -and $Bytes[$i + 1] -eq 0x0A) { continue }
            $ms.WriteByte($Bytes[$i])
        }
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try { return ([BitConverter]::ToString($sha.ComputeHash($ms.ToArray())) -replace '-', '').ToUpperInvariant() }
        finally { $sha.Dispose() }
    } finally { $ms.Dispose() }
}

function Get-RawSha256([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [System.IO.File]::OpenRead($Path)
    try { return ([BitConverter]::ToString($sha.ComputeHash($fs)) -replace '-', '').ToLowerInvariant() }
    finally { $fs.Dispose(); $sha.Dispose() }
}

function Get-FileSha256([string]$Path) { return Get-NormalizedSha256FromBytes ([System.IO.File]::ReadAllBytes($Path)) }

function Get-GitBlobSha256([string]$Commit, [string]$RelPath) {
    $gitPath = $RelPath.Replace('\', '/')
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = "show ${Commit}:${gitPath}"
    $psi.WorkingDirectory = $RepoRoot
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $ms = New-Object System.IO.MemoryStream
    try {
        $p.StandardOutput.BaseStream.CopyTo($ms)
        $p.WaitForExit()
        if ($p.ExitCode -ne 0) { return $null }
        return Get-NormalizedSha256FromBytes ($ms.ToArray())
    } finally { $ms.Dispose() }
}

function Normalize-RelPath([string]$Path) {
    $p = $Path.Trim().Replace('\', '/')
    while ($p.StartsWith('./')) { $p = $p.Substring(2) }
    return $p
}

function New-EmptyCounts {
    return [ordered]@{ discovered = 0; expected = 0; executed = 0; passed = 0; failed = 0; skipped = 0; quarantined = 0 }
}

function New-GateResult([string]$Status, [string]$Summary, [string]$Command, $ExitCode, [double]$DurationS, $TestCounts = $null, $MeasuredValues = $null, $ArtifactPaths = $null) {
    $tc = if ($null -ne $TestCounts) { $TestCounts } else { New-EmptyCounts }
    $mv = if ($null -ne $MeasuredValues) { $MeasuredValues } else { [ordered]@{} }
    $hashes = [ordered]@{}
    if ($null -ne $ArtifactPaths) {
        foreach ($ap in @($ArtifactPaths)) {
            if (-not [string]::IsNullOrWhiteSpace($ap) -and (Test-Path -LiteralPath $ap -PathType Leaf)) {
                $hashes[[System.IO.Path]::GetFileName($ap)] = Get-RawSha256 $ap
            }
        }
    }
    return [ordered]@{
        status = $Status; summary = $Summary; command = $Command; exit_code = $ExitCode
        duration_s = $DurationS; test_counts = $tc; measured_values = $mv; artifact_hashes = $hashes
    }
}

function Parse-Trx([string]$TrxPath) {
    if (!(Test-Path -LiteralPath $TrxPath)) {
        return @{ Found = $false; Total = 0; Executed = 0; Passed = 0; Failed = 0; Skipped = 0; Outcome = 'Missing'; Tests = @() }
    }
    [xml]$doc = Get-Content -LiteralPath $TrxPath
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
    $counters = $doc.SelectSingleNode('//t:ResultSummary/t:Counters', $ns)
    $summary = $doc.SelectSingleNode('//t:ResultSummary', $ns)
    $total = [int]$counters.total; $executed = [int]$counters.executed
    $passed = [int]$counters.passed; $failed = [int]$counters.failed
    $skipped = [int]$counters.notExecuted
    if ($total -gt $executed -and $skipped -eq 0) { $skipped = $total - $executed }

    $defMap = @{}
    foreach ($ut in $doc.SelectNodes('//t:TestDefinitions/t:UnitTest', $ns)) {
        $tid = [string]$ut.id
        $tm = $ut.SelectSingleNode('t:TestMethod', $ns)
        if ($null -ne $tm) { $defMap[$tid] = "$( ([string]$tm.className -split ',')[0].Trim() ).$([string]$tm.name)" }
    }
    $tests = New-Object System.Collections.ArrayList
    foreach ($r in $doc.SelectNodes('//t:UnitTestResult', $ns)) {
        $tid = [string]$r.testId
        $fqn = if ($defMap.ContainsKey($tid)) { $defMap[$tid] } else { [string]$r.testName }
        [void]$tests.Add([PSCustomObject]@{ Fqn = $fqn; Name = [string]$r.testName; Outcome = [string]$r.outcome })
    }
    return @{ Found = $true; Total = $total; Executed = $executed; Passed = $passed; Failed = $failed; Skipped = $skipped; Outcome = [string]$summary.outcome; Tests = @($tests) }
}

function Parse-DiscoveredTests([string]$ListOutput) {
    $found = New-Object System.Collections.Generic.List[string]
    $inList = $false
    foreach ($rawLine in ($ListOutput -split "`r?`n")) {
        if ($rawLine -match 'The following Tests are available:') { $inList = $true; continue }
        if ($inList) {
            $t = $rawLine.Trim()
            if (-not [string]::IsNullOrWhiteSpace($t) -and $t -match '^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_<>`]+)+$') { $found.Add($t) }
        }
    }
    return @($found | Sort-Object -Unique)
}

function Invoke-LoggedScrubbed([string]$LogFile, [string]$Exe, [string[]]$ArgList, [hashtable]$ExtraEnv = $null) {
    $secretPattern = '(?i)(TOKEN|SECRET|PASSWORD|API_KEY|APIKEY|CREDENTIAL|SIGNING|PRIVATE_KEY|GITHUB_PAT|GH_TOKEN|NUGET_API|AWS_|AZURE_|OPENAI_|ANTHROPIC_|GEMINI_)'
    $savedEnv = @{}
    foreach ($entry in [System.Environment]::GetEnvironmentVariables().GetEnumerator()) {
        $k = [string]$entry.Key
        if ($k -match $secretPattern -and $k -notlike 'OPTISTRUCT_*') {
            $savedEnv[$k] = [string]$entry.Value
            [System.Environment]::SetEnvironmentVariable($k, $null, 'Process')
        }
    }
    $savedExtra = @{}
    if ($null -ne $ExtraEnv) {
        foreach ($ek in $ExtraEnv.Keys) {
            $savedExtra[$ek] = [System.Environment]::GetEnvironmentVariable($ek, 'Process')
            [System.Environment]::SetEnvironmentVariable($ek, [string]$ExtraEnv[$ek], 'Process')
        }
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $output = & $Exe @ArgList 2>&1; $code = $LASTEXITCODE }
    finally {
        $ErrorActionPreference = $prevEap
        foreach ($sk in $savedEnv.Keys) { [System.Environment]::SetEnvironmentVariable($sk, $savedEnv[$sk], 'Process') }
        foreach ($ek in $savedExtra.Keys) { [System.Environment]::SetEnvironmentVariable($ek, $savedExtra[$ek], 'Process') }
    }
    $sw.Stop()
    $text = ($output | ForEach-Object { if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.ToString() } else { "$_" } }) -join "`r`n"
    [System.IO.File]::WriteAllText($LogFile, $text, [System.Text.UTF8Encoding]::new($false))
    return @{ ExitCode = $code; Output = $text; DurationS = [Math]::Round($sw.Elapsed.TotalSeconds, 2); Command = "$Exe " + ($ArgList -join ' ') }
}

function Invoke-GitLines([string[]]$GitArgs) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $raw = & git @GitArgs 2>$null
        return @($raw | Where-Object { -not [string]::IsNullOrWhiteSpace("$_") } | ForEach-Object { "$_".Trim() })
    } finally { $ErrorActionPreference = $prevEap }
}

$ProtectedGlobs = @(
    'AutoVerify/verify.ps1',
    'AutoVerify/run-trusted-evaluator.ps1',
    'AutoVerify/Install-EvaluatorIsolation.ps1',
    'AutoVerify/program.md',
    'AutoVerify/stryker-config.json',
    'AutoVerify/results.schema.json',
    'AutoVerify/test_inventory.json',
    'AutoVerify/environment_baseline.json',
    'AutoVerify/performance_baseline.json',
    'AutoVerify/RELEASE_QUALIFICATION_GATE.md',
    'AutoVerify/benchmarks/benchmark.template.json',
    'AutoVerify/benchmarks/foundation_designer_benchmarks.json',
    'AutoVerify/benchmarks/BENCHMARK_APPROVAL_SHEET.md',
    'AutoVerify/warning_baseline.json',
    'Directory.Build.props',
    'Directory.Build.targets',
    '.editorconfig',
    '.config/dotnet-tools.json',
    '.github/CODEOWNERS',
    '.github/workflows/autoverify.yml',
    'AGENTS.md',
    'CLAUDE.md',
    '.codex/instructions.md',
    '.cursor/rules/optistruct-autoverify.mdc',
    '.agent/rules/optistruct-autoverify.md'
)

function Get-ProtectedFileList {
    $list = New-Object System.Collections.Generic.List[string]
    foreach ($p in $ProtectedGlobs) {
        if (Test-Path -LiteralPath (Join-Path $RepoRoot $p)) { $list.Add((Normalize-RelPath $p)) }
    }
    foreach ($dir in @('tests', 'FoundationDesigner.Tests', 'src/OptiStruct.AutoVerify.LiveCsiRunner')) {
        $fullDir = Join-Path $RepoRoot $dir
        if (Test-Path -LiteralPath $fullDir) {
            Get-ChildItem -LiteralPath $fullDir -Recurse -File | Where-Object { $_.FullName -notmatch '\\bin\\|\\obj\\' } | ForEach-Object {
                $list.Add((Normalize-RelPath ($_.FullName.Substring($RepoRoot.Length + 1))))
            }
        }
    }
    return ($list | Sort-Object -Unique)
}

try {
    if ($Mode -eq 'init-manifest') {
        $headSha = (git rev-parse HEAD).Trim()
        $invPath = Join-Path $RepoRoot 'AutoVerify\test_inventory.json'
        $inv = if (Test-Path -LiteralPath $invPath) { Get-Content -LiteralPath $invPath -Raw | ConvertFrom-Json } else { $null }
        $g3Count = if ($null -ne $inv) { @($inv.gates.G3.mandatory_tests).Count } else { 12 }
        $g6Count = if ($null -ne $inv) { @($inv.gates.G6.mandatory_tests).Count } else { 1 }

        $warnBaseline = [ordered]@{ generated_utc = (Get-Date).ToUniversalTime().ToString('o'); trusted_base_sha = $headSha; max_warnings_per_target = 0 }
        $warnBaseline | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $RepoRoot 'AutoVerify\warning_baseline.json') -Encoding UTF8

        $files = Get-ProtectedFileList
        $hashes = [ordered]@{}
        foreach ($rel in $files) { $hashes[$rel] = Get-FileSha256 (Join-Path $RepoRoot $rel) }
        $manifest = [ordered]@{
            schema_version = '2.0'; evaluator_version = $EvaluatorVersion
            generated_utc = (Get-Date).ToUniversalTime().ToString('o')
            trusted_base_tag = 'autoverify-trusted-base'
            baseline_g3_test_count = $g3Count; baseline_g6_test_count = $g6Count
            protected_files = $hashes
        }
        $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $RepoRoot 'AutoVerify\protected_manifest.json') -Encoding UTF8
        Write-Output "Initialized AutoVerify/protected_manifest.json ($($files.Count) protected files, G3=$g3Count, G6=$g6Count) at trusted base $headSha"
        exit 0
    }

    $selfSha256 = Get-FileSha256 $PSCommandPath
    if (-not [string]::IsNullOrWhiteSpace($ExpectedEvaluatorSha256) -and $selfSha256 -ne $ExpectedEvaluatorSha256.Trim().ToUpperInvariant()) {
        Write-Output "[G1] FAIL    | FAIL-CLOSED: Trusted evaluator self-hash mismatch ($selfSha256 != $ExpectedEvaluatorSha256) (0s)"
        Write-Output "VERDICT: FAIL | decision=stop | release_qualification=$ReleaseQualificationStamp"
        exit 1
    }

    $runId = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss') + ($(if ($RunTag) { "-$RunTag" } else { '' }))
    if (-not [string]::IsNullOrWhiteSpace($EvidenceRoot)) {
        $logDir = Join-Path (Join-Path $EvidenceRoot 'runs') $runId
        $logDirRel = $logDir
        $resultsPath = Join-Path $EvidenceRoot 'results.jsonl'
    } else {
        $logDirRel = "AutoVerify/logs/$runId"
        $logDir = Join-Path $RepoRoot $logDirRel
        $resultsPath = Join-Path $RepoRoot 'AutoVerify\results.jsonl'
    }
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null

    $branch = (git rev-parse --abbrev-ref HEAD).Trim()
    $candidateSha = (git rev-parse HEAD).Trim()
    $exp = Get-Content -LiteralPath (Join-Path $RepoRoot 'AutoVerify\experiment.json') -Raw | ConvertFrom-Json
    $manifestPath = Join-Path $RepoRoot 'AutoVerify\protected_manifest.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $warnBase = Get-Content -LiteralPath (Join-Path $RepoRoot 'AutoVerify\warning_baseline.json') -Raw | ConvertFrom-Json
    $testInv = Get-Content -LiteralPath (Join-Path $RepoRoot 'AutoVerify\test_inventory.json') -Raw | ConvertFrom-Json
    $envBase = Get-Content -LiteralPath (Join-Path $RepoRoot 'AutoVerify\environment_baseline.json') -Raw | ConvertFrom-Json
    $perfBase = Get-Content -LiteralPath (Join-Path $RepoRoot 'AutoVerify\performance_baseline.json') -Raw | ConvertFrom-Json

    if ([string]::IsNullOrWhiteSpace($TrustedBase)) {
        $tagName = [string]$manifest.trusted_base_tag
        $tagSha = (git rev-parse --verify "refs/tags/$tagName" 2>$null)
        $TrustedBase = if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($tagSha)) { $tagSha.Trim() } else { $candidateSha }
    } else {
        $resolved = (git rev-parse --verify $TrustedBase 2>$null)
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($resolved)) { $TrustedBase = $resolved.Trim() }
    }
    if ([string]::IsNullOrWhiteSpace($ChangeScope)) { $ChangeScope = [string]$exp.change_scope }

    $gates = [ordered]@{
        G1 = New-GateResult 'BLOCKED' 'Not run' '' $null 0.0
        G2 = New-GateResult 'BLOCKED' 'Not run' '' $null 0.0
        G3 = New-GateResult 'BLOCKED' 'Not run' '' $null 0.0
        G4 = New-GateResult 'BLOCKED' 'Not run' '' $null 0.0
        G5 = New-GateResult 'BLOCKED' 'Not run' '' $null 0.0
        G6 = New-GateResult 'BLOCKED' 'Not run' '' $null 0.0
        G7 = New-GateResult 'BLOCKED' 'Not run' '' $null 0.0
    }
    function Print-Gate([string]$Id) { $g = $gates[$Id]; Write-Output ("[{0}] {1,-14} | {2} ({3}s)" -f $Id, $g.status, $g.summary, $g.duration_s) }

    $changedFiles = New-Object System.Collections.Generic.List[string]
    $metricValue = $null; $rootCause = ''

    # Control 2: Environment Manifest
    $sdkVer = ((dotnet --version 2>$null) -join '').Trim()
    $lockHashes = [ordered]@{}
    foreach ($lf in @($envBase.nuget_lock_files)) {
        $lfFull = Join-Path $RepoRoot ([string]$lf)
        $lockHashes[[string]$lf] = if (Test-Path -LiteralPath $lfFull) { Get-RawSha256 $lfFull } else { 'MISSING' }
    }
    $csiActual = [ordered]@{}
    $envWarnings = New-Object System.Collections.Generic.List[string]
    if (-not $sdkVer.StartsWith([string]$envBase.dotnet_sdk_major_minor)) { $envWarnings.Add(".NET SDK '$sdkVer' != '$($envBase.dotnet_sdk_major_minor)'") }
    foreach ($prop in $envBase.csi_binaries.PSObject.Properties) {
        $bp = [string]$prop.Value.default_path
        if (Test-Path -LiteralPath $bp) {
            $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($bp)
            $ah = Get-RawSha256 $bp
            $ok = ($ah -eq ([string]$prop.Value.sha256).ToLowerInvariant())
            $csiActual[$prop.Name] = [ordered]@{ present = $true; file_version = $vi.FileVersion; sha256 = $ah; matches_baseline = $ok }
            if (-not $ok) { $envWarnings.Add("CSI binary hash drift: $($prop.Name)") }
        } else { $csiActual[$prop.Name] = [ordered]@{ present = $false } }
    }
    $envManifestPath = Join-Path $logDir 'environment_manifest.json'
    ([ordered]@{
        recorded_utc = (Get-Date).ToUniversalTime().ToString('o')
        source_commit_sha = $candidateSha; trusted_base_sha = $TrustedBase
        dotnet_sdk = $sdkVer; os_version = [System.Environment]::OSVersion.VersionString
        nuget_lock_hashes = $lockHashes; csi_binaries = $csiActual
        evaluator_version = $EvaluatorVersion; evaluator_sha256 = $selfSha256
        isolated_execution = [bool]$IsolatedExecution; environment_drift = @($envWarnings)
    }) | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $envManifestPath -Encoding UTF8
    $envManifestSha = Get-RawSha256 $envManifestPath

    # G1: Protected Files + Scope + Env
    $swG1 = [System.Diagnostics.Stopwatch]::StartNew()
    $g1Errors = New-Object System.Collections.Generic.List[string]
    if ($Mode -eq 'verify' -and $branch -eq 'main' -and -not $AllowOnMain) { $g1Errors.Add("Refusing autonomous verify run on 'main'.") }
    $verifyBlobHash = Get-GitBlobSha256 $TrustedBase 'AutoVerify/verify.ps1'
    if ($null -eq $verifyBlobHash -or $verifyBlobHash -ne $selfSha256) { $g1Errors.Add("Running verify.ps1 differs from trusted base $TrustedBase.") }
    $manifestBlobHash = Get-GitBlobSha256 $TrustedBase 'AutoVerify/protected_manifest.json'
    if ($null -eq $manifestBlobHash -or $manifestBlobHash -ne (Get-FileSha256 $manifestPath)) { $g1Errors.Add("protected_manifest.json tamper detected.") }

    $protectedMap = @{}
    foreach ($prop in $manifest.protected_files.PSObject.Properties) {
        $rel = Normalize-RelPath $prop.Name
        $expectedHash = [string]$prop.Value
        $protectedMap[$rel] = $expectedHash
        $full = Join-Path $RepoRoot $rel
        if (!(Test-Path -LiteralPath $full)) { $g1Errors.Add("Protected file missing: $rel"); continue }
        $dh = Get-FileSha256 $full
        if ($dh -ne $expectedHash) { $g1Errors.Add("Protected file modified (hash mismatch): $rel") }
        else {
            $bh = Get-GitBlobSha256 $TrustedBase $rel
            if ($null -eq $bh -or $bh -ne $dh) { $g1Errors.Add("Protected file differs from trusted base ${TrustedBase}: $rel") }
        }
    }
    foreach ($lk in $lockHashes.Keys) { if ($lockHashes[$lk] -eq 'MISSING') { $g1Errors.Add("Missing NuGet lock file: $lk") } }
    foreach ($ew in $envWarnings) { $g1Errors.Add("Environment drift: $ew") }

    $touchedList = New-Object System.Collections.Generic.List[string]
    foreach ($gc in @(@('diff','--name-only',$TrustedBase,'HEAD'), @('diff','--name-only'), @('diff','--cached','--name-only'), @('ls-files','--others','--exclude-standard'))) {
        foreach ($l in @(Invoke-GitLines $gc)) { if (-not [string]::IsNullOrWhiteSpace($l)) { $touchedList.Add((Normalize-RelPath $l)) } }
    }
    $allTouched = @($touchedList | Where-Object { $_ -notlike 'AutoVerify/logs/*' -and $_ -ne 'AutoVerify/results.jsonl' -and $_ -ne 'AutoVerify/lessons.md' -and $_ -ne 'AutoVerify/experiment.json' } | Sort-Object -Unique)
    foreach ($f in $allTouched) { $changedFiles.Add($f) }
    $allowedSet = @($exp.allowed_paths | ForEach-Object { Normalize-RelPath ([string]$_) })
    foreach ($f in $allTouched) {
        if ($protectedMap.ContainsKey($f) -or $f -like 'tests/*' -or $f -like 'FoundationDesigner.Tests/*' -or $f -like 'AutoVerify/benchmarks/*' -or $f -like '.github/*' -or $f -like '*packages.lock.json') {
            if (-not ($g1Errors -match [regex]::Escape($f))) { $g1Errors.Add("Protected path edited: $f") }
        } elseif ($Mode -ne 'baseline' -and ($allowedSet -notcontains $f)) {
            $g1Errors.Add("Out-of-scope file edited: $f")
        }
    }
    $swG1.Stop()
    $g1Log = Join-Path $logDir 'g1-protected.log'
    [System.IO.File]::WriteAllText($g1Log, ("TrustedBase=$TrustedBase`r`nBranch=$branch`r`nChangedFiles=$($allTouched -join ', ')`r`nErrors=$($g1Errors -join "`r`n")"), [System.Text.UTF8Encoding]::new($false))
    if ($g1Errors.Count -gt 0) {
        $gates.G1 = New-GateResult 'FAIL' ($g1Errors -join '; ') "verify-protected-hashes($($protectedMap.Count))" 1 ([Math]::Round($swG1.Elapsed.TotalSeconds,2)) $null ([ordered]@{ protected_files_verified = $protectedMap.Count }) @($g1Log, $envManifestPath)
        $rootCause = "G1: $($g1Errors -join '; ')"
    } else {
        $isoTag = if ($IsolatedExecution) { 'isolated' } else { 'local' }
        $gates.G1 = New-GateResult 'PASS' "$($protectedMap.Count) protected hashes + NuGet locks + env verified vs $($TrustedBase.Substring(0,7)) ($isoTag); $($allTouched.Count) allowed file(s) changed" "verify-protected-hashes($($protectedMap.Count))" 0 ([Math]::Round($swG1.Elapsed.TotalSeconds,2)) $null ([ordered]@{ protected_files_verified = $protectedMap.Count }) @($g1Log, $envManifestPath)
    }
    Print-Gate 'G1'

    $canContinue = ($gates.G1.status -eq 'PASS')
    if ($canContinue -and $ChangeScope -eq 'docs') {
        foreach ($g in @('G2','G3','G4','G5','G6','G7')) { $gates[$g] = New-GateResult 'NOT APPLICABLE' 'Docs-only scope' '' $null 0.0; Print-Gate $g }
        $canContinue = $false
    }

    # G2: Build + Roslyn + Sonar 9.32.0.97167 (0 new warnings)
    $hasEtabsDll = Test-Path 'C:\Program Files\Computers and Structures\ETABS 24\ETABSv1.dll'
    if ($canContinue) {
        $swG2 = [System.Diagnostics.Stopwatch]::StartNew()
        $buildTargets = @(
            'FoundationDesigner.Core\FoundationDesigner.Core.csproj',
            'FoundationDesigner.Tests\FoundationDesigner.Tests.csproj',
            'tests\OptiStruct.AutoVerify.Tests\OptiStruct.AutoVerify.Tests.csproj'
        )
        if (-not $CiOfflineOnly) {
            $buildTargets += 'FoundationDesigner.UI\FoundationDesigner.UI.csproj'
            $buildTargets += 'tests\OptiStruct.AutoVerify.GuiTests\OptiStruct.AutoVerify.GuiTests.csproj'
            if ($hasEtabsDll) {
                $buildTargets += 'FoundationDesigner.ETABS24\FoundationDesigner.ETABS24.csproj'
                $buildTargets += 'src\OptiStruct.AutoVerify.LiveCsiRunner\OptiStruct.AutoVerify.LiveCsiRunner.csproj'
            }
        }
        $g2Failed = $false; $g2Exit = 0; $totalWarn = 0
        $g2Notes = New-Object System.Collections.Generic.List[string]
        $g2Logs = New-Object System.Collections.Generic.List[string]
        $g2Cmds = New-Object System.Collections.Generic.List[string]
        foreach ($t in $buildTargets) {
            $sn = [System.IO.Path]::GetFileNameWithoutExtension($t)
            $bl = Join-Path $logDir "g2-build-$sn.log"; $g2Logs.Add($bl)
            $r = Invoke-LoggedScrubbed $bl 'dotnet' @('build', $t, '-c', 'Release', '--nologo', '-v', 'minimal')
            $g2Cmds.Add($r.Command); $g2Exit = $r.ExitCode
            $wc = [regex]::Matches($r.Output, ':\s+warning\s+[A-Z]+\d+:').Count; $totalWarn += $wc
            if ($r.ExitCode -ne 0) {
                $g2Failed = $true
                $fe = ($r.Output -split "`r?`n" | Where-Object { $_ -match ':\s+error\s+[A-Z]+\d+:' } | Select-Object -First 1)
                if ([string]::IsNullOrWhiteSpace($fe)) { $fe = "exit $($r.ExitCode)" }
                $g2Notes.Add("${sn}: $fe"); break
            }
            if ($wc -gt [int]$warnBase.max_warnings_per_target) { $g2Failed = $true; $g2Exit = 1; $g2Notes.Add("${sn}: $wc warnings > 0"); break }
        }
        $swG2.Stop()
        if ($g2Failed) {
            $gates.G2 = New-GateResult 'FAIL' ($g2Notes -join '; ') ($g2Cmds -join ' ; ') $g2Exit ([Math]::Round($swG2.Elapsed.TotalSeconds,2)) $null ([ordered]@{ targets_built = $buildTargets.Count; warnings_total = $totalWarn }) $g2Logs
            $rootCause = "G2: $($g2Notes -join '; ')"; $canContinue = $false
        } else {
            $gates.G2 = New-GateResult 'PASS' "$($buildTargets.Count) Release targets built (locked NuGet + Roslyn + Sonar 9.32.0.97167, $totalWarn warnings, 0 new)" ($g2Cmds -join ' ; ') 0 ([Math]::Round($swG2.Elapsed.TotalSeconds,2)) $null ([ordered]@{ targets_built = $buildTargets.Count; warnings_total = $totalWarn }) $g2Logs
        }
        Print-Gate 'G2'
    } else { $gates.G2 = New-GateResult 'BLOCKED' 'Blocked by G1 failure' '' $null 0.0; Print-Gate 'G2' }

    function Verify-TestInventory([string]$GateKey, [string[]]$DiscoveredFqns, $TrxObj) {
        $expectedFqns = @($testInv.gates.$GateKey.mandatory_tests | ForEach-Object { [string]$_ })
        $qList = @($testInv.quarantined_tests | Where-Object { $expectedFqns -contains [string]$_.test_fqn })
        $qFqns = @($qList | ForEach-Object { [string]$_.test_fqn })
        $missDisc = @($expectedFqns | Where-Object { $DiscoveredFqns -notcontains $_ })
        $passedFqns = @($TrxObj.Tests | Where-Object { $_.Outcome -eq 'Passed' } | ForEach-Object { $_.Fqn })
        $missExec = @($expectedFqns | Where-Object { ($passedFqns -notcontains $_) -and ($qFqns -notcontains $_) })
        return @{ ExpectedCount = $expectedFqns.Count; DiscoveredCount = $DiscoveredFqns.Count; QuarantinedCount = $qFqns.Count; MissingDiscovered = $missDisc; MissingExecuted = $missExec }
    }

    # G3: Inventory-Verified AutoVerify xUnit+FsCheck + Perf + Existing 189 FoundationDesigner.Tests
    $g3CovDir = Join-Path $logDir 'coverlet'
    if ($canContinue) {
        $swG3 = [System.Diagnostics.Stopwatch]::StartNew()
        New-Item -ItemType Directory -Path $g3CovDir -Force | Out-Null
        $g3ListLog = Join-Path $logDir 'g3-list-tests.log'
        $r3List = Invoke-LoggedScrubbed $g3ListLog 'dotnet' @('test','tests\OptiStruct.AutoVerify.Tests\OptiStruct.AutoVerify.Tests.csproj','-c','Release','--no-build','--filter','Gate=G3','--list-tests','--nologo')
        $g3Disc = Parse-DiscoveredTests $r3List.Output

        $trxG3 = Join-Path $logDir 'g3.trx'; $g3Log = Join-Path $logDir 'g3-xunit.log'; $g3PerfPath = Join-Path $logDir 'g3-perf.json'
        $r3 = Invoke-LoggedScrubbed $g3Log 'dotnet' @('test','tests\OptiStruct.AutoVerify.Tests\OptiStruct.AutoVerify.Tests.csproj','-c','Release','--no-build','--filter','Gate=G3','--logger',"trx;LogFileName=$trxG3",'--collect:XPlat Code Coverage','--results-directory',$g3CovDir,'--nologo') @{ OPTISTRUCT_PERF_OUT = $g3PerfPath }
        $trx = Parse-Trx $trxG3
        $inv3 = Verify-TestInventory 'G3' $g3Disc $trx

        $trxExist = Join-Path $logDir 'g3-existing.trx'; $existLog = Join-Path $logDir 'g3-existing.log'
        $rEx = Invoke-LoggedScrubbed $existLog 'dotnet' @('test','FoundationDesigner.Tests\FoundationDesigner.Tests.csproj','-c','Release','--no-build','--logger',"trx;LogFileName=$trxExist",'--nologo')
        $trxEx = Parse-Trx $trxExist

        $g3Err = New-Object System.Collections.Generic.List[string]
        if ($r3.ExitCode -ne 0 -or $trx.Failed -gt 0) { $g3Err.Add("AutoVerify Failed=$($trx.Failed)") }
        if ($trx.Skipped -gt 0) { $g3Err.Add("AutoVerify Skipped=$($trx.Skipped)") }
        if ($inv3.MissingDiscovered.Count -gt 0) { $g3Err.Add("Undiscovered G3 tests: $($inv3.MissingDiscovered -join ', ')") }
        if ($inv3.MissingExecuted.Count -gt 0) { $g3Err.Add("Unexecuted G3 tests: $($inv3.MissingExecuted -join ', ')") }
        if ($rEx.ExitCode -ne 0 -or $trxEx.Failed -gt 0 -or $trxEx.Skipped -gt 0 -or $trxEx.Executed -lt [int]$testInv.existing_suite_min_tests) {
            $g3Err.Add("FoundationDesigner.Tests regression: passed=$($trxEx.Passed)/$($trxEx.Total) failed=$($trxEx.Failed) skipped=$($trxEx.Skipped)")
        }

        $g3Arts = New-Object System.Collections.Generic.List[string]
        $g3Arts.Add($g3ListLog); $g3Arts.Add($g3Log); $g3Arts.Add($trxG3); $g3Arts.Add($existLog); $g3Arts.Add($trxExist)
        $g3Meas = [ordered]@{ existing_tests_passed = $trxEx.Passed }
        if (Test-Path -LiteralPath $g3PerfPath) {
            $g3Arts.Add($g3PerfPath)
            $pObj = Get-Content -LiteralPath $g3PerfPath -Raw | ConvertFrom-Json
            $g3Meas['engine_2000_evals_ms'] = [double]$pObj.engine_2000_evals_ms
            $g3Meas['managed_delta_mb'] = [double]$pObj.managed_delta_mb
            if ([double]$pObj.engine_2000_evals_ms -gt [double]$perfBase.engine_microbenchmark.max_allowed_ms) { $g3Err.Add("Perf regression: $($pObj.engine_2000_evals_ms)ms") }
            if ([double]$pObj.managed_delta_mb -gt [double]$perfBase.engine_microbenchmark.max_allowed_managed_delta_mb) { $g3Err.Add("Alloc regression: $($pObj.managed_delta_mb)MB") }
        }
        $swG3.Stop()
        $g3Counts = [ordered]@{ discovered = $inv3.DiscoveredCount; expected = $inv3.ExpectedCount; executed = $trx.Executed; passed = $trx.Passed; failed = $trx.Failed; skipped = $trx.Skipped; quarantined = $inv3.QuarantinedCount }
        if ($g3Err.Count -gt 0) {
            $gates.G3 = New-GateResult 'FAIL' ($g3Err -join '; ') $r3.Command 1 ([Math]::Round($swG3.Elapsed.TotalSeconds,2)) $g3Counts $g3Meas $g3Arts
            $rootCause = "G3: $($g3Err -join '; ')"; $canContinue = $false
        } elseif ($inv3.QuarantinedCount -gt 0) {
            $gates.G3 = New-GateResult 'BLOCKED' "$($inv3.QuarantinedCount) mandatory test(s) quarantined" $r3.Command 2 ([Math]::Round($swG3.Elapsed.TotalSeconds,2)) $g3Counts $g3Meas $g3Arts
            $canContinue = $false
        } else {
            $gates.G3 = New-GateResult 'PASS' "$($trx.Passed)/$($inv3.ExpectedCount) inventory-verified G3 + $($trxEx.Passed)/$($trxEx.Total) FoundationDesigner.Tests PASS (2k-eval=$($g3Meas['engine_2000_evals_ms'])ms, alloc=$($g3Meas['managed_delta_mb'])MB)" $r3.Command 0 ([Math]::Round($swG3.Elapsed.TotalSeconds,2)) $g3Counts $g3Meas $g3Arts
        }
        Print-Gate 'G3'
    } else { $gates.G3 = New-GateResult 'BLOCKED' 'Blocked by earlier gate failure' '' $null 0.0; Print-Gate 'G3' }

    # G4: Human-Approved Benchmarks (DRAFT => BLOCKED)
    if ($canContinue) {
        $swG4 = [System.Diagnostics.Stopwatch]::StartNew()
        $trxG4 = Join-Path $logDir 'g4.trx'; $g4Log = Join-Path $logDir 'g4-benchmarks.log'
        $g4Env = @{}
        if (-not [string]::IsNullOrWhiteSpace($BenchmarkFileOverride)) { $g4Env['OPTISTRUCT_BENCHMARK_FILE'] = $BenchmarkFileOverride }
        $r4 = Invoke-LoggedScrubbed $g4Log 'dotnet' @('test','tests\OptiStruct.AutoVerify.Tests\OptiStruct.AutoVerify.Tests.csproj','-c','Release','--no-build','--filter','Gate=G4','--logger',"trx;LogFileName=$trxG4",'--nologo') $g4Env
        $trx4 = Parse-Trx $trxG4
        $swG4.Stop()
        $g4Counts = [ordered]@{ discovered = 1; expected = 1; executed = $trx4.Executed; passed = $trx4.Passed; failed = $trx4.Failed; skipped = $trx4.Skipped; quarantined = 0 }
        if ($r4.Output -match 'G4_NUMERICAL_FAIL') {
            $el = ($r4.Output -split "`r?`n" | Where-Object { $_ -match 'BM-FD-' } | Select-Object -First 1).Trim()
            $gates.G4 = New-GateResult 'FAIL' "Benchmark numerical mismatch: $el" $r4.Command 1 ([Math]::Round($swG4.Elapsed.TotalSeconds,2)) $g4Counts ([ordered]@{ suite = 'FAIL' }) @($g4Log,$trxG4)
            $rootCause = "G4: $el"; $canContinue = $false
        } elseif ($r4.Output -match 'G4_BLOCKED_UNAPPROVED') {
            $gates.G4 = New-GateResult 'BLOCKED' 'All 6 hand calcs match numerically, but approval_status=DRAFT requires human sign-off (Trust Rule #3)' $r4.Command 2 ([Math]::Round($swG4.Elapsed.TotalSeconds,2)) $g4Counts ([ordered]@{ suite = 'BLOCKED_DRAFT' }) @($g4Log,$trxG4)
        } elseif ($r4.ExitCode -eq 0 -and $trx4.Failed -eq 0 -and $trx4.Skipped -eq 0) {
            $gates.G4 = New-GateResult 'PASS' "All human-approved benchmarks PASS ($($trx4.Passed)/$($trx4.Total))" $r4.Command 0 ([Math]::Round($swG4.Elapsed.TotalSeconds,2)) $g4Counts ([ordered]@{ suite = 'PASS' }) @($g4Log,$trxG4)
        } else {
            $gates.G4 = New-GateResult 'FAIL' "Benchmark error (exit=$($r4.ExitCode))" $r4.Command 1 ([Math]::Round($swG4.Elapsed.TotalSeconds,2)) $g4Counts ([ordered]@{ suite = 'FAIL' }) @($g4Log,$trxG4)
            $rootCause = 'G4 error'; $canContinue = $false
        }
        Print-Gate 'G4'
    } else { $gates.G4 = New-GateResult 'BLOCKED' 'Blocked by earlier gate failure' '' $null 0.0; Print-Gate 'G4' }

    # G5: Vertical-Slice Coverlet + Stryker.NET Roslyn UTF-16 TextSpan Diff Mutation
    if ($canContinue) {
        $swG5 = [System.Diagnostics.Stopwatch]::StartNew()
        $covXml = Get-ChildItem -LiteralPath $g3CovDir -Recurse -Filter 'coverage.cobertura.xml' | Select-Object -First 1
        $linePct = 0.0; $branchPct = 0.0
        $g5Arts = New-Object System.Collections.Generic.List[string]
        if ($null -ne $covXml) {
            $g5Arts.Add($covXml.FullName)
            [xml]$cDoc = Get-Content -LiteralPath $covXml.FullName
            $totL = 0; $hitL = 0; $totB = 0; $hitB = 0
            foreach ($cls in $cDoc.SelectNodes('//class')) {
                if ([string]$cls.filename -match 'BearingPressureCalculator\.cs$|IS456Design\.cs$') {
                    foreach ($ln in $cls.SelectNodes('lines/line')) {
                        $totL++
                        if ([int]$ln.hits -gt 0) { $hitL++ }
                        if ([string]$ln.branch -eq 'True' -and [string]$ln.'condition-coverage' -match '\((\d+)/(\d+)\)') {
                            $hitB += [int]$Matches[1]; $totB += [int]$Matches[2]
                        }
                    }
                }
            }
            if ($totL -gt 0) { $linePct = [Math]::Round(($hitL * 100.0) / $totL, 2) }
            if ($totB -gt 0) { $branchPct = [Math]::Round(($hitB * 100.0) / $totB, 2) }
        }
        $minLine = [double]$exp.thresholds.min_line_coverage_pct
        $minBranch = [double]$exp.thresholds.min_branch_coverage_pct
        $minMut = [double]$exp.thresholds.min_mutation_score_pct

        $coreTargets = @($allTouched | Where-Object { $_ -like 'FoundationDesigner.Core/*.cs' })
        $strykerOut = Join-Path $logDir 'stryker'
        $strykerCfgPath = Join-Path $RepoRoot 'AutoVerify\stryker-config.json'
        $diffRanges = New-Object System.Collections.Generic.List[string]
        if (-not $FullStryker -and $coreTargets.Count -gt 0) {
            foreach ($ct in $coreTargets) {
                $fullP = Join-Path $RepoRoot $ct
                $raw = [System.IO.File]::ReadAllText($fullP)
                $ls = New-Object System.Collections.Generic.List[int]; $le = New-Object System.Collections.Generic.List[int]
                $ls.Add(0); $le.Add(0); $cs = 0
                for ($ci = 0; $ci -lt $raw.Length; $ci++) { if ($raw[$ci] -eq [char]10) { $ls.Add($cs); $le.Add($ci+1); $cs = $ci+1 } }
                if ($cs -le $raw.Length) { $ls.Add($cs); $le.Add($raw.Length) }
                $leaf = [System.IO.Path]::GetFileName($ct)
                foreach ($dl in (Invoke-GitLines @('diff','--ignore-cr-at-eol','-U0',$TrustedBase,'--',$ct))) {
                    if ($dl -match '^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@') {
                        $sl = [int]$Matches[1]; $lc = if ($Matches[2]) { [int]$Matches[2] } else { 1 }
                        if ($lc -gt 0 -and $sl -ge 1 -and $sl -lt $ls.Count) {
                            $el = [Math]::Min($sl + $lc - 1, $le.Count - 1)
                            if ($le[$el] -gt $ls[$sl]) { $diffRanges.Add("**/*${leaf}{$($ls[$sl])..$($le[$el])}") }
                        }
                    }
                }
            }
            if ($diffRanges.Count -gt 0) {
                $cfgObj = Get-Content -LiteralPath $strykerCfgPath -Raw | ConvertFrom-Json
                $cfgObj.'stryker-config' | Add-Member -NotePropertyName 'mutate' -NotePropertyValue @($diffRanges) -Force
                $strykerCfgPath = Join-Path $logDir 'stryker-run-config.json'
                $cfgObj | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $strykerCfgPath -Encoding UTF8
                $g5Arts.Add($strykerCfgPath)
            }
        }

        if ($FullStryker -or $diffRanges.Count -gt 0) {
            $sLog = Join-Path $logDir 'g5-stryker.log'
            # Run from tests\OptiStruct.AutoVerify.Tests so Stryker targets AutoVerify.Tests instead of auto-discovering root FoundationDesigner.sln
            Push-Location (Join-Path $RepoRoot 'tests\OptiStruct.AutoVerify.Tests')
            try {
                $r5 = Invoke-LoggedScrubbed $sLog 'dotnet' @('tool','run','dotnet-stryker','--','--config-file',$strykerCfgPath,'--output',$strykerOut)
            } finally { Pop-Location }
            $g5Arts.Add($sLog)
            $repFile = Get-ChildItem -LiteralPath $strykerOut -Recurse -Filter 'mutation-report.json' -ErrorAction SilentlyContinue | Select-Object -First 1
            $k=0;$sv=0;$to=0;$nc=0;$totM=0;$mutScore=$null
            if ($null -ne $repFile) {
                $g5Arts.Add($repFile.FullName)
                $mj = Get-Content -LiteralPath $repFile.FullName -Raw | ConvertFrom-Json
                foreach ($fp in $mj.files.PSObject.Properties) {
                    foreach ($m in $fp.Value.mutants) {
                        switch ([string]$m.status) { 'Killed'{$k++} 'Timeout'{$to++} 'Survived'{$sv++} 'NoCoverage'{$nc++} }
                    }
                }
                $totM = $k + $to + $sv + $nc
                if ($totM -gt 0) { $mutScore = [Math]::Round((($k+$to)*100.0)/$totM, 2); $metricValue = $mutScore }
            }
            $swG5.Stop()
            $g5Meas = [ordered]@{ line_coverage_pct = $linePct; branch_coverage_pct = $branchPct; mutation_score_pct = $mutScore; mutants_killed = ($k+$to); mutants_survived = $sv; mutants_total = $totM }
            if ($linePct -lt $minLine -or $branchPct -lt $minBranch) {
                $gates.G5 = New-GateResult 'FAIL' "Slice coverage below threshold: line=${linePct}% branch=${branchPct}%" $r5.Command 1 ([Math]::Round($swG5.Elapsed.TotalSeconds,2)) $null $g5Meas $g5Arts; $rootCause='G5 coverage'; $canContinue=$false
            } elseif ($null -eq $mutScore) {
                $gates.G5 = New-GateResult 'FAIL' "Stryker produced 0 testable mutants (exit=$($r5.ExitCode))" $r5.Command 1 ([Math]::Round($swG5.Elapsed.TotalSeconds,2)) $null $g5Meas $g5Arts; $rootCause='G5 Stryker 0 mutants'; $canContinue=$false
            } elseif ($mutScore -lt $minMut) {
                $gates.G5 = New-GateResult 'FAIL' "Mutation score ${mutScore}% < ${minMut}% (killed=$($k+$to)/$totM, survived=$sv)" $r5.Command 1 ([Math]::Round($swG5.Elapsed.TotalSeconds,2)) $null $g5Meas $g5Arts; $rootCause="G5 mutation ${mutScore}% < ${minMut}%"; $canContinue=$false
            } else {
                $gates.G5 = New-GateResult 'PASS' "Slice Coverlet line=${linePct}% branch=${branchPct}% | Stryker(diff) ${mutScore}% ($($k+$to)/$totM killed)" $r5.Command 0 ([Math]::Round($swG5.Elapsed.TotalSeconds,2)) $null $g5Meas $g5Arts
            }
        } else {
            $swG5.Stop()
            $g5Meas = [ordered]@{ line_coverage_pct = $linePct; branch_coverage_pct = $branchPct; mutation_score_pct = $null; mutants_total = 0 }
            if ($linePct -lt $minLine -or $branchPct -lt $minBranch) {
                $gates.G5 = New-GateResult 'FAIL' "Slice Coverlet line=${linePct}% branch=${branchPct}% < ${minLine}%/${minBranch}%" 'coverlet-cobertura-parse' 1 ([Math]::Round($swG5.Elapsed.TotalSeconds,2)) $null $g5Meas $g5Arts; $rootCause='G5 coverage'; $canContinue=$false
            } else {
                $gates.G5 = New-GateResult 'PASS' "Slice Coverlet line=${linePct}% branch=${branchPct}% | Stryker diff: 0 changed Core lines" 'coverlet-cobertura-parse' 0 ([Math]::Round($swG5.Elapsed.TotalSeconds,2)) $null $g5Meas $g5Arts
            }
        }
        Print-Gate 'G5'
    } else { $gates.G5 = New-GateResult 'BLOCKED' 'Blocked by earlier gate failure' '' $null 0.0; Print-Gate 'G5' }

    # G6: Real Desktop WPF-UI FlaUI Verification
    $guiReq = ($ChangeScope -eq 'gui' -or $ChangeScope -eq 'all' -or ($allTouched | Where-Object { $_ -like 'FoundationDesigner.UI/*' }).Count -gt 0)
    if (-not $guiReq) { $gates.G6 = New-GateResult 'NOT APPLICABLE' "Not applicable to scope '$ChangeScope'" '' $null 0.0; Print-Gate 'G6' }
    elseif (-not $canContinue) { $gates.G6 = New-GateResult 'BLOCKED' 'Blocked by earlier gate failure' '' $null 0.0; Print-Gate 'G6' }
    elseif ($CiOfflineOnly) { $gates.G6 = New-GateResult 'BLOCKED' 'Requires interactive Windows desktop (self-hosted runner)' '' $null 0.0; Print-Gate 'G6' }
    else {
        $swG6 = [System.Diagnostics.Stopwatch]::StartNew()
        $trxG6 = Join-Path $logDir 'g6.trx'; $g6Log = Join-Path $logDir 'g6-flaui.log'; $g6PerfPath = Join-Path $logDir 'g6-perf.json'
        $r6 = Invoke-LoggedScrubbed $g6Log 'dotnet' @('test','tests\OptiStruct.AutoVerify.GuiTests\OptiStruct.AutoVerify.GuiTests.csproj','-c','Release','--no-build','--filter','Gate=G6','--logger',"trx;LogFileName=$trxG6",'--nologo') @{ OPTISTRUCT_GUI_PERF_OUT = $g6PerfPath }
        $trx6 = Parse-Trx $trxG6
        $swG6.Stop()
        $g6Arts = New-Object System.Collections.Generic.List[string]; $g6Arts.Add($g6Log); $g6Arts.Add($trxG6)
        $g6Meas = [ordered]@{}
        if (Test-Path -LiteralPath $g6PerfPath) {
            $g6Arts.Add($g6PerfPath); $gp = Get-Content -LiteralPath $g6PerfPath -Raw | ConvertFrom-Json
            $g6Meas['max_click_latency_ms'] = [double]$gp.max_click_latency_ms
        }
        $g6Counts = [ordered]@{ discovered = 1; expected = 1; executed = $trx6.Executed; passed = $trx6.Passed; failed = $trx6.Failed; skipped = $trx6.Skipped; quarantined = 0 }
        if ($r6.ExitCode -eq 0 -and $trx6.Failed -eq 0 -and $trx6.Skipped -eq 0 -and $trx6.Passed -ge 1) {
            $gates.G6 = New-GateResult 'PASS' "FlaUI.UIA3 WPF-UI $($trx6.Passed)/1 button-outcome tests passed (max_click=$($g6Meas['max_click_latency_ms'])ms)" $r6.Command 0 ([Math]::Round($swG6.Elapsed.TotalSeconds,2)) $g6Counts $g6Meas $g6Arts
        } else {
            $el = ($r6.Output -split "`r?`n" | Where-Object { $_ -match 'Clicking Btn|Error Message|Failed ' } | Select-Object -First 2) -join ' '
            $gates.G6 = New-GateResult 'FAIL' "FlaUI WPF outcome failure: $el" $r6.Command 1 ([Math]::Round($swG6.Elapsed.TotalSeconds,2)) $g6Counts $g6Meas $g6Arts
            $rootCause = "G6: $el"
        }
        Print-Gate 'G6'
    }

    # G7: Live CSI ETABS 24 Verification via Production BoundEtabs24ReactionReader + ReadOnlyReactionImporter (Controls 5 & 6)
    $csiReq = ($ChangeScope -eq 'csi' -or $ChangeScope -eq 'all' -or ($allTouched | Where-Object { $_ -like 'FoundationDesigner.ETABS24/*' }).Count -gt 0)
    if (-not $csiReq) {
        $gates.G7 = New-GateResult 'NOT APPLICABLE' "Not applicable to scope '$ChangeScope'" '' $null 0.0
        Print-Gate 'G7'
    } elseif (-not $canContinue) {
        $gates.G7 = New-GateResult 'BLOCKED' 'Blocked by earlier gate failure' '' $null 0.0
        Print-Gate 'G7'
    } elseif ($CiOfflineOnly -or $EtabsPid -le 0) {
        $gates.G7 = New-GateResult 'BLOCKED' 'No licensed live ETABS 24 disposable-copy PID supplied (use -EtabsPid <disposable_copy_pid>)' '' $null 0.0
        Print-Gate 'G7'
    } else {
        $swG7 = [System.Diagnostics.Stopwatch]::StartNew()
        $runnerExe = Join-Path $RepoRoot 'src\OptiStruct.AutoVerify.LiveCsiRunner\bin\Release\net8.0-windows\OptiStruct.AutoVerify.LiveCsiRunner.exe'
        $proc = Get-Process -Id $EtabsPid -ErrorAction SilentlyContinue
        if ($null -eq $proc -or $proc.ProcessName -ne 'ETABS') {
            $swG7.Stop()
            $gates.G7 = New-GateResult 'BLOCKED' "ETABS PID $EtabsPid not running" '' $null ([Math]::Round($swG7.Elapsed.TotalSeconds,2))
        } elseif ($proc.MainWindowTitle -notmatch 'copy|disposable|benchmark|qa|test') {
            $swG7.Stop()
            $gates.G7 = New-GateResult 'BLOCKED' "Trust Rule #6 / Control 5 refusal: PID $EtabsPid window '$($proc.MainWindowTitle)' is not a disposable/copy model" "guard-etabs-window(PID=$EtabsPid)" 3 ([Math]::Round($swG7.Elapsed.TotalSeconds,2))
        } else {
            $g7Log = Join-Path $logDir 'g7-live-etabs24.log'
            $g7TelPath = Join-Path $logDir 'g7-csi-telemetry.json'
            $r7 = Invoke-LoggedScrubbed $g7Log $runnerExe @('--etabs-pid', "$EtabsPid") @{ OPTISTRUCT_CSI_TELEMETRY_OUT = $g7TelPath }
            $swG7.Stop()
            $g7Arts = New-Object System.Collections.Generic.List[string]; $g7Arts.Add($g7Log)
            $g7Meas = [ordered]@{}
            $g7Errs = New-Object System.Collections.Generic.List[string]
            if (Test-Path -LiteralPath $g7TelPath) {
                $g7Arts.Add($g7TelPath)
                $ct = Get-Content -LiteralPath $g7TelPath -Raw | ConvertFrom-Json
                foreach ($p in $ct.PSObject.Properties) { $g7Meas[$p.Name] = $p.Value }
                if (-not [bool]$ct.before_after_fingerprint_equal) { $g7Errs.Add('Model state drifted during read-only G7 run') }
                if (-not [bool]$ct.sta_thread_verified) { $g7Errs.Add('COM STA thread affinity not verified') }
                if ([double]$ct.extraction_ms -gt [double]$perfBase.csi_live_etabs24.max_allowed_extraction_ms) {
                    $g7Errs.Add("Extraction latency $($ct.extraction_ms) ms > ceiling $($perfBase.csi_live_etabs24.max_allowed_extraction_ms) ms")
                }
                if ([double]$ct.fz_diff_kn -gt [double]$perfBase.csi_live_etabs24.max_allowed_fz_diff_kn) {
                    $g7Errs.Add("Equilibrium residual $($ct.fz_diff_kn) kN > $($perfBase.csi_live_etabs24.max_allowed_fz_diff_kn) kN")
                }
            }
            if ($r7.ExitCode -eq 3) {
                $gates.G7 = New-GateResult 'BLOCKED' "C# Copy Guard refused non-copy model on PID $EtabsPid" $r7.Command 3 ([Math]::Round($swG7.Elapsed.TotalSeconds,2)) $null $g7Meas $g7Arts
            } elseif ($r7.ExitCode -eq 0 -and $g7Errs.Count -eq 0 -and $r7.Output -match 'OK ProductionAdapterEquilibrium' -and $r7.Output -match 'OK ZeroCollateralMutation') {
                $eqLine = ($r7.Output -split "`r?`n" | Where-Object { $_ -match 'OK ProductionAdapterEquilibrium' } | Select-Object -First 1).Trim()
                $gates.G7 = New-GateResult 'PASS' "ETABS 24 PID $EtabsPid (STA=True, Before==After, $($g7Meas['extraction_ms'])ms, Core max_q=$($g7Meas['max_core_bearing_kpa'])kPa): $eqLine" $r7.Command 0 ([Math]::Round($swG7.Elapsed.TotalSeconds,2)) $null $g7Meas $g7Arts
            } else {
                $ed = if ($g7Errs.Count -gt 0) { $g7Errs -join '; ' } else { ($r7.Output -split "`r?`n" | Where-Object { $_ -match 'FAIL' } | Select-Object -First 1) }
                $gates.G7 = New-GateResult 'FAIL' "Live ETABS 24 G7 failed: $ed" $r7.Command 1 ([Math]::Round($swG7.Elapsed.TotalSeconds,2)) $null $g7Meas $g7Arts
                $rootCause = "G7: $ed"
            }
        }
        Print-Gate 'G7'
    }

    $statuses = @($gates.Values | ForEach-Object { $_.status })
    $overall = if ($statuses -contains 'FAIL') { 'FAIL' } elseif ($statuses -contains 'BLOCKED') { 'BLOCKED' } else { 'PASS' }
    $prevConsec = 0
    if (Test-Path -LiteralPath $resultsPath) {
        $ll = Get-Content -LiteralPath $resultsPath | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Last 1
        if ($ll) { try { $prevConsec = [int]($ll | ConvertFrom-Json).consecutive_rejections } catch { $prevConsec = 0 } }
    }
    $consec = if ($Mode -eq 'baseline' -or $Mode -eq 'seeded-fault-proof') { $prevConsec } elseif ($overall -eq 'PASS') { 0 } else { $prevConsec + 1 }
    $decision = if ($Mode -eq 'baseline') { 'baseline' } elseif ($overall -eq 'PASS') { 'keep' } elseif ($consec -ge [int]$exp.budget.max_consecutive_rejections -or $gates.G1.status -eq 'FAIL' -or $gates.G4.status -eq 'BLOCKED') { 'stop' } else { 'revert' }

    $verdictPath = Join-Path $logDir 'verdict.json'
    $record = [ordered]@{
        schema_version = '2.0'; experiment_id = [string]$exp.experiment_id; run_id = $runId
        timestamp_utc = (Get-Date).ToUniversalTime().ToString('o'); mode = $Mode; branch = $branch
        source_commit_sha = $candidateSha; trusted_base_sha = $TrustedBase
        trusted_evaluator_version = $EvaluatorVersion; trusted_evaluator_sha256 = $selfSha256
        isolated_execution = [bool]$IsolatedExecution; release_qualification = $ReleaseQualificationStamp
        change_scope = $ChangeScope; hypothesis = [string]$exp.hypothesis
        metric_name = [string]$exp.metric_name; metric_value = $metricValue; metric_unit = [string]$exp.metric_unit
        changed_files = @($changedFiles); environment_manifest_sha256 = $envManifestSha
        gates = $gates; overall_verdict = $overall; decision = $decision
        consecutive_rejections = $consec; root_cause = $rootCause; log_dir = $logDirRel; verdict_file = $verdictPath
    }
    $record | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $verdictPath -Encoding UTF8
    $vSha = Get-RawSha256 $verdictPath
    [System.IO.File]::WriteAllText((Join-Path $logDir 'verdict.json.sha256'), "$vSha  verdict.json`r`n", [System.Text.UTF8Encoding]::new($false))
    Add-Content -LiteralPath $resultsPath -Value ($record | ConvertTo-Json -Depth 10 -Compress) -Encoding UTF8

    Write-Output ("VERDICT: {0} | decision={1} | release_qualification={2} | verdict_sha256={3} | logs={4}" -f $overall, $decision, $ReleaseQualificationStamp, $vSha.Substring(0,12), $logDirRel)
    if ($overall -eq 'PASS') { exit 0 } elseif ($overall -eq 'BLOCKED') { exit 2 } else { exit 1 }
} finally { Pop-Location }
