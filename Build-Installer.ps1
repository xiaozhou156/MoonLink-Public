# Build the per-user MSI only. This command does not install or launch MoonLink.
param(
    [string]$Dist=(Join-Path $PSScriptRoot 'dist'),
    [string]$BuildDir=(Join-Path $PSScriptRoot 'build\setup'),
    [string]$ArchiveDir=(Join-Path $PSScriptRoot 'build\cache')
)
$ErrorActionPreference='Stop'
$Dist=(Resolve-Path -LiteralPath $Dist).Path
$version='0.6.0'
if((Get-Item -LiteralPath "$Dist\MoonLink.exe").VersionInfo.FileVersion -ne "$version.0"){throw 'The installer version must match the client'}
foreach($folder in $BuildDir,$ArchiveDir){New-Item -ItemType Directory -Force -Path $folder | Out-Null}
$BuildDir=(Resolve-Path -LiteralPath $BuildDir).Path
$zip=Join-Path $ArchiveDir 'wix.3.14.1.zip'
if(!(Test-Path -LiteralPath $zip)){
    & curl.exe -fsSL --retry 3 'https://api.nuget.org/v3-flatcontainer/wix/3.14.1/wix.3.14.1.nupkg' -o $zip
    if($LASTEXITCODE){throw 'WiX download failed'}
}
if((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne '15D50463C73DCE31FBEA5440AC33AF47E92D54D4188166D207E9E39577B8FE0F'){throw 'WiX package checksum mismatch'}
$wix="$BuildDir\wix\tools"
Expand-Archive -LiteralPath $zip -DestinationPath "$BuildDir\wix" -Force
& python -X utf8 "$PSScriptRoot\packaging\manifest.py" $Dist $BuildDir
if($LASTEXITCODE){throw 'Release validation failed'}
$msi=Join-Path $BuildDir "MoonLink-Setup-$version-x64.msi"
& "$wix\candle.exe" -nologo -arch x64 "-dVersion=$version" "-dIcon=$PSScriptRoot\src\moon.ico" "-I$BuildDir" -out "$BuildDir\Setup.wixobj" "$PSScriptRoot\packaging\MoonLink.wxs"
if($LASTEXITCODE){throw 'MSI source compile failed'}
# ICE91 targets mixed-scope packages. This package only supports the current Windows user.
& "$wix\light.exe" -nologo -sice:ICE91 -cultures:zh-cn -ext "$wix\WixUIExtension.dll" -spdb -out $msi "$BuildDir\Setup.wixobj"
if($LASTEXITCODE){throw 'MSI link failed'}
Write-Host "Created $msi"
Get-FileHash -LiteralPath $msi -Algorithm SHA256
