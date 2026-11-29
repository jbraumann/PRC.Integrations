<#
.SYNOPSIS
    Restores the unmodified PRC libraries from nuget.org into the com.prc.unity package.

.DESCRIPTION
    Builds Tools/PrcRestore/PrcRestore.csproj (one PackageReference to PRC.GRPC, which
    brings PRC.Core, Google.Protobuf and Grpc.Net.Client) and copies the resolved assemblies
    into Packages/com.prc.unity/Plugins. The PRC version is set in the csproj. PRC.Library,
    with the robot presets and their meshes, stays on the server.

    Assemblies the Unity editor already ships for its .NET 10 profile are left out, since
    two assemblies with one name stop Unity's script compilation.

    Close Unity first: the editor locks loaded plugin DLLs.
#>
param(
    # Any 'dotnet' with a .NET 10 SDK. Unity ships one, so no separate install is needed.
    [string]$Dotnet = "dotnet"
)

$ErrorActionPreference = "Stop"
$root    = Split-Path -Parent $PSScriptRoot
$project = Join-Path $PSScriptRoot "PrcRestore\PrcRestore.csproj"
$staging = Join-Path $PSScriptRoot "PrcRestore\bin\restore"
$plugins = Join-Path $root "Packages\com.prc.unity\Plugins"

# Shipped by the editor in Data/BCLExtensions/runtime/net10.0.
$providedByUnity = @(
    "Microsoft.Extensions.DependencyInjection.Abstractions.dll",
    "Microsoft.Extensions.Logging.Abstractions.dll"
)

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
& $Dotnet build $project -c Release -o $staging --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }

New-Item -ItemType Directory -Force $plugins | Out-Null
$copied = @()
Get-ChildItem $staging -Filter *.dll |
    Where-Object { $_.Name -notlike "PrcRestore*" -and $providedByUnity -notcontains $_.Name } |
    ForEach-Object {
        Copy-Item $_.FullName (Join-Path $plugins $_.Name) -Force
        $copied += "{0,-34} {1,8:N1} MB  {2}" -f $_.Name, ($_.Length / 1MB), $_.VersionInfo.FileVersion
    }

"Restored into $plugins"
$copied
