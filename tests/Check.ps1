# Run this after Build-MoonLink.ps1 in the same x64 developer shell.
param(
    [string]$Dist=(Join-Path $PSScriptRoot "..\dist"),
    [string]$SdkDir=(Join-Path $PSScriptRoot "..\build\webview"),
    [string]$HostArchive=(Join-Path $PSScriptRoot '..\build\Sunshine.zip'),
    [switch]$Browser,
    [switch]$NativeHud
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
$Dist=(Resolve-Path $Dist).Path
if(!(Test-Path "$Dist\Moonlight\MoonLinkCore.exe") -or (Test-Path "$Dist\Moonlight\Moonlight Game Streaming Project")){
    throw "Choose an unused release build. Use a separate empty folder for tests."
}
$test=Join-Path "$root\build" ('verify-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
Copy-Item -LiteralPath $Dist -Destination $test -Recurse
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& "$root\src\build.ps1" -OutDir $test -SdkDir $SdkDir -HostArchive $HostArchive -Verify
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /r:System.Web.Extensions.dll "/out:$test\Test.exe" "$root\src\Engine.cs" "$root\src\Preferences.cs" "$root\src\Bridge.cs" /r:System.IO.Compression.dll /r:System.Security.dll "$root\src\HostRuntime.cs" "$root\src\Hosting.cs" "$root\src\Network.cs" "$root\src\SunshineApi.cs" "$root\src\SelfTest.cs"
if($LASTEXITCODE){throw 'Could not compile bridge tests'}
Push-Location $test
try{
    & python -X utf8 "$PSScriptRoot\Library.py" $test
    if($LASTEXITCODE){throw 'Inventory test failed'}
    & python -X utf8 "$PSScriptRoot\Loopback.py" $test
    if($LASTEXITCODE){throw 'Window test failed'}
    $report=Get-Content -Raw "$test\caption-test.json" | ConvertFrom-Json
    if($report.cells.Count -ne 3 -or @($report.cells|Where-Object {!$_.fills -or !$_.clickable}).Count){throw 'Incorrect caption geometry'}
    Write-Host "PASS title area $($report.bar) px at $($report.dpi)x"
    & "$test\Test.exe" "$test\Moonlight\MoonLinkCore.exe" "$root\src\defaults.json"
    if($LASTEXITCODE){throw 'Bridge test failed'}
    if($NativeHud){
        $a="$root\core\app"
        $s="$root\core\libs\windows"
        $qtDir=(& qmake -query QT_INSTALL_PREFIX)
        & cl.exe /nologo /std:c++17 /Zc:__cplusplus /permissive- /utf-8 /O2 /MD /EHsc "/I$qtDir\include" "/I$qtDir\include\QtCore" "/I$qtDir\include\QtGui" "/I$s\include\x64\SDL2" "/I$a" "$PSScriptRoot\NativeHudTest.cpp" "$a\streaming\video\overlaymanager.cpp" "/Fe:$test\Moonlight\HudCheck.exe" /link "/LIBPATH:$qtDir\lib" "/LIBPATH:$s\lib\x64" Qt6Core.lib Qt6Gui.lib SDL2.lib /SUBSYSTEM:CONSOLE
        if($LASTEXITCODE){throw 'Could not build native HUD test'}
        & "$test\Moonlight\HudCheck.exe"
        if($LASTEXITCODE){throw 'Native HUD test failed'}
        & cl.exe /nologo /std:c++17 /utf-8 /O2 /MD /EHsc "/I$s\include\x64\SDL2" "/I$a" "$PSScriptRoot\NativeStartupTest.cpp" "/Fe:$test\Moonlight\StartupCheck.exe" /link "/LIBPATH:$s\lib\x64" SDL2.lib user32.lib gdi32.lib dwmapi.lib /SUBSYSTEM:CONSOLE
        if($LASTEXITCODE){throw 'Could not build native stream startup test'}
        & "$test\Moonlight\StartupCheck.exe"
        if($LASTEXITCODE){throw 'Native stream startup test failed'}
    }
    if($Browser){
        & "$root\src\export.ps1" -Destination "$test\MoonLink-preview.html"
        foreach($name in 'Caption.py','test_ui.py','smooth.py','HostPage.py'){
            & python -X utf8 "$PSScriptRoot\$name"
            if($LASTEXITCODE){throw "$name failed"}
        }
    }
}finally{Pop-Location}
Write-Host "Verification artifacts (do not distribute): $test"
