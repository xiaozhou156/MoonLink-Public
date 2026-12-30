param([string]$OutDir=(Join-Path $PSScriptRoot 'bin'), [string]$SdkDir=(Join-Path $PSScriptRoot 'webview'), [string]$HostArchive=(Join-Path $PSScriptRoot '..\build\Sunshine.zip'), [switch]$Verify, [string]$PersonalProfile="")
$ErrorActionPreference='Stop'
if($PersonalProfile){throw 'Public builds cannot embed a network profile'}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(!(Test-Path (Join-Path $SdkDir 'lib\net462\Microsoft.Web.WebView2.Core.dll'))){
    $archive=Join-Path $PSScriptRoot 'webview2-1.0.3405.78.zip'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.3405.78/microsoft.web.webview2.1.0.3405.78.nupkg' -OutFile $archive
    if ((Get-FileHash $archive).Hash -ne 'D035807B2AABA871E8C014759626F566E96934E6CE6F0587056EE81D5228C373'){throw 'WebView2 SDK checksum mismatch'}
    Expand-Archive -LiteralPath $archive -DestinationPath $SdkDir
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir=(Resolve-Path -LiteralPath $OutDir).Path
$core='Microsoft.Web.WebView2.Core.dll'
$forms='Microsoft.Web.WebView2.WinForms.dll'
foreach($dll in $core,$forms){Copy-Item -LiteralPath (Join-Path $SdkDir "lib\net462\$dll") -Destination $OutDir -Force}
Copy-Item -LiteralPath (Join-Path $SdkDir 'runtimes\win-x64\native\WebView2Loader.dll') -Destination $OutDir -Force
foreach($doc in 'LICENSE.txt','NOTICE.txt'){Copy-Item -LiteralPath (Join-Path $SdkDir $doc) -Destination (Join-Path $OutDir "WebView2-$doc") -Force}
$opts=@('/nologo','/codepage:65001','/target:winexe','/platform:x64','/optimize+','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll',"/r:$OutDir\$core","/r:$OutDir\$forms","/resource:$PSScriptRoot\index.html,index.html","/resource:$PSScriptRoot\lake.png,lake.png","/win32icon:$PSScriptRoot\moon.ico")
$HostArchive=(Resolve-Path -LiteralPath $HostArchive).Path
$opts+="/resource:$HostArchive,Sunshine.zip",'/r:System.IO.Compression.dll','/r:System.Security.dll'
$target='MoonLink.exe'

if($Verify){$opts+='/define:TEST_WINDOW';$target='CheckUI.exe'}
& $compiler @opts "/out:$OutDir\$target" "$PSScriptRoot\Engine.cs" "$PSScriptRoot\Bridge.cs" "$PSScriptRoot\Preferences.cs" "$PSScriptRoot\Window.cs" "$PSScriptRoot\Hosting.cs" "$PSScriptRoot\Network.cs" "$PSScriptRoot\ShareNotice.cs" "$PSScriptRoot\SunshineApi.cs" "$PSScriptRoot\HostRuntime.cs"
if ($LASTEXITCODE -ne 0){throw 'Build failed'}
Write-Host "Built $OutDir\$target"
