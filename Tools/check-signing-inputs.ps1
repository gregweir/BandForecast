# Local metadata check only. Run the distribution audit separately first.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'This check needs Windows file metadata.' }
$props = [xml](Get-Content -LiteralPath "$PSScriptRoot/../Directory.Build.props" -Raw)
$version = $props.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid shared build version' }

# Never select dependencies by wildcard. Only the project's own three outputs qualify.
$files = 'BandForecast.exe','BandForecast.dll','BandForecast.Core.dll'
$records = foreach ($name in $files) {
    $file = Get-Item -LiteralPath (Join-Path $Folder $name)
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked file: $name" }
    $info = $file.VersionInfo
    if ($info.ProductName -cne 'BandForecast' -or $info.ProductVersion -cne $version -or
        $info.FileVersion -cne "$version.0") {
        throw "Unexpected signing metadata for $name ($($info.ProductName), $($info.ProductVersion), $($info.FileVersion))"
    }
    if ($file.Extension -eq '.dll') {
        $assembly = [Reflection.AssemblyName]::GetAssemblyName($file.FullName)
        if ($assembly.Name -cne $file.BaseName -or $assembly.Version.ToString() -ne "$version.0") {
            throw "Unexpected assembly identity for $name"
        }
    }
    $status = (Get-AuthenticodeSignature -LiteralPath $file.FullName).Status.ToString()
    if ($status -ne 'NotSigned') { throw "Expected unsigned input for $name, got $status" }
    [pscustomobject]@{
        File = $name
        Product = $info.ProductName
        ProductVersion = $info.ProductVersion
        FileVersion = $info.FileVersion
        Signature = $status
        SHA256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
}
$records
