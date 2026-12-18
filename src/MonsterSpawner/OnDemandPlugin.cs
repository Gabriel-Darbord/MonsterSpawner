using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Numerics;
using ImGuiNET;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Entities;
using SharpPluginLoader.Core.IO;
using SharpPluginLoader.Core.Memory;
using SharpPluginLoader.Core.Resources;
using SharpPluginLoader.Core.Rendering;

namespace MonsterSpawner;

public sealed partial class Plugin : IPlugin
{
    public string Name => "MonsterSpawner";
    public string Author => "MonsterSpawner";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Dispatch(nint prototype,nint context,nint holder);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte Activate(nint resource,nint callback,int mode,nint output);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Deactivate(nint resource);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LifeAllocate(nint manager,nint list,int attribute);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte MapMonsterRow(nint map,nint entry,nint rowIndex,byte known,byte flag1,byte flag2);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    private Hook<Dispatch>? _dispatch;
    private Hook<LifeAllocate>? _lifeAllocate;
    private Hook<MapMonsterRow>? _mapRow;
    private Activate? _activate;
    private Deactivate? _deactivate;
    private nint _base,_prototypeVtable,_holderVtable,_resourceVtable,_managerCell,_managerVtable;
    private nint _lifeCell,_lifeVtable,_desireVtable;
    private nint _enemyCell;
    private int _enemyPoolOffset,_enemyPoolCapacity;
    private bool _mapOverflowLogged;
    private StreamWriter? _trace;
    private readonly object _traceLock=new();
    // Explicit native AddRef tokens; balanced only after normal resource removal.
    // No entity/prototype wrapper is retained between callbacks.
    private readonly Dictionary<string,nint> _resources=new();
    private readonly ConcurrentDictionary<nint,byte> _created=new();
    private readonly ConcurrentDictionary<nint,byte> _dead=new();
    private int _totalSpawned;
    private readonly ConcurrentDictionary<nint,Vector3> _hubPlacements=new();
    private readonly ConcurrentDictionary<nint,byte> _initialized=new();
    private readonly ConcurrentDictionary<nint,int> _pendingPause=new();
    private readonly ConcurrentDictionary<nint,bool> _paused=new();
    private bool _spawnPaused;
    private bool _fullList=true;
    private int _batchSize=1,_batchRemaining,_controls,_cancelBatch;
    private Template? _batchTemplate;
    private bool _batchPaused;
    private float _batchDelay;
    private string _filter="";
    private string _pluginFolder="";
    private readonly Dictionary<string,TextureHandle> _icons=new();
    private readonly FreshKey _spawn=new(),_next=new(),_previous=new(),_windowToggle=new();
    private readonly FreeCursor _cursor=new();
    private readonly GamepadMenu _pad=new($"MonsterSpawner {typeof(Plugin).Assembly.GetName().Version!.ToString(3)}");
    private bool _showWindow=true;
    private List<Template> _catalog=[];
    private int _quest=-1,_selected,_lastStage=-1,_requested,_sequence;
    private uint _nativeThread;
    private bool _enabled,_failed,_cleanupPending;
    private volatile bool _worldReady;
    private Request? _request;
    private string _status="Loading.";
    private sealed record Template(int map,string id,string name,string resource,int objects,string risk,string native,string icon);
    // A request refused before the native activation call: nothing was created,
    // so only this request ends and spawning stays available.
    private sealed class Refusal(string message):Exception(message);
    // Set after an activation whose result did not fully match expectations:
    // spawning waits on this map until the area changes or the user allows it again.
    private string _hold="";
    private int _clearHold;
    private sealed class Request(nint prototype,string tag,int type,int variant)
    {
        public readonly nint Prototype=prototype;
        public readonly string Tag=tag;
        public readonly int Type=type,Variant=variant;
        public readonly uint Thread=GetCurrentThreadId();
        public int Calls;
        public nint Actor,Ai,Holder;
        public bool SupportRefused;
    }

