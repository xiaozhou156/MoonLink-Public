# Two independent UI instances take turns hosting and controlling an isolated local stream.
param(
    [string]$Dist=(Join-Path $PSScriptRoot '..\dist'),
    [string]$HostArchive=(Join-Path $PSScriptRoot '..\build\Sunshine.zip'),
    [string]$Scratch=(Join-Path $PSScriptRoot '..\build')
)
$ErrorActionPreference='Stop'
$Dist=(Resolve-Path -LiteralPath $Dist).Path
$HostArchive=(Resolve-Path -LiteralPath $HostArchive).Path
if(!(Test-Path "$Dist\Moonlight\MoonLinkCore.exe") -or (Test-Path "$Dist\Moonlight\Moonlight Game Streaming Project")){
    throw 'Choose a clean release directory without any device records'
}
$root=(Resolve-Path "$PSScriptRoot\..\src").Path
$base=Join-Path $Scratch ("two-way-"+[Guid]::NewGuid().ToString("N").Substring(0,8))
New-Item -ItemType Directory -Path $base|Out-Null
$base=(Resolve-Path -LiteralPath $base).Path
Write-Host "Isolated two-window test (never distribute) $base"
foreach($letter in 'a','b'){
    $dest=Join-Path $base $letter
    Copy-Item -LiteralPath $Dist -Destination $dest -Recurse
    $settings=New-Item -ItemType Directory -Path "$dest\Moonlight\Moonlight Game Streaming Project"
    '[General]','mdns=false','detectnetblocking=false','richpresence=false' | Set-Content -LiteralPath "$settings\Moonlight.ini" -Encoding Ascii
    New-Item -ItemType File -Path "$dest\side-$letter" | Out-Null
}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 '/define:HOST_FIXTURE;TEST_HOST_WINDOW' /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$dest\Microsoft.Web.WebView2.Core.dll" "/r:$dest\Microsoft.Web.WebView2.WinForms.dll" "/resource:$HostArchive,Sunshine.zip" "/resource:$root\index.html,index.html" "/resource:$root\lake.png,lake.png" "/win32icon:$root\moon.ico" "/out:$base\a\TwoWindows.exe" "$root\HostRuntime.cs" "$root\Hosting.cs" "$root\Network.cs" "$root\SunshineApi.cs" "$root\Engine.cs" "$root\Bridge.cs" "$root\Preferences.cs" "$root\Window.cs" "$root\ShareNotice.cs" "$PSScriptRoot\TwoWindows.cs"
if($LASTEXITCODE){throw "Could not compile dual UI fixture"}
Copy-Item -LiteralPath "$base\a\TwoWindows.exe" -Destination "$base\b\TwoWindows.exe"
& python -X utf8 "$PSScriptRoot\TwoWay.py" $base
if($LASTEXITCODE){throw "Bidirectional test failed"}
