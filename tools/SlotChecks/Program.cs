using MonsterSpawner;
void Check(bool value, string why) { if (!value) throw new Exception(why); }
var routes=Enum.GetValues<CoopRoute>();
Check(!new CoopLabSettings().NativeSerializerHooks,"Default lab installs serializer hooks");
Check(!System.Text.Json.JsonSerializer.Deserialize<CoopLabSettings>("{}")!.NativeSerializerHooks,"Omitted setting installs serializer hooks");
Check(System.Text.Json.JsonSerializer.Deserialize<CoopLabSettings>("{\"NativeSerializerHooks\":true}")!.NativeSerializerHooks,"Observer startup setting ignored");
Check(new CoopLabSettings().GuardLateJoinDropPop,"Late-join drop guard default disabled");
foreach(var count in new long[] {0,1,2,3}) Check(CoopRoutes.CanAppendDropPop(count),"Valid drop-sync slot refused");
foreach(var count in new long[] {-1,4,5,6,128,long.MaxValue}) Check(!CoopRoutes.CanAppendDropPop(count),"Out-of-bounds drop-sync append accepted");
Check(routes.Length==4 && routes.Select(r=>(CoopRoutes.UsesNative(r),CoopRoutes.KeepsTag(r))).Distinct().Count()==4,"Co-op matrix does not cover all template/tag combinations");
Check(!CoopRoutes.UsesNative(CoopRoute.PrivateUnique) && !CoopRoutes.KeepsTag(CoopRoute.PrivateUnique),"Control route changed");
Check(CoopRoutes.UsesNative(CoopRoute.NativeOriginalTag) && CoopRoutes.KeepsTag(CoopRoute.NativeOriginalTag),"Native/native route is not isolated");
var warm=3;
Check(PauseReadiness.Next(warm,false,true)==3 && PauseReadiness.Next(warm,true,false)==3,"Paused before initialization/draw readiness");
for(var i=0;i<3;i++) { warm=PauseReadiness.Next(warm,true,true); Check(warm==2-i,"Incorrect render warmup countdown"); }
Check(PauseReadiness.Next(0,true,true)==0,"Warmup underflow");
foreach(var index in Enumerable.Range(0,5)) Check(MapRows.CanUpdate(index),"Valid native map row refused");
foreach(var index in new[] {-1,5,6,8,120,int.MaxValue}) Check(!MapRows.CanUpdate(index),"Out-of-bounds native map row accepted");
Check(BehaviorCapacity.Fits(192,512,7,45),"Valid behavior budget refused");
Check(!BehaviorCapacity.Fits(0,512,1,1),"Empty native group free list accepted");
Check(!BehaviorCapacity.Fits(192,0,1,1),"Empty native target free list accepted");
Check(!BehaviorCapacity.Fits(8,512,7,1),"Group reserve ignored");
Check(!BehaviorCapacity.Fits(192,60,1,45),"Target reserve ignored");
Check(BehaviorCapacity.Fits(9,61,7,45),"Exact safe boundary refused");
Check(BehaviorCapacity.Fits(0,0,0,0),"Zero-cost template consumes unrelated capacity");
foreach(var invalid in new[] {-1L,193L,long.MaxValue}) Check(!BehaviorCapacity.Fits(invalid,512,1,1),"Invalid group counter accepted");
foreach(var invalid in new[] {-1L,513L,long.MaxValue}) Check(!BehaviorCapacity.Fits(192,invalid,1,1),"Invalid target counter accepted");
foreach (var index in Enumerable.Range(0,5))
{
    var tag = $"msp_{index:x8}";
    Check(PreparedTag.Parse(System.Text.Encoding.ASCII.GetBytes(tag + "\0")) == tag, "Native C-string setter tag rejected");
}
foreach (var text in new[] { "msp_00000005\0", "em002_00_000\0", "msp_00000000X", "msp_00000xyz\0", "msp_\0" })
    Check(PreparedTag.Parse(System.Text.Encoding.ASCII.GetBytes(text)) is null, "Invalid or non-owned setter accepted");
var actorTag = new byte[20]; actorTag[0] = 12;
System.Text.Encoding.ASCII.GetBytes("msp_00000000").CopyTo(actorTag,4);
Check(PreparedTag.Parse(actorTag) is null, "Actor layout mistaken for setter layout");
var one = new SlotPolicy(2);
Check(one.Begin(2,true,true,true,true), "Valid deferred context refused");
Check(!one.Begin(2,true,true,true,true), "Second native attempt allowed");
one.Observe(false);
Check(one.State == SlotState.Failed && !one.Begin(2,true,true,true,true), "Native failure retried");
foreach (var reason in Enumerable.Range(0,5))
{
    var guarded = new SlotPolicy(2);
    Check(!guarded.Begin(reason==0?3:2,reason!=1,reason!=2,reason!=3,reason!=4), "Invalid scope/thread/quest/holder/identity accepted");
}
var dead = new SlotPolicy(2); dead.Destroy();
Check(!dead.Begin(2,true,true,true,true), "Destroyed holder released");
var success = new SlotPolicy(2); success.Begin(2,true,true,true,true); success.Observe(true);
Check(success.State == SlotState.Spawned && !success.Begin(2,true,true,true,true), "Successful holder released twice");
var key = new FreshKey();
Check(key.Poll(true,true) && !key.Poll(true,true), "Held key generated repeated calls");
Check(!key.Poll(false,false) && !key.Poll(true,true), "Focus return accepted stale held key");
Check(!key.Poll(true,false) && key.Poll(true,true), "Fresh focused press refused");
Console.WriteLine("PASS: lab startup defaults, four co-op routes, late-join drop bounds, map row bounds, behavior capacity, focus/key edges and historical slot policy.");
