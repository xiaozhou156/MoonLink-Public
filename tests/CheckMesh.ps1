# SPDX-License-Identifier: GPL-3.0-only
# Two disposable profiles. Host identity, controllers and server state are separate from the installation.
param([string]$Dist=(Join-Path $PSScriptRoot '..\dist'),[string]$Build=(Join-Path $PSScriptRoot '..\build'),[switch]$Personal)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security
$Dist=(Resolve-Path $Dist).Path;$Build=(Resolve-Path $Build).Path
if(!(Test-Path "$Dist\Moonlight\MoonLinkCore.exe") -or (Test-Path "$Dist\Moonlight\Moonlight Game Streaming Project")){throw 'Use clean install media.'}
$src=(Resolve-Path "$PSScriptRoot\..\src").Path
$base=(New-Item -ItemType Directory -Path "$Build\mesh-$([Guid]::NewGuid().ToString('N').Substring(0,8))").FullName
Write-Host "Private test only $base"
if(Get-Process -Name sunshine,Apollo -ErrorAction SilentlyContinue){throw 'Another host is running.'}
$old=$env:CGO_ENABLED
Push-Location "$PSScriptRoot\..\link"
try{
 $env:CGO_ENABLED="0"
 foreach($bin in 'moonlink-hub','public-id','moonlink-link'){
    & go build -tags moonlinktest -trimpath -o "$base\$bin.exe" "./cmd/$bin"
    if($LASTEXITCODE){throw 'Fixture build failed'}
 }
}finally{Pop-Location;$env:CGO_ENABLED=$old}
foreach($letter in 'a','b'){
    $dest=Join-Path $base $letter
    Copy-Item -LiteralPath $Dist -Destination $dest -Recurse
    $settings=New-Item -ItemType Directory -Path "$dest\Moonlight\Moonlight Game Streaming Project"
    '[General]','mdns=false','detectnetblocking=false','richpresence=false' | Set-Content -LiteralPath "$settings\Moonlight.ini" -Encoding Ascii
    [void](New-Item -ItemType File -Path "$dest\side-$letter")
    [void](New-Item -ItemType Directory -Path "$dest\isolated-link")
    $key=New-Object byte[] 32
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create();$rng.GetBytes($key);$rng.Dispose()
    [IO.File]::WriteAllBytes("$dest\isolated-link\identity.dat",[Security.Cryptography.ProtectedData]::Protect($key,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser))
    if($letter -eq 'a'){$owner=[Convert]::ToBase64String($key)|& "$base\public-id.exe"}
    [Array]::Clear($key,0,32)
    Copy-Item "$base\moonlink-link.exe" -Destination "$dest\MoonLinkNet.exe" -Force
}
$profile=& "$base\moonlink-hub.exe" -endpoint '127.0.0.1:52443' -owner $owner -config "$base\test.json" init
if($LASTEXITCODE -or !$profile.StartsWith('moonlink://127.0.0.1:52443#')){throw 'Local server setup failed'}
foreach($letter in 'a','b'){[IO.File]::WriteAllText("$base\$letter\MoonLink.network",$profile,[Text.UTF8Encoding]::new($false))}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$extra=@();$testArgs=@()
if($Personal){
    $extra+=("/resource:$base\a\MoonLink.network,Personal.network")
    $testArgs+='--personal'
}
& $compiler @extra /nologo /codepage:65001 /target:exe /platform:x64 '/define:HOST_FIXTURE;TEST_HOST_WINDOW;TEST_MESH' /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$dest\Microsoft.Web.WebView2.Core.dll" "/r:$dest\Microsoft.Web.WebView2.WinForms.dll" "/resource:$Build\Sunshine.zip,Sunshine.zip" "/resource:$src\index.html,index.html" "/resource:$src\lake.png,lake.png" "/win32icon:$src\moon.ico" "/out:$base\a\MeshWindow.exe" "$src\HostRuntime.cs" "$src\Hosting.cs" "$src\Network.cs" "$src\SunshineApi.cs" "$src\Engine.cs" "$src\Bridge.cs" "$src\Preferences.cs" "$src\Window.cs" "$src\ShareNotice.cs" "$PSScriptRoot\MeshWindow.cs"
if($LASTEXITCODE){throw 'Mesh UI fixture build failed'}
Copy-Item "$base\a\MeshWindow.exe" "$base\b\MeshWindow.exe"
& python -X utf8 "$PSScriptRoot\MeshPair.py" $base @testArgs
if($LASTEXITCODE){throw 'Mesh smoke test failed'}
