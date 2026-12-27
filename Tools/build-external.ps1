# Build the portable Windows edition in a local directory. No upload or model download.
param([string]$OfflineFeed)
$ErrorActionPreference='Stop'
function Invoke-BuildStep {
    & dotnet @args
    if($LASTEXITCODE){throw "dotnet $args failed"}
}
if($OfflineFeed){$OfflineFeed=(Resolve-Path -LiteralPath $OfflineFeed).Path}
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    if(Test-Path Desktop/PracticeOnly){throw 'Unexpected practice edition'}
    $out=(New-Item -ItemType Directory -Path "output-$([guid]::NewGuid().ToString('N').Substring(0,8))").FullName
    if($OfflineFeed){
        Invoke-BuildStep restore BandForecast.slnx --locked-mode --source $OfflineFeed '-p:NuGetAudit=false' '-m:1'
    }else{
        Invoke-BuildStep restore BandForecast.slnx --locked-mode --source https://api.nuget.org/v3/index.json '-m:1'
    }
    Invoke-BuildStep build BandForecast.slnx --no-restore -c Release '-m:1' '-p:ExternalOnly=true' '-p:UseSharedCompilation=false'
    Invoke-BuildStep Tests/bin/Release/net10.0/BandForecast.Tests.dll
    Invoke-BuildStep Desktop/bin/Release/net10.0/BandForecast.dll --check
    Invoke-BuildStep publish Desktop -c Release -r win-x64 --no-restore --self-contained true '-p:ExternalOnly=true' '-p:UseSharedCompilation=false' -o "$out/publish"
    $app=(New-Item -ItemType Directory "$out/portable").FullName
    Get-ChildItem "$out/publish" -Force | Where-Object Extension -ne '.pdb' | Copy-Item -Destination $app -Recurse
    Copy-Item README.md $app
    $version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid build version'}
    $zip="$out/BandForecast-$version-win-x64.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($app,$zip)
    Get-FileHash $zip
    "Portable folder: $app"
}finally{Pop-Location}

