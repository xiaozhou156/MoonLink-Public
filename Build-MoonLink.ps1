# Build in a VS 2022 x64 Native Tools console with Qt 6.12.0 (MSVC 2022, x64) in PATH.
param(
    [string]$BuildDir=(Join-Path $PSScriptRoot "build"),
    [string]$OutDir=(Join-Path $PSScriptRoot "dist"),
    [string]$SdkDir=(Join-Path $PSScriptRoot "build\webview"),
    [string]$ArchiveDir=(Join-Path $PSScriptRoot "build\cache"),
    [switch]$PackageOnly,
    [switch]$PersonalNetwork,
    [string]$NetworkProfile=""
)
$ErrorActionPreference="Stop"
if($PersonalNetwork -or $NetworkProfile){throw 'Public builds cannot embed a network profile'}
if((Test-Path -LiteralPath $OutDir) -and (Get-ChildItem -Force -LiteralPath $OutDir -ErrorAction Stop)){throw 'Public builds require an empty output directory'}
$root=$PSScriptRoot
$deps=Join-Path $root 'core\libs\windows'
if((Test-Path "$OutDir\Moonlight\Moonlight Game Streaming Project") -or (Test-Path "$OutDir\Moonlight\Moonlight.exe")){
    throw "Choose an empty build output. Existing portable data must not be distributed."
}
foreach($dir in $ArchiveDir,$OutDir,$BuildDir){ New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$BuildDir=(Resolve-Path -LiteralPath $BuildDir).Path
$OutDir=(Resolve-Path -LiteralPath $OutDir).Path
$ArchiveDir=(Resolve-Path -LiteralPath $ArchiveDir).Path
function Get-MoonLinkArchive([string]$name,[string]$url,[string]$hash){
    $p=Join-Path $ArchiveDir $name
    if(!(Test-Path $p)){
        & curl.exe -fsSL --retry 3 $url -o $p
        if($LASTEXITCODE){throw "Cannot fetch $name"}
    }
    if((Get-FileHash $p -Algorithm SHA256).Hash -ne $hash){throw "Checksum mismatch on $name"}
    return $p
}
if(!$PackageOnly){
    $dependencies=Get-MoonLinkArchive 'deps.zip' 'https://github.com/moonlight-stream/moonlight-qt-deps/releases/download/v19/windows-x64.zip' '65ff1bd439222e1e2750054f960dcd6fac46190027da16db7403e345c295f10f'
    Expand-Archive -LiteralPath $dependencies -DestinationPath $deps -Force
    Push-Location $BuildDir
    try {
        & qmake "$root\core\moonlight-qt.pro" "CONFIG+=release"
        if($LASTEXITCODE){throw "qmake failed"}
        & nmake /nologo /f Makefile release
        if($LASTEXITCODE){throw "Core build failed"}
    }finally{Pop-Location}
}
$portable=Get-MoonLinkArchive 'combined.zip' 'https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightPortable-x64-6.2.0.zip' '6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf'
$player=Join-Path $OutDir 'Moonlight'
New-Item -ItemType Directory -Path $player -Force|Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead($portable)
try {
    foreach($entry in $archive.Entries){
        $name=$entry.FullName.Replace('\','/')
        # Only the unmodified runtime dependencies and platform plugins are needed.
        if($name -notmatch '^(?:[A-Za-z0-9_.-]+\.dll|gamecontrollerdb\.txt|portable\.dat|(?:iconengines|imageformats|networkinformation|platforms|tls)/[A-Za-z0-9_.-]+\.dll)$'){continue}
        if($name -match '^Qt6(?:Quick|Qml|OpenGL)' -or $name -eq "AntiHooking.dll" -or $name -eq 'SDL2_ttf.dll'){continue}
        $path=Join-Path $player $name
        New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force|Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$path,$true)
    }
}finally{$archive.Dispose()}
if(!(Test-Path "$player\portable.dat")){New-Item -ItemType File "$player\portable.dat"|Out-Null}
Copy-Item "$BuildDir\app\release\MoonLinkCore.exe" $player -Force
Copy-Item "$BuildDir\AntiHooking\release\AntiHooking.dll" $player -Force
$sun=Get-MoonLinkArchive 'Sunshine-Windows-AMD64-installer.msi' 'https://github.com/SunshineStream/Sunshine/releases/download/v2026.914.233613/Sunshine-Windows-AMD64-installer.msi' '1d7fed8beecd5889dc7ff14cf9f42d6d38f37c3066c13c6c2a5f4e91847e0ccf'
& python -X utf8 "$root\tools\prepare_host.py" $sun "$BuildDir\Sunshine.zip"
if($LASTEXITCODE){throw 'Cannot prepare embedded Sunshine runtime'}
& "$root\src\build.ps1" -OutDir $OutDir -SdkDir $SdkDir -HostArchive "$BuildDir\Sunshine.zip"
Copy-Item "$root\core\LICENSE" "$OutDir\Moonlight-GPL-3.0.txt" -Force
Copy-Item "$root\docs\*.md" $OutDir -Force
$third=Join-Path $OutDir 'Licenses'
New-Item -ItemType Directory -Force -Path $third|Out-Null
Copy-Item -LiteralPath "$root\tools\Sunshine-LICENSE.txt" -Destination "$third\Sunshine.txt" -Force
foreach($item in @(
    @('SDL_GameControllerDB','app\SDL_GameControllerDB\LICENSE'),
    @('qmdnsengine','qmdnsengine\qmdnsengine\LICENSE.txt'),
    @('moonlight-common-c','moonlight-common-c\moonlight-common-c\LICENSE.txt'),
    @('enet','moonlight-common-c\moonlight-common-c\enet\LICENSE'),
    @('nanors','moonlight-common-c\moonlight-common-c\nanors\LICENSE'),
    @('h264bitstream','h264bitstream\LICENSE')
)){
    Copy-Item -LiteralPath (Join-Path "$root\core" $item[1]) -Destination (Join-Path $third ($item[0]+'.txt')) -Force
}
& "$root\link\build.ps1" -Dist $OutDir -HubDir "$BuildDir\hub"
& "$root\src\export.ps1" -Destination "$BuildDir\MoonLink-preview.html"
Write-Host "Ready: $OutDir\MoonLink.exe"
