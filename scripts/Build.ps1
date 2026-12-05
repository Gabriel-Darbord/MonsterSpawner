$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$config = Get-Content -LiteralPath (Join-Path $projectRoot 'config.json') -Raw | ConvertFrom-Json
if ($config.dynamicProof) { throw 'The deferred proof is retired; select onDemand to build the current runtime.' }
if ($config.dynamicProof -or $config.onDemand) {
    $dotnet = Join-Path $projectRoot '.tools/dotnet/dotnet.exe'
    $env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-home'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:NUGET_PACKAGES = Join-Path $projectRoot '.nuget/packages'
    & $dotnet build (Join-Path $projectRoot 'src/MonsterSpawner/MonsterSpawner.csproj') -c Release --configfile (Join-Path $projectRoot 'NuGet.Config') --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Dynamic plugin build failed.' }
    & $dotnet run --project (Join-Path $projectRoot 'tools/SlotChecks/SlotChecks.csproj') -c Release --configfile (Join-Path $projectRoot 'NuGet.Config')
    if ($LASTEXITCODE -ne 0) { throw 'Deferred-slot policy checks failed.' }
    $runtime = Join-Path $projectRoot 'artifacts/runtime'
    New-Item -ItemType Directory -Path $runtime -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $projectRoot 'src/MonsterSpawner/bin/Release/net8.0/MonsterSpawner.dll') -Destination $runtime -Force
    if ($config.onDemand) {
        & python (Join-Path $PSScriptRoot 'PrepareActivationEvidence.py')
        if ($LASTEXITCODE -ne 0) { throw 'Activation evidence check failed.' }
        Copy-Item -LiteralPath (Join-Path $projectRoot 'artifacts/native-research/activation-evidence/layout.json') -Destination (Join-Path $runtime 'RuntimeLayout.json') -Force
    } else {
        Copy-Item -LiteralPath (Join-Path $projectRoot 'artifacts/native-research/holder-evidence/creation-review.json') -Destination (Join-Path $runtime 'RuntimeLayout.json') -Force
    }
    @{traceDirectory=(Join-Path $projectRoot 'artifacts/traces')} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runtime 'MonsterSpawner.settings.json') -Encoding utf8
}
if (-not (Test-Path -LiteralPath (Join-Path $projectRoot 'artifacts/catalog.json'))) {
    & python (Join-Path $PSScriptRoot 'PrepareAssets.py')
    if ($LASTEXITCODE -ne 0) { throw 'Native asset catalog preparation failed.' }
}
if ($config.onDemand) {
    if (-not (Test-Path -LiteralPath (Join-Path $projectRoot 'artifacts/full-catalog.json'))) {
        & python (Join-Path $PSScriptRoot 'ExpandCatalog.py')
        if ($LASTEXITCODE -ne 0) { throw 'Full catalog extraction failed.' }
    }
    & python (Join-Path $PSScriptRoot 'BuildDynamic.py')
}
else { & python (Join-Path $PSScriptRoot 'spawner.py') }
if ($LASTEXITCODE -ne 0) { throw 'Preset build failed.' }
