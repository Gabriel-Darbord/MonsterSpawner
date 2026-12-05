$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$core=[Reflection.Assembly]::LoadFrom((Join-Path $root 'vendor/SharpPluginLoader/nativePC/plugins/CSharp/Loader/SharpPluginLoader.Core.dll'))
$lab=[Reflection.Assembly]::LoadFrom((Join-Path $root 'artifacts/coop-lab/runtime/MonsterSpawner.dll'))
$type=$lab.GetType('MonsterSpawner.Plugin',$true)
$map=$type.GetInterfaceMap($core.GetType('SharpPluginLoader.Core.IPlugin',$true))
$callbacks=@('OnLoad','OnUnload','OnUpdate','OnImGuiFreeRender','OnQuestEnter','OnQuestLeave','OnMonsterInitialized','OnMonsterDestroy','OnMonsterDeath','OnSendPacket','OnReceivePacket')
foreach($name in $callbacks) {
    $index=[Array]::FindIndex($map.InterfaceMethods,[Predicate[Reflection.MethodInfo]]{param($method) $method.Name -eq $name})
    if($index -lt 0 -or $map.TargetMethods[$index].DeclaringType -ne $type) { throw "Lab callback missing: $name" }
}
Write-Output "Verified co-op lab $($lab.GetName().Version): $($callbacks.Count) callbacks; no native code invoked."
