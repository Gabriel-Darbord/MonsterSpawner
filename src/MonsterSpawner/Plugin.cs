using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ImGuiNET;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Entities;
using SharpPluginLoader.Core.IO;
using SharpPluginLoader.Core.Memory;

namespace MonsterSpawner;

public sealed class Plugin : IPlugin
{
    public string Name => "MonsterSpawner";
    public string Author => "MonsterSpawner";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Dispatch(nint prototype, nint context, nint holder);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Destructor(nint instance, nint flags);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    private Hook<Dispatch>? _dispatch;
    private Hook<Destructor>? _holderDestructor, _prototypeDestructor;
    private nint _base, _prototypeVtable, _holderVtable;
    private StreamWriter? _trace;
    private readonly object _traceLock = new();
    private readonly ConcurrentDictionary<nint, Lease> _leases = new();
    private readonly ConcurrentDictionary<string, byte> _spent = new();
    private readonly ConcurrentDictionary<nint, byte> _rathalos = new(), _createdActors = new();
    private readonly FreshKey _key = new();
    private int _epoch = 1, _quest = -1, _spawned;
    private volatile bool _enabled, _failed;
    private volatile string _prompt = "Dynamic spawn test loading.";
    private sealed class Lease(nint prototype, nint context, nint holder, uint thread, int epoch, string tag)
    {
        public readonly object Sync = new();
        public readonly nint Prototype = prototype, Context = context, Holder = holder;
        public readonly uint Thread = thread;
        public readonly string Tag = tag;
        public readonly SlotPolicy Policy = new(epoch);
        public nint ReturnValue;
    }