    public void OnLoad()
    {
        LoadLook();
        try
        {
            var folder=Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!,"nativePC","plugins","CSharp","MonsterSpawner");
            _pluginFolder=folder;
            using var settings=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"MonsterSpawner.settings.json")));
            var traces=settings.RootElement.GetProperty("traceDirectory").GetString()!;
            Directory.CreateDirectory(traces);
            _trace=new StreamWriter(new FileStream(Path.Combine(traces,$"dynamic-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}.jsonl"),FileMode.CreateNew,FileAccess.Write,FileShare.Read)) { AutoFlush=true };
            _catalog=JsonSerializer.Deserialize<List<Template>>(File.ReadAllText(Path.Combine(folder,"SpawnCatalog.json")))!;
            if(_catalog.Count==0 || _catalog.Any(x=>x.objects<0 || x.objects>64 || (x.objects==0?x.resource!="":!x.resource.StartsWith("quest/enemy/boss/msp_catalog/",StringComparison.Ordinal)))) throw new InvalidDataException("Catalog paths/counts refused");
            if(_catalog.Any(x=>!string.IsNullOrEmpty(x.icon) && (x.icon!=$"Icons/{x.id}.png" || x.id.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_')))) throw new InvalidDataException("Icon path refused");
            using var layout=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"RuntimeLayout.json")));
            var root=layout.RootElement;
            using var image=File.OpenRead(Environment.ProcessPath!);
            if(Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant()!=root.GetProperty("exeSha256").GetString()) throw new InvalidDataException("Game build differs from reviewed evidence");
            using var process=Process.GetCurrentProcess(); _base=process.MainModule!.BaseAddress;
            foreach(var item in root.GetProperty("functions").EnumerateObject())
            {
                var expected=Convert.FromHexString(item.Value.GetProperty("prefix").GetString()!);
                var actual=new byte[expected.Length]; Marshal.Copy(_base+item.Value.GetProperty("rva").GetInt32(),actual,0,actual.Length);
                if(!actual.AsSpan().SequenceEqual(expected)) throw new InvalidDataException($"Native guard refused: {item.Name}");
            }
            _prototypeVtable=_base+root.GetProperty("prototypeVtable").GetInt32(); _holderVtable=_base+root.GetProperty("holderVtable").GetInt32();
            _resourceVtable=_base+root.GetProperty("resourceVtable").GetInt32(); _managerCell=_base+root.GetProperty("objectManagerCell").GetInt32(); _managerVtable=_base+root.GetProperty("objectManagerVtable").GetInt32();
            _lifeCell=_base+root.GetProperty("lifeManagerCell").GetInt32(); _lifeVtable=_base+root.GetProperty("lifeManagerVtable").GetInt32(); _desireVtable=_base+root.GetProperty("desireVtable").GetInt32();
            _enemyCell=_base+root.GetProperty("enemyManagerCell").GetInt32();
            _enemyPoolOffset=root.GetProperty("enemyPoolOffset").GetInt32(); _enemyPoolCapacity=root.GetProperty("enemyPoolCapacity").GetInt32();
            if(root.GetProperty("mapRowCapacity").GetInt32()!=5 || _enemyPoolCapacity!=128 || _enemyPoolOffset!=56) throw new InvalidDataException("Native UI/pool layout refused");
            nint Address(string name)=>_base+root.GetProperty("functions").GetProperty(name).GetProperty("rva").GetInt32();
            if(Marshal.ReadIntPtr(_prototypeVtable+56)!=Address("dispatch") || Marshal.ReadIntPtr(_prototypeVtable+40)!=Address("holderFactory")) throw new InvalidDataException("Setter vtable refused");
            _activate=Marshal.GetDelegateForFunctionPointer<Activate>(Address("activate")); _deactivate=Marshal.GetDelegateForFunctionPointer<Deactivate>(Address("deactivate"));
            _dispatch=Hook.Create<Dispatch>(Address("dispatch"),SpawnDispatch);
            _lifeAllocate=Hook.Create<LifeAllocate>(Address("lifeAllocate"),AllocateBehavior);
            _mapRow=Hook.Create<MapMonsterRow>(Address("mapMonsterRow"),UpdateMapMonsterRow);
            _enabled=true; _status="Enter a supported hunting map.";
#if COOP_LAB
            InitializeCoopLab();
