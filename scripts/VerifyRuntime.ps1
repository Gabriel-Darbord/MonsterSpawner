$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$core = [Reflection.Assembly]::LoadFrom((Join-Path $root 'vendor/SharpPluginLoader/nativePC/plugins/CSharp/Loader/SharpPluginLoader.Core.dll'))
$plugin = [Reflection.Assembly]::LoadFrom((Join-Path $root 'artifacts/runtime/MonsterSpawner.dll'))
$type = $plugin.GetType('MonsterSpawner.Plugin', $true)
$contract = $core.GetType('SharpPluginLoader.Core.IPlugin', $true)
$map = $type.GetInterfaceMap($contract)
$callbacks = @('OnLoad','OnUnload','OnUpdate','OnImGuiFreeRender','OnQuestEnter','OnQuestLeave','OnMonsterInitialized','OnMonsterDestroy','OnMonsterDeath')
foreach ($name in $callbacks) {
    $index = [Array]::FindIndex($map.InterfaceMethods, [Predicate[Reflection.MethodInfo]]{ param($method) $method.Name -eq $name })
    if ($index -lt 0 -or $map.TargetMethods[$index].DeclaringType -ne $type) { throw "Callback missing: $name" }
}
Write-Output "Verified $($plugin.GetName().Version), $($callbacks.Count) implemented callbacks against staged Core $($core.GetName().Version). No engine code invoked."
if ($plugin.GetName().Version.Major -eq 0 -and $plugin.GetName().Version.Minor -ge 3) {
    $manifest = Get-Content -LiteralPath ((Get-Content -LiteralPath (Join-Path $root 'artifacts/package.json') -Raw | ConvertFrom-Json).manifest) -Raw | ConvertFrom-Json
    $catalog = $manifest.files | Where-Object { $_.relative -like '*/SpawnCatalog.json' } | Select-Object -First 1
    $template = $type.GetNestedType('Template', [Reflection.BindingFlags]::NonPublic)
    $list = [Collections.Generic.List``1].MakeGenericType($template)
    $loaded = [System.Text.Json.JsonSerializer]::Deserialize([string](Get-Content -LiteralPath $catalog.source -Raw), $list, [System.Text.Json.JsonSerializerOptions]::new())
    if ($loaded.Count -ne $manifest.templates -or -not ($loaded | Where-Object { $_.map -eq 101 -and $_.id -eq 'em002_00' -and $_.resource })) { throw 'C# catalog deserialization failed' }
    Write-Output "Verified C# deserialization of $($loaded.Count) native map templates."
}