    public void OnLoad()
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "nativePC", "plugins", "CSharp", "MonsterSpawner");
            using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "MonsterSpawner.settings.json")));
            var traces = settings.RootElement.GetProperty("traceDirectory").GetString()!;
            Directory.CreateDirectory(traces);
            _trace = new StreamWriter(new FileStream(Path.Combine(traces, $"dynamic-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}.jsonl"),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
            using var layout = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "RuntimeLayout.json")));
            var root = layout.RootElement;
            using var image = File.OpenRead(Environment.ProcessPath!);
            if (Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant() != root.GetProperty("exeSha256").GetString())
                throw new InvalidDataException("Game image differs from reviewed evidence");
            using var process = Process.GetCurrentProcess();
            _base = process.MainModule!.BaseAddress;
            var holder = root.GetProperty("classes").GetProperty("cEmSetterHolder");
            var prototype = root.GetProperty("classes").GetProperty("cEmSetter");
            _prototypeVtable = _base + prototype.GetProperty("instanceVtable").GetInt32();
            _holderVtable = _base + holder.GetProperty("instanceVtable").GetInt32();
            var dispatch = _base + 0x1A6C1C0; // Reviewed pipeline JSON + executable fingerprint.
            var holderDtor = _base + holder.GetProperty("destructor").GetInt32();
            var protoDtor = _base + prototype.GetProperty("destructor").GetInt32();
            if (!Match(dispatch, root.GetProperty("setterDispatchPrefix").GetString()!) ||
                !Match(holderDtor, holder.GetProperty("destructorPrefix").GetString()!) ||
                !Match(protoDtor, prototype.GetProperty("destructorPrefix").GetString()!) ||
                Marshal.ReadIntPtr(_prototypeVtable + 7 * IntPtr.Size) != dispatch ||
                Marshal.ReadIntPtr(_holderVtable) != holderDtor || Marshal.ReadIntPtr(_prototypeVtable) != protoDtor)
                throw new InvalidDataException("Creation/lifetime layout guards refused");
            // Install lifetime fences before deferring any engine-owned holder.
            _holderDestructor = Hook.Create<Destructor>(holderDtor, HolderDestroyed);
            _prototypeDestructor = Hook.Create<Destructor>(protoDtor, PrototypeDestroyed);
            _dispatch = Hook.Create<Dispatch>(dispatch, SpawnDispatch);
            _enabled = true;
            _prompt = "Load the solo Ancient Forest test.";
            Record("loaded", new { version = "0.2.1", method = "deferred_engine_setter", maxSlots = 5, setterTagLayout = "c_string_at_8C" });
        }
        catch (Exception error)
        {
            _enabled = false; _failed = true;
            _dispatch?.Dispose(); _holderDestructor?.Dispose(); _prototypeDestructor?.Dispose();
            _prompt = "Dynamic test unavailable. See log.";
            Record("load_refused", new { error = error.Message });
            Log.Error($"[MonsterSpawner] {error.Message}");
        }
    }

    private static bool Match(nint address, string expected)
    {
        var bytes = new byte[expected.Length / 2]; Marshal.Copy(address, bytes, 0, bytes.Length);
        return bytes.AsSpan().SequenceEqual(Convert.FromHexString(expected));
    }

    private string? OurTag(nint prototype)
    {
        if (prototype == 0 || Marshal.ReadIntPtr(prototype) != _prototypeVtable ||
            Marshal.ReadInt32(prototype + 0x168) != 1 || Marshal.ReadInt32(prototype + 0x178) != 0) return null;
        // Dispatch passes prototype+0x8C directly to 0x22284A0, whose first
        // operation checks byte[0], then measures/copies a C string. Only the
        // destination actor tag has a uint32 length prefix (actor+0xE8).
        var bytes = new byte[13]; Marshal.Copy(prototype + 0x8C, bytes, 0, bytes.Length);
        return PreparedTag.Parse(bytes);
    }

    private nint SpawnDispatch(nint prototype, nint context, nint holder)
    {
        try
        {
            var tag = _enabled ? OurTag(prototype) : null;
            if (tag is null || holder == 0 || Marshal.ReadIntPtr(holder) != _holderVtable)
                return _dispatch!.Original(prototype, context, holder);
            if (_leases.TryGetValue(holder, out var existing))
            {
                lock (existing.Sync)
                {
                    if (existing.Prototype != prototype || existing.Tag != tag) return 0;
                    // Do not replay creation if the engine revisits this deferred holder.
                    return existing.ReturnValue;
                }
            }
            if (_spent.ContainsKey(tag)) return 0;
            if (Marshal.ReadIntPtr(holder + 0x1030) != 0)
                return _dispatch!.Original(prototype, context, holder);
            var lease = new Lease(prototype, context, holder, GetCurrentThreadId(), _epoch, tag);
            if (_leases.TryAdd(holder, lease))
                Record("slot_deferred", new { tag, prototype = Hex(prototype), holder = Hex(holder), thread = lease.Thread, epoch = _epoch });
            // Equivalent to the normal early-null creation result: constructor-initialized
            // holder+0x1030 remains null; stage owns the holder and its ordinary cleanup.
            return 0;
        }
        catch (Exception error)
        {
            _failed = true; _prompt = "Dynamic test stopped. See log.";
            Record("dispatch_error", new { error = error.GetType().Name });
            return _dispatch!.Original(prototype, context, holder);
        }
    }

    private nint HolderDestroyed(nint instance, nint flags)
    {
        if (_leases.TryRemove(instance, out var lease))
            lock (lease.Sync)
            {
                Record("holder_destroyed", new { lease.Tag, prior = lease.Policy.State.ToString() });
                lease.Policy.Destroy();
            }
        return _holderDestructor!.Original(instance, flags);
    }

    private nint PrototypeDestroyed(nint instance, nint flags)
    {
        foreach (var pair in _leases)
            if (pair.Value.Prototype == instance && _leases.TryRemove(pair.Key, out var lease))
                lock (lease.Sync)
                {
                    lease.Policy.Destroy();
                    Record("prototype_destroyed", new { lease.Tag });
                }
        return _prototypeDestructor!.Original(instance, flags);
    }

    public void OnQuestEnter(int questId)
    {
        _quest = questId;
        Record("quest_enter", new { questId, epoch = _epoch, slots = _leases.Count });
    }
    public void OnQuestLeave(int questId)
    {
        _quest = -1; Interlocked.Increment(ref _epoch);
        foreach (var lease in _leases.Values) lock (lease.Sync) lease.Policy.Destroy();
        _leases.Clear(); _spent.Clear(); _rathalos.Clear(); _spawned = 0;
        Record("quest_leave", new { questId, liveCreatedActors = _createdActors.Count });
        _prompt = "Load the solo Ancient Forest test.";
    }
    public void OnMonsterInitialized(Monster monster)
    {
        if ((uint)monster.Type == 1 && monster.Variant == 0) _rathalos.TryAdd(monster.Instance, 0);
    }
    public void OnMonsterDestroy(Monster monster)
    {
        _rathalos.TryRemove(monster.Instance, out _);
        if (_createdActors.TryRemove(monster.Instance, out _)) Record("created_actor_destroyed", new { actor = Hex(monster.Instance) });
    }

    public void OnUpdate(float deltaTime)
    {
        if (!_enabled || _failed) return;
        try
        {
            var window = GetForegroundWindow(); GetWindowThreadProcessId(window, out var pid);
            var pressed = _key.Poll(pid == (uint)Environment.ProcessId, Input.IsDown(Key.F6));
            if (_quest != 551) { _prompt = "Load When Desire Becomes an Obsession."; return; }
            var pending = _leases.Values.Where(x => x.Policy.State == SlotState.Pending).OrderBy(x => x.Tag).ToArray();
            _prompt = pending.Length > 0 ? $"Rathalos present: {_rathalos.Count}. Ready: {pending.Length}.\nF6: Spawn one Rathalos" :
                _spawned > 0 ? $"Spawned {_spawned} Rathalos during play.\nTest complete." : "Waiting for native spawn slots.";
            if (!pressed) return;
            if (pending.Length == 0)
            {
                Record("release_no_slots", new { rathalos = _rathalos.Count, spawned = _spawned });
                if (_spawned == 0) { _failed = true; _prompt = "No deferred slots. Report this result."; }
                return;
            }
            var lease = pending[0];
            lock (lease.Sync)
            {
                // Destructor hooks invalidate/remove before freeing. A snapshot of
                // the dictionary is not a lifetime lease: check before dereferencing.
                if (lease.Policy.State != SlotState.Pending ||
                    !_leases.TryGetValue(lease.Holder, out var current) || !ReferenceEquals(current, lease)) return;
                var valid = _enabled && !_failed && OurTag(lease.Prototype) == lease.Tag &&
                    Marshal.ReadIntPtr(lease.Holder) == _holderVtable && _trace is not null;
                var empty = valid && Marshal.ReadIntPtr(lease.Holder + 0x1030) == 0;
                var sameThread = lease.Thread == GetCurrentThreadId();
                if (!lease.Policy.Begin(_epoch, sameThread, _quest == 551, empty, valid) || !_spent.TryAdd(lease.Tag, 0))
                {
                    _failed = true; _prompt = "Spawn context changed. Report this result.";
                    Record("release_refused", new { lease.Tag, valid, empty, sameThread }); return;
                }
                Record("release_attempt", new { lease.Tag, rathalosBefore = _rathalos.Count, thread = GetCurrentThreadId() });
                var beforeActors = Monster.GetAllMonsters().Select(x => x.Instance).ToHashSet();
                // The original normal engine call, with the captured world-owned holder.
                // No allocation/byte cloning/actor factory or direct despawn is performed.
                lease.ReturnValue = _dispatch!.Original(lease.Prototype, lease.Context, lease.Holder);
                var ai = Marshal.ReadIntPtr(lease.Holder + 0x1030);
                var actor = ai != 0 ? Marshal.ReadIntPtr(ai + 0x138) : 0;
                var tagMatches = actor != 0 && Marshal.ReadInt32(actor + 0xE8) == 12 &&
                    Marshal.PtrToStringAnsi(actor + 0xEC, 12) == lease.Tag;
                var success = actor != 0 && !beforeActors.Contains(actor) && tagMatches &&
                    Marshal.ReadIntPtr(actor + 0x12278) == ai && Marshal.ReadInt32(actor + 0x12280) == 1;
                lease.Policy.Observe(success);
                if (success) { _spawned++; _createdActors.TryAdd(actor, 0); }
                else { _failed = true; _prompt = "Spawn was not confirmed. Report this result."; }
                Record("release_result", new { lease.Tag, success, tagMatches, freshActor = actor != 0 && !beforeActors.Contains(actor),
                    ai = Hex(ai), actor = Hex(actor), rathalosAfter = _rathalos.Count });
            }
        }
        catch (Exception error)
        {
            _failed = true; _prompt = "Dynamic test stopped. See log.";
            Record("update_error", new { error = error.GetType().Name });
        }
    }

    public void OnImGuiFreeRender()
    {
        ImGui.SetNextWindowBgAlpha(.88f);
        if (ImGui.Begin("MonsterSpawner", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
            ImGui.TextUnformatted(_prompt);
        ImGui.End();
    }
    public void OnUnload()
    {
        _enabled = false;
        foreach (var lease in _leases.Values) lock (lease.Sync) lease.Policy.Destroy();
        _leases.Clear();
        _dispatch?.Dispose(); _prototypeDestructor?.Dispose(); _holderDestructor?.Dispose();
        Record("unload", new { liveCreatedActors = _createdActors.Count });
        lock (_traceLock) { _trace?.Dispose(); _trace = null; }
    }
    private static string Hex(nint value) => $"0x{value:X}";
    private void Record(string kind, object data)
    {
        lock (_traceLock)
        {
            try { _trace?.WriteLine(JsonSerializer.Serialize(new { utc = DateTimeOffset.UtcNow, kind, quest = _quest, data })); }
            catch { _enabled = false; _failed = true; _prompt = "Recording unavailable. Leave the quest."; }
        }
    }
}