#endif
            Record("loaded",new { version="0.5.4",method="on_demand_resource_activation",templates=_catalog.Count,reservedSlots=0,behaviorPoolGuard=true,mapRowGuard=true,expeditionGate=true,experimentalHubs=true,spawnPaused=true,fullList=true,windowHotkey="F10" });
        }
        catch(Exception error)
        {
            Fail("Load refused",error);
#if COOP_LAB
            DisposeCoopLab();
#endif
            _dispatch?.Dispose(); _lifeAllocate?.Dispose(); _mapRow?.Dispose();
        }
    }

    private nint SpawnDispatch(nint prototype,nint context,nint holder)
    {
        // All ordinary spawns pass through unchanged. Observe the native creation thread.
        _nativeThread=GetCurrentThreadId();
        var request=_request;
        if(request is null || request.Prototype!=prototype) return _dispatch!.Original(prototype,context,holder);
        request.Calls++; request.Holder=holder;
        // Whole-resource activation has already allocated and registered this holder.
        // Never defer/replay this dispatch or create/free raw actors ourselves.
        var result=_dispatch!.Original(prototype,context,holder);
        try
        {
            if(holder!=0 && Marshal.ReadIntPtr(holder)==_holderVtable)
            {
                request.Ai=Marshal.ReadIntPtr(holder+0x1030);
                request.Actor=request.Ai!=0?Marshal.ReadIntPtr(request.Ai+0x138):0;
            }
        }
        catch(Exception error) { Record("dispatch_observation_failed",new { error=error.Message }); }
        return result;
    }
    private int AllocateBehavior(nint manager,nint list,int attribute)
    {
        // Only protect our synchronous activation. The normal native failure is
        // -1; the reviewed cEmDesireSetter caller skips registration on negative.
        var request=_request;
        if(request is null || GetCurrentThreadId()!=request.Thread) return _lifeAllocate!.Original(manager,list,attribute);
        try
        {
            var points=Marshal.ReadInt32(list+8);
            if(manager==0 || Marshal.ReadIntPtr(manager)!=_lifeVtable || points<1 || points>32 ||
                !BehaviorAvailable(manager,Marshal.ReadInt64(manager+0xE740),Marshal.ReadInt64(manager+0x1B250),1,points))
            {
                request.SupportRefused=true; Record("behavior_allocation_refused",new { points }); return -1;
            }
        }
        catch(Exception error) { request.SupportRefused=true; Record("behavior_guard_error",new { error=error.Message }); return -1; }
        return _lifeAllocate!.Original(manager,list,attribute);
    }
    private static bool BehaviorAvailable(nint manager,long groups,long targets,int neededGroups,int neededTargets)
    {
        if(!BehaviorCapacity.Fits(groups,targets,neededGroups,neededTargets)) return false;
        // The native allocator uses one-based free-list reads then decrements.
        // Reject damaged/duplicate indices as well as exhausted counters.
        bool Indices(int offset,long count,int needed,int capacity)
        {
            var seen=new HashSet<int>();
            for(var i=0;i<needed;i++)
            {
                var index=Marshal.ReadInt32(manager+offset+checked((int)(count-i)*4));
                if(index<0 || index>=capacity || !seen.Add(index)) return false;
            }
            return true;
        }
        return Indices(0xE43C,groups,neededGroups,192) && Indices(0x1AA4C,targets,neededTargets,512);
    }
    private byte UpdateMapMonsterRow(nint map,nint entry,nint rowIndex,byte known,byte flag1,byte flag2)
    {
        // The normal caller increments this index for every large monster, but
        // only constructs/clears five 0x70-byte row widgets. Return its ordinary
        // false result for overflow; do not change the actor, AI or index.
        if(rowIndex==0) return 0;
        var index=Marshal.ReadInt32(rowIndex);
        if(!MapRows.CanUpdate(index))
        {
            if(!_mapOverflowLogged) { _mapOverflowLogged=true; Record("map_row_overflow_skipped",new { index,displayRows=5 }); }
            return 0;
        }
        return _mapRow!.Original(map,entry,rowIndex,known,flag1,flag2);
    }
    public void OnQuestEnter(int questId)
    {
        _quest=questId; _lastStage=-1; _mapOverflowLogged=false; _status="Choose a monster.";
#if COOP_LAB
        ResetLabTrialContext();
#endif
        Record("quest_enter",new { questId });
    }
    public void OnQuestLeave(int questId)
    {
        _quest=-1; _requested=0; _worldReady=false; _cleanupPending=true;
#if COOP_LAB
        ResetLabTrialContext();
#endif
        Record("quest_leave",new { questId,resources=_resources.Count,created=_created.Count,thread=GetCurrentThreadId() });
        if(GetCurrentThreadId()==_nativeThread) Cleanup();
    }
    public void OnMonsterInitialized(Monster monster)
    {
        _initialized.TryAdd(monster.Instance,0);
        if(_hubPlacements.TryRemove(monster.Instance,out var position))
        {
            try
            {
                if((int)Area.CurrentStage!=_lastStage) return;
                monster.Teleport(position);
                Record("hub_monster_placed",new { actor=Hex(monster.Instance),position=new[]{position.X,position.Y,position.Z} });
            }
            catch(Exception error) { _status=$"Could not place the spawned monster: {error.Message}"; Record("hub_placement_failed",new { actor=Hex(monster.Instance),error=error.ToString() }); }
        }
        // Leave a few normal update cycles for pose/render setup before freezing.
    }
    public void OnMonsterDestroy(Monster monster)
    {
        if(_created.TryRemove(monster.Instance,out _)) Record("created_actor_destroyed",new { actor=Hex(monster.Instance) });
        _hubPlacements.TryRemove(monster.Instance,out _);
        _initialized.TryRemove(monster.Instance,out _); _pendingPause.TryRemove(monster.Instance,out _); _paused.TryRemove(monster.Instance,out _);
        _dead.TryRemove(monster.Instance,out _);
    }
    public void OnMonsterDeath(Monster monster)
    {
        if(_created.ContainsKey(monster.Instance)) { _dead.TryAdd(monster.Instance,0); Record("created_actor_died",new { actor=Hex(monster.Instance) }); }
    }
    public void OnUpdate(float deltaTime)
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(),out var pid); var focused=pid==(uint)Environment.ProcessId;
            _cursor.Poll(focused);
            if(_windowToggle.Poll(focused,Input.IsDown(Key.F10))) SetWindowVisible(!_showWindow);
            if(!_enabled) return;
            if(_cleanupPending && GetCurrentThreadId()==_nativeThread) Cleanup();
            var spawn=_spawn.Poll(focused,Input.IsDown(Key.F6)); var next=_next.Poll(focused,Input.IsDown(Key.F7)); var previous=_previous.Poll(focused,Input.IsDown(Key.F8));
            _worldReady=false;
            if(_failed || _cleanupPending) { _requested=0; _batchRemaining=0; return; }
            var area=Area.SingletonInstance;
            if(area is null || area.Instance==0) { _status="Waiting for the hunting map."; _requested=0; return; }
            var stage=(int)Area.CurrentStage; var choices=Choices(stage);
            var hub=IsHub(stage);
            if(_lastStage!=stage)
            {
                _requested=0;
                if(_resources.Count>0)
                {
                    _cleanupPending=true;
                    if(GetCurrentThreadId()!=_nativeThread) return;
                    Cleanup();
                }
                Record("stage_changed",new { previous=_lastStage,stage });
                if(_hold!="") { Record("spawn_hold_cleared",new { reason=_hold,by="area_change" }); _hold=""; }
                _lastStage=stage; _mapOverflowLogged=false;
                _selected=Math.Max(0,choices.FindIndex(x=>x.id=="em002_00"));
                _status=hub?"Hub experiment: spawn near hunter.":choices.Count>0?"Choose a monster.":"Enter a supported hunting map.";
            }
            if(choices.Count==0) { _status="No native templates for this map."; _requested=0; return; }
            var worldManager=Marshal.ReadIntPtr(_managerCell);
            var player=hub?Player.MainPlayer:null;
            if(hub && player is not null && _nativeThread==0)
            {
                // Experimental first-hub bootstrap uses the same OnUpdate
                // context already proven for creation in hunting maps.
                _nativeThread=GetCurrentThreadId(); Record("hub_update_thread_bound",new { stage,thread=_nativeThread });
            }
            _worldReady=_nativeThread!=0 && GetCurrentThreadId()==_nativeThread &&
                (hub?player is not null:worldManager!=0 && Marshal.ReadIntPtr(worldManager)==_managerVtable && Monster.GetAllMonsters().Length>0);
            if(!_worldReady) { _status="Waiting for the hunting map."; _requested=0; return; }
            if(_status=="Waiting for the hunting map.") _status="Choose a monster.";
            _selected=Math.Clamp(_selected,0,choices.Count-1);
            if(next) _selected=(_selected+1)%choices.Count; if(previous) _selected=(_selected+choices.Count-1)%choices.Count;
            foreach(var monster in Monster.GetAllMonsters())
            {
                if(!_pendingPause.TryGetValue(monster.Instance,out var remaining)) continue;
                var warmTicks=PauseReadiness.Next(remaining,_initialized.ContainsKey(monster.Instance),monster.Draw);
                if(warmTicks==0 && _pendingPause.TryRemove(monster.Instance,out _)) Pause(monster);
                else _pendingPause.TryUpdate(monster.Instance,warmTicks,remaining);
            }
            ApplyControls(Interlocked.Exchange(ref _controls,0));
