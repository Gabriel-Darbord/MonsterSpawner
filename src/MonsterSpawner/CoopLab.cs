#if COOP_LAB
using System.Runtime.InteropServices;
using System.Text.Json;
using ImGuiNET;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Memory;
using SharpPluginLoader.Core.Networking;
using SharpPluginLoader.Core.Entities;
using System.Collections.Concurrent;

namespace MonsterSpawner;

public sealed partial class Plugin
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint PacketSerializer(nint packet,nint buffer);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DropPopAppend(nint ai,nint packets);
    private Hook<DropPopAppend>? _dropPopAppend;
    private int _labDropSkips;
    private readonly List<Hook<PacketSerializer>> _packetSerializers=[];
    private readonly Dictionary<uint,string> _packetNames=new();
    private volatile bool _capturePackets=true;
    private int _captureRemaining=512,_captured,_networkErrors;
    private int _labRouteIndex,_labOrder,_labCase,_labSnapshot,_labResultCase;
    private bool _labNativeHooks,_labTrialSpawnPending;
    private int _labTrialRequest,_labTrialChoice,_labTrialId,_labResultTrial;
    private string _labTrialStep="Fresh quest: start a join check.";
    private string _labTrialLastResult="";
    private CoopRoute _labBatchRoute;
    private void ResetLabTrialContext()
    {
        _labTrialSpawnPending=false;
        Interlocked.Exchange(ref _labTrialRequest,0);
        _labTrialStep="Fresh quest: start a join check.";
    }
    private readonly HashSet<string> _labBorrowed=new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<uint,int> _labPacketCounts=new();
    private static readonly string[] LabRoutes=["A: Private template + unique tag (control)","B: Private template + original tag","C: Registered native template + unique tag","D: Registered native template + original tag"];
    private void CaptureLabRoute()=>_labBatchRoute=(CoopRoute)_labRouteIndex;
    private bool FindRegisteredTemplate(Template template,out string path,out nint resource)
    {
        path="";resource=0;
        var manager=Marshal.ReadIntPtr(_managerCell);
        if(manager==0 || Marshal.ReadIntPtr(manager)!=_managerVtable) return false;
        var count=Marshal.ReadInt32(manager+0x40); var entries=Marshal.ReadIntPtr(manager+0x50);
        if(count<1 || count>4096 || entries==0) return false;
        for(var i=0;i<count;i++)
        {
            var holder=Marshal.ReadIntPtr(entries+i*8);
            var candidate=holder!=0?Marshal.ReadIntPtr(holder+8):0;
            if(candidate==0 || Marshal.ReadIntPtr(candidate)!=_resourceVtable) continue;
            var name=(Marshal.PtrToStringAnsi(candidate+0xC,80)??"").Split('\0')[0].Replace('\\','/').ToLowerInvariant();
            if(!name.StartsWith("quest/enemy/boss/"+template.id+"_",StringComparison.Ordinal)) continue;
            path=name; resource=candidate;
            Record("coop_registered_template_found",new { template.id,path,resource=Hex(candidate),registeredIndex=i,registeredResources=count });
            return true;
        }
        return false;
    }
    private void BeginLabCase(Template template,string resource,string originalTag,string resultingTag)
    {
        _labResultCase=++_labCase; Interlocked.Exchange(ref _captureRemaining,512);
        Record("coop_case_begin",new { test=_labCase,trial=_labTrialId,route=_labBatchRoute.ToString(),joinOrder=_labOrder==0?"friend_present":"friend_joins_after",template.id,resource,originalTag,resultingTag,stage=_lastStage });
        SnapshotLabRoster();
    }
    private void CompleteLabCase(nint actor,nint ai)
    {
        Record("coop_case_local_created",new { test=_labCase,route=_labBatchRoute.ToString(),actor=Hex(actor),ai=Hex(ai),creationIndex=Marshal.ReadInt32(actor+0x1228C),largeMonsterSlot=Marshal.ReadInt32(actor+0x12290) });
    }
    private void SnapshotLabRoster()
    {
        var roster=Monster.GetAllMonsters().Select(monster=>new { actor=Hex(monster.Instance),type=(uint)monster.Type,variant=monster.Variant,added=_created.ContainsKey(monster.Instance),creationIndex=Marshal.ReadInt32(monster.Instance+0x1228C),largeMonsterSlot=Marshal.ReadInt32(monster.Instance+0x12290) }).ToArray();
        Record("coop_roster",new { test=_labCase,stage=_lastStage,roster });
    }
    private void UpdateLabActions()
    {
        if(Interlocked.Exchange(ref _labSnapshot,0)!=0) SnapshotLabRoster();
        var command=Interlocked.Exchange(ref _labTrialRequest,0);
        if(command==0) return;
        if(_quest<0 || IsHub(_lastStage) || _created.Count!=0 || _totalSpawned!=0 || _resources.Count!=0 || _batchRemaining!=0)
        {
            _labTrialStep="Start in a fresh quest, before spawning.";
            Record("coop_trial_refused",new { command,reason=_labTrialStep,stage=_lastStage,created=_created.Count });
            return;
        }
        _labResultTrial=++_labTrialId; _labOrder=1; _labTrialSpawnPending=command!=1;
        Interlocked.Exchange(ref _captureRemaining,512); _capturePackets=true;
        var count=command==1?0:command==2?1:3;
        Record("coop_trial_begin",new { trial=_labTrialId,kind=count==0?"no_additions":count==1?"one_addition":"three_additions",count,route=command==1?"none":((CoopRoute)_labRouteIndex).ToString(),nativeSerializerHooks=_labNativeHooks,stage=_lastStage });
        SnapshotLabRoster();
        if(command==1) _labTrialStep="Friend: join now. Then record the result.";
        else
        {
            _batchSize=count; _spawnPaused=false;
            _labTrialStep=$"Spawning {count}. Wait for confirmation.";
            Interlocked.Exchange(ref _requested,1);
        }
    }
    private void FinishLabSpawnAttempt(bool created)
    {
        if(!_labTrialSpawnPending) return;
        if(created && _batchRemaining>1)
        {
            Record("coop_trial_spawn_outcome",new { trial=_labTrialId,test=_labCase,created,status=_status,remaining=_batchRemaining-1 });
            return;
        }
        _labTrialSpawnPending=false;
        _labTrialStep=created?"Friend: join now. Then record the result.":"Spawn refused. Check status; do not join for this trial.";
        Record("coop_trial_spawn_outcome",new { trial=_labTrialId,test=_labCase,created,status=_status });
    }
    private void InterruptLabTrial()
    {
        if(!_labTrialSpawnPending) return;
        _labTrialSpawnPending=false;
        _labTrialStep="Spawn stopped. Check status; do not join for this trial.";
        Record("coop_trial_spawn_outcome",new { trial=_labTrialId,test=_labCase,created=false,status=_status,interrupted=true });
    }
    private void InitializeCoopLab()
    {
        var settingsPath=Path.Combine(_pluginFolder,"CoopLab.settings.json");
        var settings=File.Exists(settingsPath)?JsonSerializer.Deserialize<CoopLabSettings>(File.ReadAllText(settingsPath)):new CoopLabSettings();
        _labNativeHooks=settings?.NativeSerializerHooks??false;
        using var layout=JsonDocument.Parse(File.ReadAllText(Path.Combine(_pluginFolder,"CoopNativeLayout.json")));
        if(settings?.GuardLateJoinDropPop??true)
        {
            var drop=layout.RootElement.GetProperty("lateJoinDropPop");
            if(drop.GetProperty("capacity").GetInt32()!=4 || drop.GetProperty("countOffset").GetInt32()!=0xc0 || drop.GetProperty("stride").GetInt32()!=0x30)
                throw new InvalidDataException("Late-join drop list layout refused");
            var address=_base+drop.GetProperty("append").GetInt32();
            var expected=Convert.FromHexString(drop.GetProperty("prefix").GetString()!);
            var actual=new byte[expected.Length];Marshal.Copy(address,actual,0,actual.Length);
            if(!actual.AsSpan().SequenceEqual(expected)) throw new InvalidDataException("Late-join drop append guard refused");
            _dropPopAppend=Hook.Create<DropPopAppend>(address,(ai,packets)=>
            {
                var count=Marshal.ReadInt64(packets+0xc0);
                if(!CoopRoutes.CanAppendDropPop(count))
                {
                    Interlocked.Increment(ref _labDropSkips);
                    Record("coop_latejoin_drop_overflow_skipped",new { trial=_labTrialId,count,capacity=4,ai=Hex(ai) });
                    return;
                }
                _dropPopAppend!.Original(ai,packets);
            });
        }
        foreach(var name in layout.RootElement.GetProperty("packetNames").EnumerateArray())
        {
            var text=name.GetString()!; _packetNames[Utility.MakeDtiId(text)]=text;
        }
        // Packet::Serialize's two integer arguments and native buffer fields
        // are documented by this exact staged SDK. Observe the existing call;
        // do not serialize twice, send, replay, or modify it.
        if(_labNativeHooks)
        foreach(var group in layout.RootElement.GetProperty("packets").EnumerateArray().GroupBy(x=>x.GetProperty("serialize").GetInt32()))
        {
            var packet=group.First(); var address=_base+group.Key;
            var expected=Convert.FromHexString(packet.GetProperty("serializePrefix").GetString()!);
            var bytes=new byte[expected.Length];Marshal.Copy(address,bytes,0,bytes.Length);
            if(!bytes.AsSpan().SequenceEqual(expected)) throw new InvalidDataException("Co-op serializer guard refused");
            Hook<PacketSerializer>? hook=null;
            hook=Hook.Create<PacketSerializer>(address,(instance,buffer)=>
            {
                var start=-1;
                try { if(_capturePackets) start=Marshal.ReadInt32(buffer+0x54); }
                catch { Interlocked.Increment(ref _networkErrors); }
                var result=hook!.Original(instance,buffer);
                if(start>=0 && _capturePackets)
                {
                    try
                    {
                        var capacity=Marshal.ReadInt32(buffer+0x50);var end=Marshal.ReadInt32(buffer+0x54);
                        var id=unchecked((uint)Marshal.ReadInt32(instance+8));
                        if(Relevant(PacketName(id)) && start<=end && end<=capacity && capacity<=1024*1024 && end-start<=4096 && Interlocked.Decrement(ref _captureRemaining)>=0)
                        {
                            var data=new byte[end-start];Marshal.Copy(Marshal.ReadIntPtr(buffer+0x48)+start,data,0,data.Length);
                            Interlocked.Increment(ref _captured);
                            Record("coop_native_serialized",new { id,name=PacketName(id),size=data.Length,start,end,test=_labCase,trial=_labTrialId,payload=Convert.ToHexString(data) });
                        }
                    }
                    catch(Exception error) { Interlocked.Increment(ref _networkErrors);Record("coop_observe_error",new { error=error.Message }); }
                }
                return result;
            });
            _packetSerializers.Add(hook);
        }
        Record("coop_lab_loaded",new { version="0.6.3-lab4",nativeSerializerHooks=_labNativeHooks,serializerHooks=_packetSerializers.Count,lateJoinDropGuard=_dropPopAppend is not null,activeIdentityExperiments=true,packetMutation=false });
    }
    private string PacketName(uint id)=>_packetNames.TryGetValue(id,out var name)?name:$"0x{id:X8}";
    private static bool Relevant(string name)=>name.StartsWith("cPacketEm",StringComparison.Ordinal)||name.StartsWith("cPacketQuest",StringComparison.Ordinal)||name.Contains("LateJoin",StringComparison.Ordinal);
    public void OnSendPacket(Packet packet,bool isBroadcast,SessionIndex session)
    {
        if(!_capturePackets) return;
        try
        {
            var id=packet.Id;var name=PacketName(id);
            if(Relevant(name))
            {
                var seen=_labPacketCounts.AddOrUpdate(id,1,(_,n)=>n+1);
                if(seen<=8 || seen%128==0) Record("coop_native_send",new { id,name,isBroadcast,session=(int)session,type=(int)packet.Type,seen,test=_labCase,trial=_labTrialId });
            }
        }
        catch { Interlocked.Increment(ref _networkErrors); }
    }
    public void OnReceivePacket(uint id,PacketType type,SessionIndex sourceSession,NetBuffer data)
    {
        if(!_capturePackets) return;
        try
        {
            var name=PacketName(id);
            if(name=="cPacketEmLateJoinNotice") Record("coop_trial_join_notice",new { trial=_labTrialId,test=_labCase,session=(int)sourceSession });
            if(Relevant(name) && data.Size<=4096 && Interlocked.Decrement(ref _captureRemaining)>=0)
            {
                Interlocked.Increment(ref _captured);
                Record("coop_native_receive",new { id,name,type=(int)type,session=(int)sourceSession,size=data.Size,test=_labCase,trial=_labTrialId,payload=Convert.ToHexString(data.Buffer) });
            }
        }
        catch { Interlocked.Increment(ref _networkErrors); }
    }
    private void DrawCoopLab()
    {
        ImGui.TextUnformatted($"CO-OP LAB: {(_labNativeHooks?"SERIALIZER OBSERVER":"NO SERIALIZER HOOKS")}");
        ImGui.TextUnformatted($"Case {_labCase}   Packets {_captured}   Errors {_networkErrors}");
        ImGui.TextUnformatted($"Join drop guard: {(_dropPopAppend is null?"OFF":"ON")}   Overflow skips: {_labDropSkips}");
        var trialChoices=new[]{"No additions","One addition (selected route)","Three additions (drop-guard check)"};
        if(ImGui.BeginCombo("Join check",trialChoices[_labTrialChoice]))
        {
            if(ImGui.Selectable("No additions",_labTrialChoice==0)) _labTrialChoice=0;
            if(ImGui.Selectable("One addition (selected route)",_labTrialChoice==1)) _labTrialChoice=1;
            if(ImGui.Selectable("Three additions (drop-guard check)",_labTrialChoice==2)) _labTrialChoice=2;
            ImGui.EndCombo();
        }
        if(ImGui.Button("Start join check")) Interlocked.Exchange(ref _labTrialRequest,_labTrialChoice+1);
        ImGui.TextUnformatted(_labTrialStep);
        ImGui.InputInt("Result trial",ref _labResultTrial);
        _labResultTrial=Math.Clamp(_labResultTrial,0,_labTrialId);
        void TrialResult(string label,string outcome)
        {
            if(ImGui.Button(label) && _labResultTrial>0)
            {
                Record("coop_trial_result",new { trial=_labResultTrial,outcome });
                _labTrialLastResult=$"Recorded trial {_labResultTrial}: {label}.";
            }
        }
        TrialResult("Joined normally","joined_normally");
        ImGui.SameLine(); TrialResult("Join failed","join_failed");
        TrialResult("Extra visible","extra_visible");
        ImGui.SameLine(); TrialResult("Extra invisible","extra_invisible");
        if(_labTrialLastResult!="") ImGui.TextUnformatted(_labTrialLastResult);
        ImGui.Separator();
        if(ImGui.BeginCombo("Spawn route",LabRoutes[_labRouteIndex]))
        {
            for(var i=0;i<LabRoutes.Length;i++) if(ImGui.Selectable(LabRoutes[i],i==_labRouteIndex)) _labRouteIndex=i;
            ImGui.EndCombo();
        }
        if(ImGui.BeginCombo("Join order",_labOrder==0?"Friend already present":"Friend joins after spawning"))
        {
            if(ImGui.Selectable("Friend already present",_labOrder==0)) _labOrder=0;
            if(ImGui.Selectable("Friend joins after spawning",_labOrder==1)) _labOrder=1;
            ImGui.EndCombo();
        }
        ImGui.TextUnformatted("Use Count 1 and an original quest monster for C/D.");
        ImGui.InputInt("Result case",ref _labResultCase);
        _labResultCase=Math.Clamp(_labResultCase,0,_labCase);
        if(ImGui.Button("Friend sees it") && _labResultCase>0) Record("coop_user_result",new { test=_labResultCase,visible=true });
        ImGui.SameLine(); if(ImGui.Button("Friend cannot see it") && _labResultCase>0) Record("coop_user_result",new { test=_labResultCase,visible=false });
        if(ImGui.Button("Snapshot identities")) Interlocked.Exchange(ref _labSnapshot,1);
        var capture=_capturePackets;
        if(ImGui.Checkbox("Capture native spawn/join traffic",ref capture)) _capturePackets=capture;
        if(ImGui.Button("Mark / restart capture"))
        {
            Interlocked.Exchange(ref _captureRemaining,512);_capturePackets=true;
            Record("coop_capture_marker",new { stage=_lastStage,spawned=_totalSpawned });
        }
    }
    private void DisposeCoopLab()
    {
        _capturePackets=false;
        foreach(var hook in _packetSerializers) hook.Dispose();
        _packetSerializers.Clear();
        _dropPopAppend?.Dispose(); _dropPopAppend=null;
    }
}
#endif
