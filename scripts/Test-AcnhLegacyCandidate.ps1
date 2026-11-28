#Requires -Version 7.0
param([ValidateSet('bundled','v25','candidate')][string]$Mode='candidate',[string]$OutputDirectory='artifacts/acnh-compat')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
$root=(git rev-parse --show-toplevel).Trim()
$out=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $out | Out-Null
$temp=Join-Path ([IO.Path]::GetTempPath()) "sysbot-acnh-$PID"
New-Item -ItemType Directory -Force $temp | Out-Null
$acnhSha='11b61e8868752ba8fbd990837f90dd72104d1045'
$sdkSha=if($Mode -eq 'bundled'){'bundled-acnh-dll'}elseif($Mode -eq 'v25'){'5d330cbe85216f04d1fb7389e5f10aacf7240810'}else{(git rev-parse HEAD).Trim()}
function Check([string]$name,[string]$exe,[string[]]$argsList){
    & $exe @argsList 2>&1 | Tee-Object -FilePath (Join-Path $out "$name.log") | Out-Host
    if($LASTEXITCODE){throw "$name failed ($LASTEXITCODE)"}
}
$worktree=$false
try {
    $sdkRoot=$root
    if($Mode -eq 'v25'){
        $sdkRoot=Join-Path $temp 'sdk'
        Check 'sdk-checkout' 'git' @('worktree','add','--detach',$sdkRoot,$sdkSha)
        $worktree=$true
    }
    $sdkOut=Join-Path $temp 'sdk-build'
    if($Mode -ne 'bundled'){
        if((git -C $sdkRoot rev-parse HEAD).Trim() -ne $sdkSha){throw 'SDK revision mismatch'}
        Check 'sdk-build' 'dotnet' @('build',"$sdkRoot/src/SysBot.Base/SysBot.Base.csproj",'-c','Release','-o',$sdkOut)
    }
    $acnh=Join-Path $temp 'acnh'
    Check 'consumer-clone' 'git' @('clone','--no-checkout','https://github.com/969981/SysBot.ACNHOrders.git',$acnh)
    Check 'consumer-checkout' 'git' @('-C',$acnh,'checkout','--detach',$acnhSha)
    if((git -C $acnh rev-parse HEAD).Trim() -ne $acnhSha){throw 'ACNH revision mismatch'}
    # Only in this disposable checkout: use the candidate SDK and align its direct dependencies.
    # No changes to application business logic or tracked dependency binaries.
    $original=Join-Path $acnh 'deps/SysBot.Base.dll'
    $originalHash=(Get-FileHash $original -Algorithm SHA256).Hash
    $project=Join-Path $acnh 'SysBot.ACNHOrders.csproj'
    $dll=$original
    if($Mode -ne 'bundled'){
    $dll=Join-Path $sdkOut 'SysBot.Base.dll'
    # Diagnostic only: capture the full ACNH-fork API delta before replacing DLL.
    # A failed comparison is evidence, not a reason to skip the actual compile.
    Check 'api-tool-install' 'dotnet' @('tool','install','Microsoft.DotNet.ApiCompat.Tool','--tool-path',(Join-Path $temp 'tools'),'--version','10.0.100')
    $tool=Join-Path $temp 'tools/apicompat'
    if($IsWindows){$tool+='.exe'}
    & $tool -l $original -r $dll 2>&1 | Tee-Object -FilePath (Join-Path $out 'acnh-fork-api-delta.log') | Out-Host
    $apiExit=$LASTEXITCODE
    $apiExit | Set-Content (Join-Path $out 'acnh-fork-api-delta-exit.txt')
    Copy-Item $dll $original -Force
    $xml=[xml](Get-Content $project -Raw)
    $nlog=$xml.SelectSingleNode("//PackageReference[@Include='NLog']")
    if(!$nlog){throw 'Expected NLog dependency absent'}
    $nlog.SetAttribute('Version','5.4.0')
    $lib=$xml.CreateElement('PackageReference')
    $lib.SetAttribute('Include','LibUsbDotNet');$lib.SetAttribute('Version','2.2.75')
    $null=$nlog.ParentNode.AppendChild($lib);$xml.Save($project)
    }
    @{mode=$Mode;sdkCommit=$sdkSha;consumerCommit=$acnhSha;bundledDllSha256=$originalHash;runtimeSha256=(Get-FileHash $dll -Algorithm SHA256).Hash;scope='compile-only; disposable checkout; no device operations'} | ConvertTo-Json | Set-Content (Join-Path $out 'provenance.json')
    Check 'consumer-build' 'dotnet' @('build',$project,'-c','Release')
    $actual=Join-Path $acnh 'bin/Release/net10.0/SysBot.Base.dll'
    if((Get-FileHash $actual -Algorithm SHA256).Hash -ne (Get-FileHash $dll -Algorithm SHA256).Hash){throw 'Resolved runtime SDK mismatch'}
    'PASS: public ACNHOrders legacy consumer compile and runtime DLL identity' | Set-Content (Join-Path $out 'result.txt')
} finally {
    if($worktree){git worktree remove --force $sdkRoot | Out-Host}
    Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
}