#if COOP_LAB
            UpdateLabActions();
#endif
            if(Interlocked.Exchange(ref _cancelBatch,0)!=0) _batchRemaining=0;
            if(Interlocked.Exchange(ref _clearHold,0)!=0 && _hold!="") { Record("spawn_hold_cleared",new { reason=_hold,by="user" }); _hold=""; _status="Spawning allowed again."; }
            if(_hold!="") { _requested=0; _batchRemaining=0; }
            if(spawn) Interlocked.Exchange(ref _requested,1);
            if(Interlocked.Exchange(ref _requested,0)!=0 && _batchRemaining==0)
            {
                _batchTemplate=choices[_selected]; _batchRemaining=Math.Clamp(_batchSize,1,1000); _batchPaused=_spawnPaused; _batchDelay=0;
#if COOP_LAB
                CaptureLabRoute();
#endif
                Record("batch_started",new { _batchTemplate.id,count=_batchRemaining,paused=_batchPaused });
            }
            _batchDelay-=deltaTime;
            if(_batchRemaining>0 && _batchDelay<=0 && _batchTemplate is not null)
            {
                var serial=_sequence;
#if COOP_LAB
                var spawnedBefore=_totalSpawned;
#endif
                try
                {
                    Spawn(_batchTemplate,_batchPaused);
#if COOP_LAB
                    FinishLabSpawnAttempt(_totalSpawned>spawnedBefore);
#endif
                }
                catch(Refusal refusal)
                {
                    _status=$"{_batchTemplate.name} refused: {refusal.Message}";
                    Record("spawn_refused",new { _batchTemplate.id,reason=refusal.Message });
#if COOP_LAB
                    InterruptLabTrial();
#endif
                }
                catch(Exception error)
                {
                    _hold=$"Error while spawning {_batchTemplate.name}: {error.Message}";
                    _status=_hold+" Spawning waits here until you change area or allow it again.";
                    Record("spawn_held",new { _batchTemplate.id,reason=_hold,error=error.ToString(),stage=_lastStage }); Log.Error($"[MonsterSpawner] {_hold}");
#if COOP_LAB
                    InterruptLabTrial();
#endif
                }
                if(_sequence==serial) _batchRemaining=0; // Capacity refusal: stop the batch.
                else _batchRemaining--;
                _batchDelay=.25f;
            }
        }
        catch(Exception error)
        {
            Fail("Spawn stopped",error);
#if COOP_LAB
            InterruptLabTrial();
#endif
        }
    }
    private static bool IsHub(int stage)=>stage is 301 or 302 or 303 or 305 or 306;
    private List<Template> Choices(int stage)
    {
        var nativeMap=IsHub(stage)?101:stage;
        var candidates=_fullList?_catalog:_catalog.Where(x=>x.map==nativeMap && x.objects>0);
        return candidates.GroupBy(x=>x.id).Select(g=>g.OrderBy(x=>x.map==nativeMap?0:x.map==101?1:2).ThenBy(x=>x.objects==0?1:0).ThenBy(x=>!string.IsNullOrEmpty(x.risk)).First()).OrderBy(x=>x.name).ToList();
    }
    private static string Warning(Template template,int stage)
    {
        var reasons=new List<string>();
        if(!string.IsNullOrWhiteSpace(template.risk)) reasons.Add(template.risk);
        if(template.objects>0 && template.map!=stage) reasons.Add($"Off-map template (source {template.map}); behavior/navigation untested here.");
        return string.Join(" ",reasons);
    }
    private void Pause(Monster monster)
    {
        if(!_created.ContainsKey(monster.Instance)) return;
        _paused.TryAdd(monster.Instance,monster.Frozen);
        monster.Frozen=true;
        Record("monster_paused",new { actor=Hex(monster.Instance) });
    }
    private void ApplyControls(int command)
    {
        if(command==0) return;
        if(command==2) _pendingPause.Clear();
        var player=command==3?Player.MainPlayer:null;
        var count=0;
        foreach(var monster in Monster.GetAllMonsters())
        {
            if(!_created.ContainsKey(monster.Instance) || !_initialized.ContainsKey(monster.Instance) || _dead.ContainsKey(monster.Instance)) continue;
            if(command==1) _pendingPause[monster.Instance]=3;
            if(command==2)
            {
                _pendingPause.TryRemove(monster.Instance,out _);
                if(_paused.TryRemove(monster.Instance,out var previous)) monster.Frozen=previous;
            }
            if(command==3 && player is not null) monster.Teleport(player.Position+new Vector3(500+(count%5)*400,0,(count/5)*400));
            if(command==4)
            {
                _pendingPause.TryRemove(monster.Instance,out _); _paused.TryRemove(monster.Instance,out _);
                if(Marshal.ReadIntPtr(monster.Instance+0x7670)==0) continue;
                monster.Frozen=false;
                monster.Health=0; // SDK health controller; native death must be observed separately.
                Record("kill_requested",new { actor=Hex(monster.Instance) });
            }
            count++;
        }
        Record("spawned_control",new { command,count });
        _status=command==1?$"Pausing {count} spawned monsters.":command==2?$"Resumed spawned monsters.":command==4?$"Requested kills for {count} spawned monsters.":$"Recalled {count} spawned monsters.";
    }
    private void Spawn(Template template,bool paused)
    {
        if(_nativeThread==0 || GetCurrentThreadId()!=_nativeThread) throw new Refusal("Native creation thread unavailable");
        var stage=(int)Area.CurrentStage; var hub=IsHub(stage);
        if(template.objects==0) { _status=template.risk; return; }
        if((!hub && !_fullList && stage!=template.map) || !_worldReady || stage!=_lastStage) throw new Refusal("Map changed");
        Vector3? hubPosition=null;
        if(hub || template.map!=stage)
        {
            var player=Player.MainPlayer??throw new Refusal("Hunter not ready");
            var p=player.Position;
            if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)) throw new Refusal("Hunter position unavailable");
            hubPosition=p+new Vector3(500,0,0);
            Record("hub_request",new { stage,template.id,sourceMap=template.map,position=new[]{hubPosition.Value.X,hubPosition.Value.Y,hubPosition.Value.Z} });
        }
        var manager=Marshal.ReadIntPtr(_managerCell);
        if(manager==0 || Marshal.ReadIntPtr(manager)!=_managerVtable) throw new Refusal("Stage manager unavailable");
        var before=Monster.GetAllMonsters().Select(x=>x.Instance).ToHashSet();
        var previousAdded=_created.Keys.ToHashSet();
        var resourceKey=template.resource;
        nint borrowedResource=0;
        var preserveNativeTag=false;
