#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('legacy-tcp','legacy-koi','platform','latest-tcp','latest-koi','sdk','dll','nuget','cli','cli-win-x64','docs','test','all','cli-run')]
    [string[]]$Target = @('all'),
    [string]$OutputDirectory = 'dist/docker',
    [string[]]$CliArguments = @('profiles'),
    [switch]$SkipImageBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
function Invoke-Docker([string[]]$Arguments) {
    & docker @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Docker failed (exit $LASTEXITCODE)" }
}
Push-Location $root
try {
    $out = [IO.Path]::GetFullPath($OutputDirectory, $root)
    New-Item -ItemType Directory -Force $out | Out-Null
    $targets = if ($Target -contains 'all') { @('test','legacy-tcp','legacy-koi','platform','sdk','cli','docs') } else { $Target }
    $firmware = @('legacy-tcp','legacy-koi','platform','latest-tcp','latest-koi')
    $images = @{}
    foreach ($t in $targets) {
        $kind = if ($t -in $firmware) { 'firmware' } else { 'sdk' }
        $image = "sysbot-platform-builder:$kind"
        if (-not $images.ContainsKey($kind)) {
            if (-not $SkipImageBuild) { Invoke-Docker @('build','--target',$kind,'-t',$image,$root) }
            $images[$kind] = $true
        }
        $args = @('run','--rm','--mount',"type=bind,source=$root,target=/source,readonly",'--mount',"type=bind,source=$out,target=/out",$image,$t)
        if ($t -eq 'cli-run') { $args += $CliArguments }
        Invoke-Docker $args
    }
    Write-Host "Local output: $out"
} finally { Pop-Location }
