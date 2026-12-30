# Verify the compiled Windows application in a new disposable client directory.
param([string]$Dist=(Join-Path $PSScriptRoot "..\dist"))
$ErrorActionPreference='Stop'
if(!(Test-Path -LiteralPath "$Dist\MoonLink.exe") -or (Test-Path -LiteralPath "$Dist\Moonlight\Moonlight Game Streaming Project")){
    throw 'Use a new, unused release build'
}
$a=Join-Path $PSScriptRoot ("..\build\window-"+[guid]::NewGuid().ToString("N").Substring(0,8))
Copy-Item -LiteralPath $Dist -Destination $a -Recurse
$a=(Resolve-Path $a).Path
$f="$a\Moonlight\Moonlight Game Streaming Project"
New-Item -ItemType Directory -Path $f -Force|Out-Null
@('[General]','mdns=false','detectnetblocking=false')|Set-Content -LiteralPath "$f\Moonlight.ini" -Encoding Ascii
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$a\Microsoft.Web.WebView2.Core.dll" "/r:$a\Microsoft.Web.WebView2.WinForms.dll" "/out:$a\TitleCheck.exe" "$PSScriptRoot\TestWindowActions.cs"
if($LASTEXITCODE){throw "check compile failed"}
$process=Start-Process -FilePath "$a\TitleCheck.exe" -WorkingDirectory $a -WindowStyle Hidden -PassThru
if(!$process.WaitForExit(40000)){throw 'Verification timed out'}
Get-Content -LiteralPath "$a\actions.txt"
Write-Host "Returned $($process.ExitCode)"
if($process.ExitCode -ne 0){throw 'Window test failed'}
