#Requires -Version 7.0
param([string]$OutputDirectory='artifacts/api-compat')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
$root=(git rev-parse --show-toplevel).Trim()
if($LASTEXITCODE){throw 'Not a Git checkout'}
$out=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $out | Out-Null
$temp=Join-Path ([IO.Path]::GetTempPath()) "sysbot-compat-$PID"
New-Item -ItemType Directory -Force $temp | Out-Null
$baseline='5d330cbe85216f04d1fb7389e5f10aacf7240810'
$prior='f7292d6144eb9d1dac1f0b6d2182e96f41e52e64'
function Check([string]$name,[string]$exe,[string[]]$argsList){
    & $exe @argsList 2>&1 | Tee-Object -FilePath (Join-Path $out "$name.log") | Out-Host
    if($LASTEXITCODE){throw "$name failed ($LASTEXITCODE)"}
}
$worktrees=@()
try {
    $candidate=(git rev-parse HEAD).Trim()
    @{baseline=$baseline;prior=$prior;candidate=$candidate;tool='10.0.100'} | ConvertTo-Json | Set-Content (Join-Path $out 'commits.json')
    Check 'tool-install' 'dotnet' @('tool','install','Microsoft.DotNet.ApiCompat.Tool','--tool-path',(Join-Path $temp 'tools'),'--version','10.0.100')
    $tool=Join-Path $temp 'tools/apicompat'
    if($IsWindows){$tool+='.exe'}
    $project='src/SysBot.Base/SysBot.Base.csproj'
    Check 'candidate-build' 'dotnet' @('build',(Join-Path $root $project),'-c','Release','-o',(Join-Path $temp 'candidate'))
    $right=Join-Path $temp 'candidate/SysBot.Base.dll'
    foreach($entry in @(@{name='v25';sha=$baseline},@{name='home-prior';sha=$prior})){
        $leftRoot=Join-Path $temp $entry.name
        Check "$($entry.name)-checkout" 'git' @('worktree','add','--detach',$leftRoot,$entry.sha)
        $worktrees+= $leftRoot
        if((git -C $leftRoot rev-parse HEAD).Trim() -ne $entry.sha){throw 'Baseline mismatch'}
        $leftDir=Join-Path $temp "$($entry.name)-build"
        Check "$($entry.name)-build" 'dotnet' @('build',(Join-Path $leftRoot $project),'-c','Release','-o',$leftDir)
        $left=Join-Path $leftDir 'SysBot.Base.dll'
        # Default ApiCompat is directional; no suppression files or ignored errors.
        Check "$($entry.name)-apicompat" $tool @('-l',$left,'-r',$right)
        Get-FileHash $left,$right -Algorithm SHA256 | Format-Table -AutoSize | Out-String | Set-Content (Join-Path $out "$($entry.name)-sha256.txt")
    }
    'PASS: both fixed baseline assemblies are API-compatible with candidate' | Set-Content (Join-Path $out 'result.txt')
} finally {
    foreach($w in $worktrees){git worktree remove --force $w | Out-Host}
    Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
}
