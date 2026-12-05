namespace MonsterSpawner;

public enum CoopRoute { PrivateUnique, PrivateOriginalTag, NativeUnique, NativeOriginalTag }
public static class CoopRoutes
{
    public static bool CanAppendDropPop(long count)=>count>=0 && count<4;
    public static bool UsesNative(CoopRoute route)=>route is CoopRoute.NativeUnique or CoopRoute.NativeOriginalTag;
    public static bool KeepsTag(CoopRoute route)=>route is CoopRoute.PrivateOriginalTag or CoopRoute.NativeOriginalTag;
}
