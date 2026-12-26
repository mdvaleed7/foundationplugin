<#
.SYNOPSIS
    Provisions external Independent Trusted Evaluator for Foundation Designer outside the git repo (Controls 1 & 7).
#>
[CmdletBinding()]
param(
    [string]$TrustedBase = 'autoverify-trusted-base',
    [string]$EvaluatorDir = '',
    [string]$AgentUserAccount = '',
    [switch]$ApplyWindowsAcl
)

$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($EvaluatorDir)) {
    $wsRoot = Split-Path (Split-Path (Split-Path $RepoRoot -Parent) -Parent) -Parent
    $EvaluatorDir = Join-Path $wsRoot 'OptiStruct-TrustedEvaluator-Foundation'
}
if ($EvaluatorDir.StartsWith($RepoRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "EvaluatorDir '$EvaluatorDir' MUST reside outside '$RepoRoot'."
}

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

Push-Location $RepoRoot
try {
    $baseSha = (git rev-parse --verify $TrustedBase 2>$null).Trim()
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($baseSha)) { throw "Could not resolve '$TrustedBase'." }
    New-Item -ItemType Directory -Path $EvaluatorDir, (Join-Path $EvaluatorDir 'evidence'), (Join-Path $EvaluatorDir 'private_benchmarks') -Force | Out-Null

    foreach ($rel in @('AutoVerify/verify.ps1', 'AutoVerify/run-trusted-evaluator.ps1')) {
        $dest = Join-Path $EvaluatorDir ([System.IO.Path]::GetFileName($rel))
        if (Test-Path -LiteralPath $dest) { attrib -R "$dest" 2>$null }
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = 'git'; $psi.Arguments = "show ${baseSha}:${rel}"; $psi.WorkingDirectory = $RepoRoot
        $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $p = [System.Diagnostics.Process]::Start($psi)
        $ms = New-Object System.IO.MemoryStream
        try {
            $p.StandardOutput.BaseStream.CopyTo($ms); $p.WaitForExit()
            if ($p.ExitCode -ne 0) { throw "git show ${baseSha}:${rel} failed." }
            [System.IO.File]::WriteAllBytes($dest, $ms.ToArray())
        } finally { $ms.Dispose() }
        attrib +R "$dest"
    }

    $lockObj = [ordered]@{
        schema_version = '1.0'
        synced_utc = (Get-Date).ToUniversalTime().ToString('o')
        trusted_base_ref = $TrustedBase; trusted_base_sha = $baseSha
        verify_ps1_sha256 = (Get-NormalizedSha256 (Join-Path $EvaluatorDir 'verify.ps1'))
        launcher_ps1_sha256 = (Get-NormalizedSha256 (Join-Path $EvaluatorDir 'run-trusted-evaluator.ps1'))
    }
    $lockPath = Join-Path $EvaluatorDir 'evaluator.lock.json'
    if (Test-Path -LiteralPath $lockPath) { attrib -R "$lockPath" 2>$null }
    $lockObj | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $lockPath -Encoding UTF8
    attrib +R "$lockPath"

    if ($ApplyWindowsAcl -and -not [string]::IsNullOrWhiteSpace($AgentUserAccount)) {
        & icacls "$EvaluatorDir" /deny "${AgentUserAccount}:(OI)(CI)(W,D,DC,WDAC,WO)"
        if ($LASTEXITCODE -ne 0) { throw "icacls failed." }
    }
    Write-Output "Provisioned external Trusted Evaluator at '$EvaluatorDir' from $TrustedBase ($($baseSha.Substring(0,7)))."
    Write-Output "  verify.ps1 SHA-256 : $($lockObj.verify_ps1_sha256)"
} finally { Pop-Location }
