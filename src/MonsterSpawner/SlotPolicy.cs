namespace MonsterSpawner;

public static class PauseReadiness
{
    public static int Next(int remaining,bool initialized,bool drawing)=>initialized && drawing?Math.Max(0,remaining-1):remaining;
}

public static class MapRows
{
    // This bounds only the native map's five row widgets, never world actors.
    public static bool CanUpdate(int index)=>(uint)index<5;
}

public static class BehaviorCapacity
{
    // Native sLifeSim reset initializes 192 group and 512 target free indices.
    // Keep headroom for ordinary native requests in the same update.
    public static bool Fits(long groups,long targets,int neededGroups,int neededTargets)
    {
        if(groups<0 || groups>192 || targets<0 || targets>512 || neededGroups<0 || neededGroups>192 || neededTargets<0 || neededTargets>512) return false;
        return (neededGroups==0 || groups>=neededGroups+2) && (neededTargets==0 || targets>=neededTargets+16);
    }
}

public static class PreparedTag
{
    // Native setter source is a C string, unlike the actor's length-prefixed tag.
    public static string? Parse(ReadOnlySpan<byte> source)
    {
        if (source.Length < 13 || source[12] != 0) return null;
        var tag = System.Text.Encoding.ASCII.GetString(source[..12]);
        return tag.StartsWith("msp_", StringComparison.Ordinal) &&
            uint.TryParse(tag.AsSpan(4), System.Globalization.NumberStyles.HexNumber, null, out var id) && id < 5 ? tag : null;
    }
}

public enum SlotState { Pending, Attempted, Spawned, Failed, Destroyed }

// A captured normal engine creation gets at most one explicit release attempt.
public sealed class SlotPolicy(int epoch)
{
    public SlotState State { get; private set; } = SlotState.Pending;
    public bool Begin(int currentEpoch, bool correctThread, bool correctQuest, bool emptyHolder, bool identityMatches)
    {
        if (State != SlotState.Pending || currentEpoch != epoch || !correctThread || !correctQuest || !emptyHolder || !identityMatches)
            return false;
        State = SlotState.Attempted; // Spend before native invocation, including failure.
        return true;
    }
    public void Observe(bool success) { if (State == SlotState.Attempted) State = success ? SlotState.Spawned : SlotState.Failed; }
    public void Destroy() => State = SlotState.Destroyed;
}

public sealed class FreshKey
{
    private bool _released = true;
    public bool Poll(bool focused, bool down)
    {
        if (!focused) { _released = false; return false; }
        if (!down) { _released = true; return false; }
        if (!_released) return false;
        _released = false; return true;
    }
}
