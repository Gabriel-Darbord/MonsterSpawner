namespace MonsterSpawner;

// Startup-only: disabling capture after hooks are installed is not the same control.
public sealed class CoopLabSettings
{
    public bool NativeSerializerHooks { get; set; }
    public bool GuardLateJoinDropPop { get; set; } = true;
}