#if COOP_LAB
        preserveNativeTag=CoopRoutes.KeepsTag(_labBatchRoute);
        if(CoopRoutes.UsesNative(_labBatchRoute) && !FindRegisteredTemplate(template,out resourceKey,out borrowedResource))
        {
            _status="This monster has no registered native template here. Choose an original quest monster.";
            Record("coop_route_unavailable",new { route=_labBatchRoute.ToString(),template.id,stage }); return;
        }
#endif
        var enemy=Marshal.ReadIntPtr(_enemyCell);
        if(enemy==0) throw new Refusal("Enemy manager unavailable");
        var freeEnemySlots=0;
        for(var i=0;i<_enemyPoolCapacity;i++) if(Marshal.ReadIntPtr(enemy+_enemyPoolOffset+i*8)==0) freeEnemySlots++;
        if(freeEnemySlots==0) { _status="Native monster pool is full."; Record("spawn_refused_enemy_pool",new { capacity=_enemyPoolCapacity }); return; }
        if(!_resources.TryGetValue(resourceKey,out var resource))
        {
            var loaded=borrowedResource!=0?new Resource { Instance=borrowedResource }:ResourceManager.GetResource<Resource>(resourceKey,MtDti.Find("rSetObject")!);
            if(loaded is null) throw new Refusal("Native template could not load");
            loaded.AddRef(); resource=loaded.Instance; _resources.Add(resourceKey,resource);
#if COOP_LAB
            if(borrowedResource!=0) _labBorrowed.Add(resourceKey);
#endif
            Record("template_loaded",new { template.id,template.map,resource=Hex(resource),refCount=loaded.RefCount });
        }
        var vtable=Marshal.ReadIntPtr(resource);
        var objects=Marshal.ReadInt32(resource+0xD0);
        var flags=Marshal.ReadInt32(resource+0x60);
        var expectedObjects=borrowedResource!=0?objects:template.objects;
        Record("resource_layout",new { expectedObjects,objects,flags,vtable=Hex(vtable),expectedVtable=Hex(_resourceVtable),resourceKey });
        if(vtable!=_resourceVtable || objects<1 || objects>64 || objects!=expectedObjects || (flags&16)==0) throw new Refusal($"Template layout refused (objects {objects}/{expectedObjects}, flags 0x{flags:X})");
        // Native SOBJ resources contain a setter plus related support objects.
        // Validate the serialized count and find exactly one setter, preserving
        // the complete native resource for the normal activation routine.
        var entries=Marshal.ReadIntPtr(resource+0xE0);
        if(entries==0) throw new Refusal("Template object array missing");
        nint prototype=0; var setters=0; var neededGroups=0; var neededTargets=0;
        for(var i=0;i<objects;i++)
        {
            var data=Marshal.ReadIntPtr(entries+i*8);
            if(data==0) throw new Refusal("Template object missing");
            var candidate=Marshal.ReadIntPtr(data+8);
            if(candidate!=0 && Marshal.ReadIntPtr(candidate)==_prototypeVtable) { prototype=candidate; setters++; }
            if(candidate!=0 && Marshal.ReadIntPtr(candidate)==_desireVtable)
            {
                var targets=Marshal.ReadInt32(candidate+0x128);
                if(targets<0 || targets>32) throw new Refusal("Unsupported behavior target list");
                if(targets>0) { neededGroups++; neededTargets=checked(neededTargets+targets); }
            }
        }
        if(setters!=1) throw new Refusal($"Template has {setters} monster setters; expected one");
        var life=Marshal.ReadIntPtr(_lifeCell);
        if(life==0 || Marshal.ReadIntPtr(life)!=_lifeVtable) throw new Refusal("Behavior manager unavailable");
        var freeGroups=Marshal.ReadInt64(life+0xE740); var freeTargets=Marshal.ReadInt64(life+0x1B250);
        Record("behavior_budget",new { template.id,neededGroups,neededTargets,freeGroups,freeTargets });
        if(!BehaviorAvailable(life,freeGroups,freeTargets,neededGroups,neededTargets))
        {
            _status="AI target capacity reached. Try another monster.";
            Record("spawn_refused_capacity",new { template.id,neededGroups,neededTargets,freeGroups,freeTargets }); return;
        }
        var saved=new byte[20]; Marshal.Copy(prototype+0x8C,saved,0,saved.Length);
        var tagEnd=Array.IndexOf(saved,(byte)0);
        if(tagEnd<0 || tagEnd>15) throw new Refusal("Native tag is outside reviewed bounds");
        var originalTag=Encoding.ASCII.GetString(saved,0,tagEnd);
        if(preserveNativeTag && originalTag.Length==0) { _status="This template has no original identity tag to test."; return; }
        var sequence=checked(++_sequence);
        var request=new Request(prototype,preserveNativeTag?originalTag:$"msp_{sequence:x8}",Marshal.ReadInt32(prototype+0x168),Marshal.ReadInt32(prototype+0x178));
