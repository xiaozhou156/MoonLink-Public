# SPDX-License-Identifier: GPL-3.0-only
param([Parameter(Mandatory)][string]$Dist,[string]$NetworkProfile="",[string]$HubDir="")
$ErrorActionPreference='Stop'
$Dist=(Resolve-Path -LiteralPath $Dist).Path
if($NetworkProfile){throw 'Public builds cannot embed a network profile'}
if(Test-Path "$Dist\MoonLink.network"){throw 'Please use a clean destination for a generic build'}
if($HubDir){[void](New-Item -ItemType Directory -Path $HubDir -Force);$HubDir=(Resolve-Path -LiteralPath $HubDir).Path}
$licensesDir=Join-Path $Dist 'Licenses'
[void](New-Item -ItemType Directory -Force -Path $licensesDir)
$old=@($env:GOOS,$env:GOARCH,$env:CGO_ENABLED)
Push-Location $PSScriptRoot
try{
    $env:GOOS='windows';$env:GOARCH='amd64';$env:CGO_ENABLED='0'
    & go mod verify
    if($LASTEXITCODE){throw 'Go dependencies failed verification'}
    & go build -mod=readonly -trimpath -buildvcs=false '-ldflags=-s -w' -o "$Dist\MoonLinkNet.exe" ./cmd/moonlink-link
    if($LASTEXITCODE){throw 'Network component build failed'}
    $deps=& go list -buildvcs=false -deps -f '{{if .Module}}{{.Module.Path}}|{{.Module.Version}}|{{.Module.Dir}}{{end}}' ./cmd/moonlink-link ./cmd/moonlink-hub
    if($LASTEXITCODE){throw 'Cannot list network dependencies'}
    $contents=@('MoonLink network',(Get-Content -Raw -Encoding UTF8 -LiteralPath "$PSScriptRoot\LICENSE"),(& go version),(Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path (& go env GOROOT) 'LICENSE')))
    foreach($item in ($deps | Where-Object {$_ -and $_ -notlike 'moonlink.local/*'} | Sort-Object -Unique)){
        $name,$version,$path=$item -split '\|'
        $docs=Get-ChildItem -LiteralPath $path -File |Where-Object {$_.Name -match '^(LICENSE|NOTICE|COPYING)(\.txt|\.md)?$'}
        if(!$docs){throw "Missing license for $name"}
        $contents+="$name $version"
        foreach($license in $docs){$contents+=(Get-Content $license.FullName -Raw -Encoding UTF8)}
    }
    [IO.File]::WriteAllText("$licensesDir\Network.txt",($contents -join ([Environment]::NewLine+[Environment]::NewLine)),[Text.UTF8Encoding]::new($false))
    if($HubDir){
        $env:GOOS='linux'
        & go build -mod=readonly -trimpath -buildvcs=false '-ldflags=-s -w' -o "$HubDir\moonlink-hub" ./cmd/moonlink-hub
        if($LASTEXITCODE){throw 'VPS binary build failed'}
        Copy-Item -LiteralPath "$PSScriptRoot\deploy\moonlink-hub.service","$PSScriptRoot\deploy\moonlink.caddy","$licensesDir\Network.txt" -Destination $HubDir -Force
    }
}finally{
    $env:GOOS,$env:GOARCH,$env:CGO_ENABLED=$old
    Pop-Location
}
