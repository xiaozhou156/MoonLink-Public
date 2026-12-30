param([string]$Destination = (Join-Path $PSScriptRoot 'MoonLink-preview.html'))
$ErrorActionPreference = 'Stop'
$html = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'index.html'))
$img = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'lake.png')))
$html = $html.Replace('url(lake.png)', ('url(data:image/png;base64,'+$img+')'))
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Destination), $html, [Text.UTF8Encoding]::new($false))