#if COOP_LAB
        BeginLabCase(template,resourceKey,originalTag,request.Tag);
#endif
        var tag=new byte[20]; Encoding.ASCII.GetBytes(request.Tag).CopyTo(tag,0);
        var callback=Marshal.AllocHGlobal(64); byte activated;
        try
        {
            Marshal.Copy(new byte[64],0,callback,64); // Empty std::function including +0x38 null target.
            if(!preserveNativeTag) Marshal.Copy(tag,0,prototype+0x8C,tag.Length); _request=request;
            Record("activation_attempt",new { template.id,template.map,request.Tag,resource=Hex(resource),before=before.Count,thread=GetCurrentThreadId() });
            activated=_activate!(resource,callback,0,0);
        }
        finally { _request=null; if(!preserveNativeTag) Marshal.Copy(saved,0,prototype+0x8C,saved.Length); Marshal.FreeHGlobal(callback); }
        var actor=request.Actor;
        var after=Monster.GetAllMonsters().Select(x=>x.Instance).ToHashSet();
        var previousPreserved=previousAdded.IsSubsetOf(after);
        var newActor=actor!=0 && !before.Contains(actor) && after.Contains(actor);
        // Core checks: one native call made exactly one new actor owning the
        // expected AI, and every earlier addition is still there.
        var core=!request.SupportRefused && activated!=0 && request.Calls==1 && newActor && previousPreserved &&
            after.Count==before.Count+1 && Marshal.ReadIntPtr(actor+0x12278)==request.Ai;
        // Identity checks: species, variant and tag as read back from the actor.
        int actualType=newActor?Marshal.ReadInt32(actor+0x12280):-1, actualVariant=newActor?Marshal.ReadInt32(actor+0x12288):-1;
        var actualTag=newActor && Marshal.ReadInt32(actor+0xE8) is var length and >=0 and <=15 ? Marshal.PtrToStringAnsi(actor+0xEC,length) : null;
        var identity=newActor && actualType==request.Type && actualVariant==request.Variant && actualTag==request.Tag;
        Record("activation_result",new { template.id,request.Tag,success=core&&identity,core,identity,previousPreserved,before=before.Count,after=after.Count,nativeReturn=activated,calls=request.Calls,
            supportRefused=request.SupportRefused,actor=Hex(actor),ai=Hex(request.Ai),holder=Hex(request.Holder),type=request.Type,variant=request.Variant,actualType,actualVariant,actualTag });
        if(actor!=0 && !before.Contains(actor)) _created.TryAdd(actor,0);
        if(!core)
        {
            _hold=newActor?$"{template.name} was created, but the game's state after it was not as expected.":
                after.Count==before.Count && previousPreserved?$"The game did not create {template.name}.":$"Unexpected result while creating {template.name}.";
            _status=_hold+" Spawning waits here until you change area or allow it again.";
            Record("spawn_held",new { template.id,reason=_hold,stage=_lastStage });
            return;
        }
