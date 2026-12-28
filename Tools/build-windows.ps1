param([string]$OfflineFeed)
$ErrorActionPreference='Stop'
function Invoke-CheckedBuild {
    param([string]$Program)
    & $Program @args
    if($LASTEXITCODE){throw "$Program failed with exit code $LASTEXITCODE"}
}
if($OfflineFeed){$OfflineFeed=(Resolve-Path -LiteralPath $OfflineFeed).Path}
if(!$env:NUGET_PACKAGES){$env:NUGET_PACKAGES="$HOME/.nuget/packages"}
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $out=(New-Item -ItemType Directory -Path "output-$([guid]::NewGuid().ToString('N').Substring(0,8))").FullName
    if($OfflineFeed){
        Invoke-CheckedBuild dotnet restore BandForecast.slnx --locked-mode --source $OfflineFeed '-p:NuGetAudit=false' '-m:1'
    }else{
        Invoke-CheckedBuild dotnet restore BandForecast.slnx --locked-mode --source https://api.nuget.org/v3/index.json '-m:1'
    }
    Invoke-CheckedBuild dotnet build BandForecast.slnx --no-restore -c Release '-m:1' '-p:UseSharedCompilation=false'
    Invoke-CheckedBuild dotnet Tests/bin/Release/net10.0/BandForecast.Tests.dll
    Invoke-CheckedBuild dotnet Desktop/bin/Release/net10.0/BandForecast.dll --check
    Invoke-CheckedBuild dotnet publish Desktop -c Release -r win-x64 --no-restore --self-contained true '-p:UseSharedCompilation=false' -o "$out/publish"
    $app=(New-Item -ItemType Directory "$out/portable").FullName
    Get-ChildItem "$out/publish" -Force | Where-Object Extension -ne '.pdb' | Copy-Item -Destination $app -Recurse
    Invoke-CheckedBuild python -B Tools/audit_distribution.py $app
    Invoke-CheckedBuild python -B Tools/check_graphics.py $app
    Invoke-CheckedBuild python -B Tools/native.py $out
    Copy-Item START-HERE.txt,PRIVACY.md,SECURITY.md,RELEASE-NOTES.md $app
    Invoke-CheckedBuild python -B Tools/pack.py $out
    "Portable folder $app"
}finally{Pop-Location}
