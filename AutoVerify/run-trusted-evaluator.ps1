<#
.SYNOPSIS
    Out-of-workspace Independent Trusted Evaluator Launcher for Foundation Designer (Controls 1, 3, 7, 8, 9).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$TargetRepo,
    [ValidateSet('verify', 'baseline', 'seeded-fault-proof')]
    [string]$Mode = 'verify',
    [string]$TrustedBase = '',
    [ValidateSet('engine', 'gui', 'csi', 'docs', 'all')]
    [string]$ChangeScope = '',
    [int]$EtabsPid = 0,
    [switch]$CiOfflineOnly,
    [switch]$FullStryker,
    [string]$RunTag = '',
    [switch]$AllowOnMain
)

$ErrorActionPreference = 'Stop'
$EvalRoot = $PSScriptRoot
$LockPath = Join-Path $EvalRoot 'evaluator.lock.json'
$VerifyPath = Join-Path $EvalRoot 'verify.ps1'
$EvidenceRoot = Join-Path $EvalRoot 'evidence'

function Get-NormalizedSha256([string]$Path) {
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $start = if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { 3 } else { 0 }
    $ms = New-Object System.IO.MemoryStream
    try {
        for ($i = $start; $i -lt $bytes.Length; $i++) {
            if ($bytes[$i] -eq 0x0D -and ($i + 1) -lt $bytes.Length -and $bytes[$i + 1] -eq 0x0A) { continue }
            $ms.WriteByte($bytes[$i])
        }
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try { return ([BitConverter]::ToString($sha.ComputeHash($ms.ToArray())) -replace '-', '').ToUpperInvariant() }
        finally { $sha.Dispose() }
    } finally { $ms.Dispose() }
}

$resolvedEval = (Resolve-Path -LiteralPath $EvalRoot).Path.TrimEnd('\')
$resolvedRepo = (Resolve-Path -LiteralPath $TargetRepo).Path.TrimEnd('\')
if ($resolvedEval.StartsWith($resolvedRepo, [System.StringComparison]::OrdinalIgnoreCase)) {
    Write-Error "FAIL-CLOSED (Control 1): Trusted evaluator '$resolvedEval' MUST reside outside repository '$resolvedRepo'."
    exit 1
}
if (!(Test-Path -LiteralPath $LockPath) -or !(Test-Path -LiteralPath $VerifyPath)) {
    Write-Error "FAIL-CLOSED (Control 1): Missing evaluator.lock.json or verify.ps1 in '$resolvedEval'."
    exit 1
}
$lock = Get-Content -LiteralPath $LockPath -Raw | ConvertFrom-Json
$actualSha = Get-NormalizedSha256 $VerifyPath
$expectedSha = ([string]$lock.verify_ps1_sha256).Trim().ToUpperInvariant()
if ([string]::IsNullOrWhiteSpace($expectedSha) -or $actualSha -ne $expectedSha) {
    Write-Error "FAIL-CLOSED (Control 1): External verify.ps1 SHA-256 mismatch ($actualSha != $expectedSha)."
    exit 1
}

$p = @{
    Mode = $Mode; RepoRootOverride = $resolvedRepo; EvidenceRoot = $EvidenceRoot
    ExpectedEvaluatorSha256 = $expectedSha; IsolatedExecution = $true
}
if ($TrustedBase) { $p['TrustedBase'] = $TrustedBase }
if ($ChangeScope) { $p['ChangeScope'] = $ChangeScope }
if ($EtabsPid -gt 0) { $p['EtabsPid'] = $EtabsPid }
if ($CiOfflineOnly) { $p['CiOfflineOnly'] = $true }
if ($FullStryker) { $p['FullStryker'] = $true }
if ($RunTag) { $p['RunTag'] = $RunTag }
if ($AllowOnMain) { $p['AllowOnMain'] = $true }

& $VerifyPath @p
exit $LASTEXITCODE