#if COOP_LAB
        CompleteLabCase(actor,request.Ai);
#endif
        _totalSpawned++;
        if(paused)
        {
            _pendingPause.TryAdd(actor,3);
        }
        if(hubPosition is Vector3 placement)
        {
            _hubPlacements[actor]=placement;
            // Initialization may run later; the callback repeats placement
            // after native setup using no retained native entity wrapper.
            new Monster(actor).Teleport(placement);
        }
        _status=identity?$"Spawned {template.name}.":$"Spawned {template.name} (read back as type {actualType}, variant {actualVariant}; noted in the trace).";
    }
    private void Cleanup()
    {
        _requested=0;
        _batchRemaining=0; _pendingPause.Clear(); _paused.Clear();
        _hubPlacements.Clear();
        foreach(var pair in _resources.ToArray())
        {
            // Private catalog aliases cannot collide with native quest resources.
            // Normal removal destroys all holders for this resource and balances their refs.
            Record("cleanup_begin",new { path=pair.Key,resource=Hex(pair.Value),created=_created.Count });
#if COOP_LAB
            if(_labBorrowed.Remove(pair.Key)) Record("coop_native_cleanup_delegated",new { path=pair.Key,resource=Hex(pair.Value),reason="Shared native resource remains owned by its original scene; do not remove original quest holders" });
            else _deactivate!(pair.Value);
#else
            _deactivate!(pair.Value);
#endif
            new Resource { Instance=pair.Value }.Release();
            _resources.Remove(pair.Key); Record("cleanup_resource_done",new { path=pair.Key,remainingActors=_created.Count });
        }
        _cleanupPending=false; _totalSpawned=0; _status="Enter a supported hunting map."; Record("cleanup_done",new { remainingActors=_created.Count });
    }
    private void DrawIcon(Template template)
    {
        var size=new Vector2(24,24);
        if(!ImGui.IsRectVisible(size)) { ImGui.Dummy(size); return; }
        var handle=TextureHandle.Invalid;
        if(!string.IsNullOrEmpty(template.icon) && !_icons.TryGetValue(template.icon,out handle))
        {
            try { handle=Renderer.LoadTexture(Path.Combine(_pluginFolder,template.icon),out _,out _); }
            catch(Exception error) { Record("icon_load_failed",new { template.id,error=error.Message }); }
            _icons[template.icon]=handle;
        }
        if(handle!=TextureHandle.Invalid) ImGui.Image(handle,size);
        else
        {
            ImGui.GetWindowDrawList().AddText(ImGui.GetCursorScreenPos()+new Vector2(7,2),0xFFAAAAAA,"?");
            ImGui.Dummy(size);
        }
    }
    public void OnImGuiFreeRender()
    {
        _cursor.Render();
        _pad.Render();
        if(!_showWindow) return;
        var look=_look;
        Theme.Push(look);
        try { DrawWindow(look); }
        finally { Theme.Pop(); }
    }
    private void DrawWindow(WindowLook look)
    {
        ImGui.SetNextWindowPos(new Vector2(look.X,look.Y),_resetLook?ImGuiCond.Always:ImGuiCond.FirstUseEver);
        _resetLook=false;
        ImGui.SetNextWindowBgAlpha(look.Background);
        var open=true;
        if(ImGui.Begin($"MonsterSpawner  {PluginVersion}###MonsterSpawner",ref open,ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.NoFocusOnAppearing))
        {
            if(Theme.Remember(look)) SaveLook();
            Theme.Field("Spawned",_totalSpawned.ToString()); ImGui.SameLine(0,18);
            Theme.Field("Alive",Math.Max(0,_created.Count-_dead.Count).ToString(),Theme.OnColor); ImGui.SameLine(0,18);
            Theme.Field("Corpses",_dead.Count.ToString());
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX()+430);
            ImGui.TextColored(_failed?Theme.Accent:Theme.Dim,_status);
            ImGui.PopTextWrapPos();
#if COOP_LAB
            DrawCoopLab();
#endif
            if(ImGui.Checkbox("Full list (experimental)",ref _fullList)) _selected=0;
            if(_worldReady && !_failed)
            {
                var choices=Choices(_lastStage);
                if(choices.Count>0)
                {
                    ImGui.Dummy(new Vector2(0,2));
                    Theme.Heading("SPAWN");
                    var selected=Math.Clamp(_selected,0,choices.Count-1);
                    ImGui.SetNextItemWidth(260);
                    ImGui.InputTextWithHint("##search","Search monsters",ref _filter,128);
                    string Label(Template t)=>(t.objects==0?"[Unavailable] ":Warning(t,_lastStage)!=""?"[!] ":"")+t.name;
                    DrawIcon(choices[selected]); ImGui.SameLine();
                    ImGui.SetNextItemWidth(330);
                    if(ImGui.BeginCombo("##monster",Label(choices[selected])))
                    {
                        for(var i=0;i<choices.Count;i++)
                        {
                            if(!choices[i].name.Contains(_filter,StringComparison.OrdinalIgnoreCase)) continue;
                            DrawIcon(choices[i]); ImGui.SameLine();
                            if(ImGui.Selectable(Label(choices[i])+"##"+choices[i].id,i==selected,ImGuiSelectableFlags.None,new Vector2(0,24))) _selected=i;
                        }
                        ImGui.EndCombo();
                    }
                    var warning=Warning(choices[Math.Clamp(_selected,0,choices.Count-1)],_lastStage);
                    if(warning!="") { ImGui.PushTextWrapPos(ImGui.GetCursorPosX()+430); ImGui.TextColored(Theme.Accent,warning); ImGui.PopTextWrapPos(); }
                    ImGui.SetNextItemWidth(120);
                    ImGui.InputInt("Count",ref _batchSize); _batchSize=Math.Clamp(_batchSize,1,1000);
                    ImGui.SameLine(0,18); ImGui.Checkbox("Spawn paused",ref _spawnPaused);
                    if(_hold!="")
                    {
                        if(ImGui.Button("Allow spawning again")) Interlocked.Exchange(ref _clearHold,1);
                        if(ImGui.IsItemHovered()) ImGui.SetTooltip("The last spawn ended unexpectedly. Spawning again on this map is untested after that.");
                    }
                    else if(ImGui.Button("Spawn (F6)",new Vector2(120,0))) Interlocked.Exchange(ref _requested,1);
                    if(_batchRemaining>0) { ImGui.SameLine(); if(ImGui.Button("Cancel batch")) Interlocked.Exchange(ref _cancelBatch,1); ImGui.SameLine(); Theme.Field("Remaining",_batchRemaining.ToString(),Theme.Accent); }
                    ImGui.Dummy(new Vector2(0,2));
                    Theme.Heading("SPAWNED MONSTERS");
                    if(ImGui.Button("Pause")) Interlocked.Exchange(ref _controls,1);
                    ImGui.SameLine(); if(ImGui.Button("Resume")) Interlocked.Exchange(ref _controls,2);
                    ImGui.SameLine(); if(ImGui.Button("Recall")) Interlocked.Exchange(ref _controls,3);
                    ImGui.SameLine(); if(ImGui.Button("Kill")) Interlocked.Exchange(ref _controls,4);
                }
            }
            ImGui.TextColored(Theme.Faint,"F6 spawn   F7/F8 select   F10 hides   F9 window options");
        }
        ImGui.End();
        if(!open) SetWindowVisible(false);
    }
    // Window section of SharpPluginLoader's F9 menu (under "MonsterSpawner").
    public void OnImGuiRender()
    {
        var look=_look;
        Theme.PushMenuHeaders();
        try
        {
            ImGui.TextDisabled(_pad.Status);
            if(!ImGui.CollapsingHeader("Window##MonsterSpawner",ImGuiTreeNodeFlags.DefaultOpen)) return;
            var shown=_showWindow;
            if(ImGui.Checkbox("Show spawner window (F10)",ref shown)) SetWindowVisible(shown);
            if(Theme.OpacityControls(look,"MonsterSpawner")) SaveLook();
            if(ImGui.Button("Reset look and position##MonsterSpawner")) { _look=new WindowLook { Visible=look.Visible }; _resetLook=true; SaveLook(); }
        }
        finally { Theme.PopMenuHeaders(); }
    }
    // Window look (opacity, position, visibility), kept in %APPDATA%\MonsterSpawner\window.json.
    private volatile WindowLook _look=new();
    private volatile bool _resetLook;
    private static readonly string PluginVersion=typeof(Plugin).Assembly.GetName().Version!.ToString(3);
    private void LoadLook() { _look=Theme.Load(message=>Log.Error($"[MonsterSpawner] {message}")); _showWindow=_look.Visible; }
    private void SaveLook()=>Theme.Save(_look,message=>Log.Error($"[MonsterSpawner] {message}"));
    private void SetWindowVisible(bool visible) { _showWindow=visible; _look.Visible=visible; SaveLook(); }
    public void OnUnload()
    {
        _enabled=false;
        _pad.Dispose();
#if COOP_LAB
        DisposeCoopLab();
#endif
        try { if(_resources.Count>0 && GetCurrentThreadId()==_nativeThread) { ApplyControls(2); Cleanup(); } }
        catch(Exception error) { Record("unload_cleanup_error",new { error=error.Message }); }
        _dispatch?.Dispose(); _lifeAllocate?.Dispose(); _mapRow?.Dispose(); Record("unload",new { heldResources=_resources.Count,remainingActors=_created.Count });
        foreach(var icon in _icons.Values) if(icon!=TextureHandle.Invalid) icon.Dispose();
        _icons.Clear();
        lock(_traceLock) { _trace?.Dispose(); _trace=null; }
    }
    private void Fail(string message,Exception error) { _failed=true; _status=$"{message}: {error.Message}"; Record("error",new { message,error=error.ToString() }); Log.Error($"[MonsterSpawner] {_status}"); }
    private static string Hex(nint value)=>$"0x{value:X}";
    private void Record(string kind,object data)
    {
        lock(_traceLock) { try { _trace?.WriteLine(JsonSerializer.Serialize(new { utc=DateTimeOffset.UtcNow,kind,quest=_quest,data })); } catch { _failed=true; _status="Recording unavailable."; } }
    }
}
