$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_HOME=Join-Path $root '.dotnet-home'
$env:NUGET_PACKAGES=Join-Path $root '.nuget/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
& python (Join-Path $PSScriptRoot 'ResearchCoop.py')
if ($LASTEXITCODE -ne 0) { throw 'Native packet review failed' }
$labOutput=Join-Path $root 'artifacts/coop-lab/runtime'
& (Join-Path $root '.tools/dotnet/dotnet.exe') build (Join-Path $root 'src/MonsterSpawner/MonsterSpawner.csproj') -c Release --configfile (Join-Path $root 'NuGet.Config') --nologo -p:DefineConstants=COOP_LAB -p:Version=0.6.3 -p:OutputPath=$labOutput
if ($LASTEXITCODE -ne 0) { throw 'Co-op lab compilation failed' }
& python (Join-Path $PSScriptRoot 'PackageCoopLab.py')
if ($LASTEXITCODE -ne 0) { throw 'Co-op lab packaging failed' }
