# Compile a private, loopback-only copy. Never reuse a directory containing a user's identity.
param(
    [string]$Dist=(Join-Path $PSScriptRoot '..\dist'),
    [string]$HostArchive=(Join-Path $PSScriptRoot '..\build\Sunshine.zip'),
    [string]$Scratch=(Join-Path $PSScriptRoot '..\build'),
    [switch]$Video
)
$ErrorActionPreference='Stop'
$Dist=(Resolve-Path -LiteralPath $Dist).Path
$HostArchive=(Resolve-Path -LiteralPath $HostArchive).Path
if(!(Test-Path "$Dist\Moonlight\MoonLinkCore.exe") -or (Test-Path "$Dist\Moonlight\Moonlight Game Streaming Project")){
    throw 'Choose a clean release directory without any device records'
}
$root=(Resolve-Path "$PSScriptRoot\..\src").Path
$dest=Join-Path $Scratch ("loopback-"+[Guid]::NewGuid().ToString("N").Substring(0,8))
New-Item -ItemType Directory -Path $dest | Out-Null
$dest=(Resolve-Path -LiteralPath $dest).Path
Write-Host "Isolated local test (never distribute) $dest"
Copy-Item -LiteralPath "$Dist\Moonlight" -Destination "$dest\Moonlight" -Recurse
$settings=New-Item -ItemType Directory -Path "$dest\Moonlight\Moonlight Game Streaming Project"
'[General]','mdns=false','detectnetblocking=false','richpresence=false' | Set-Content -LiteralPath "$settings\Moonlight.ini" -Encoding Ascii
New-Item -ItemType File -Path "$dest\host-fixture-only" | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /define:HOST_FIXTURE /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll "/resource:$HostArchive,Sunshine.zip" "/out:$dest\Fixture.exe" "$root\HostRuntime.cs" "$root\Hosting.cs" "$root\Network.cs" "$root\SunshineApi.cs" "$root\Engine.cs" "$root\Bridge.cs" "$root\Preferences.cs" "$PSScriptRoot\HostFixture.cs"
if($LASTEXITCODE){throw "Could not compile host fixture"}
$opts=@("$root\defaults.json")
if($Video){$opts+='--video'}
& "$dest\Fixture.exe" @opts
if($LASTEXITCODE){throw "Host fixture failed"}
