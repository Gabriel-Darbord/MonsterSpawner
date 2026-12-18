using System.Reflection;
using System.Runtime.InteropServices;
using ImGuiNET;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Memory;
using SharpPluginLoader.Core.Rendering;

namespace MonsterSpawner;

// Controller control of SharpPluginLoader's F9 menu and of the mod windows.
// Same behaviour in BeTheMonster, MonsterSpawner and HunterTools (each
// repository has its own copy, with PadRules.cs); with several installed, one
// copy drives the controller (the highest Revision, else the first loaded) and
// the others only show who does.
//
// L3+R3 (both sticks pressed) opens the menu with the controller in it; on an
// open menu it takes the controller back from the game, or closes the menu if
// the menu already has it. In the menu: D-pad or left stick moves, A selects
// (and starts or ends adjusting a slider), LB/RB held give fine/fast slider
// steps, Y resets the highlighted slider (Slider.cs), B goes back and, with
// nothing to back out of, closes the menu; LT/RT page up/down; View held with
// the D-pad moves to the other ImGui windows.
//
// How (SharpPluginLoader 2.0.0, read in its source):
// - The loader opens its menu only from the keyboard; Renderer.MenuShown is
//   read-only. The menu is opened and closed through its private static
//   _showMenu, found by reflection at load (without it, F9 opens the menu and
//   L3+R3 then takes the controller).
// - The loader's ImGui backend already feeds XInput controller 0 to ImGui, but
//   gamepad navigation is off and only slot 0 is read (the Sunshine pad is
//   slot 1 when the Xbox pad is on). Events a plugin adds for gamepad keys lose
//   to the backend's, which it adds afterwards each frame. So this class reads
//   every slot itself and drives ImGui's keyboard navigation (arrows, Space,
//   Escape, Ctrl/Shift for fine/fast slider steps, PageUp/Down, Ctrl+Tab),
//   which the backend only sends on real key presses. Keyboard navigation is
//   switched on while the menu has the controller and put back after.
// - The game reads controllers with XInputGetState from XINPUT9_1_0.dll (its
//   import; the loader's backend uses xinput1_4.dll). That export is hooked
//   (address from GetProcAddress, nothing guessed in the game): while the menu
//   has the controller the game gets a neutral state (no buttons, sticks
//   centred, packet number flipped so the change is seen); buttons still held
//   when the menu lets go stay hidden from the game until released.
internal sealed class GamepadMenu : IDisposable
{
    public const string Hint = "Controller: L3+R3 menu, A select, B back, Y reset slider, LB/RB fine/fast, LT/RT page, View+D-pad windows.";
    private const int Revision = 1;
    private const string OwnerKey = "MhwMods.GamepadMenu.Owner";   // shared by the three mods
    private const string MenuWindow = "SharpPluginLoader";
    private const uint DeviceNotConnected = 0x48F;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint GetStateFunction(uint index, nint state);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, BestFitMapping = false)] private static extern nint GetProcAddress(nint module, string name);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    private readonly string _label, _token;
    private readonly GetStateFunction _detour;
    private readonly FieldInfo? _showMenu;
    private volatile Hook<GetStateFunction>? _hook;
    private GetStateFunction? _spare;      // xinput1_4's, for the instant before the hook object exists
    private nint _buffer;                  // 16-byte XINPUT_STATE for our own reads (render thread; never freed)
    private bool _owner, _failed;
    private string _problem = "";

    // Read by the game thread in the hook.
    private volatile bool _block;
    private int _latched;

    // Render thread.
    private readonly PadRules.Pad[] _pads = new PadRules.Pad[4];
    private readonly bool[] _connected = new bool[4];
    private readonly long[] _retryAt = new long[4];
    private int _held, _before, _seen, _frame, _focusFrames, _lostFrames, _shiftUntil;
    private bool _captured, _navWasOn;
    private readonly Dictionary<ImGuiKey, bool> _sent = new();
    private readonly List<(int Frame, ImGuiKey Key, bool Down)> _scheduled = new();

    public GamepadMenu(string label)
    {
        _label = label;
        _token = $"{Revision}|{Guid.NewGuid():N}|{label}";
        _detour = GetState;
        var field = typeof(Renderer).GetField("_showMenu", BindingFlags.NonPublic | BindingFlags.Static);
        _showMenu = field?.FieldType == typeof(bool) ? field : null;
    }

    // One line for the F9 menu.
    public string Status
    {
        get
        {
            if (_failed) return $"Controller menu off: {_problem}";
            if (!_owner) return AppDomain.CurrentDomain.GetData(OwnerKey) is string owner ? $"Controller menu: run by {LabelOf(owner)}." : "Controller menu: starting.";
            string pads = _seen == 0 ? "no controller seen" : _seen == 1 ? "1 controller" : $"{_seen} controllers";
            return $"{Hint} ({pads}{(_showMenu is null ? "; L3+R3 cannot open the menu with this loader: open it with F9" : "")})";
        }
    }

    // Render thread, every frame (OnImGuiFreeRender), menu shown or not.
    public void Render()
    {
        if (_failed) return;
        try { Frame(); }
        catch (Exception error) { Fail(error.Message); }
    }

    // Any thread (OnUnload): no ImGui calls here, the frame may be in progress on the render thread.
    public void Dispose()
    {
        _captured = false;
        _block = false;
        _owner = false;
        try { _hook?.Disable(); } catch { }
        if (AppDomain.CurrentDomain.GetData(OwnerKey) as string == _token) AppDomain.CurrentDomain.SetData(OwnerKey, null);
    }

    // ---- ownership -------------------------------------------------------

    private void Frame()
    {
        _frame++;
        var owner = AppDomain.CurrentDomain.GetData(OwnerKey) as string;
        if (owner is null || (owner != _token && RevisionOf(owner) < Revision)) { AppDomain.CurrentDomain.SetData(OwnerKey, _token); owner = _token; }
        if (owner != _token) { if (_owner) StepDown(); return; }
        if (!_owner && !TakeOver()) return;

        Poll();
        Interlocked.And(ref _latched, PadRules.Unlatch(-1, _held));
        RunScheduled();
        Control();
    }

    private bool TakeOver()
    {
        nint module = GetModuleHandleW("XINPUT9_1_0.dll");
        if (module == 0) { Fail("the game's XInput (XINPUT9_1_0.dll) is not loaded."); return false; }
        nint address = GetProcAddress(module, "XInputGetState");
        if (address == 0) { Fail("XInputGetState not found in XINPUT9_1_0.dll."); return false; }
        nint spare = GetModuleHandleW("xinput1_4.dll") is var other and not 0 ? GetProcAddress(other, "XInputGetState") : 0;
        if (spare != 0) _spare = Marshal.GetDelegateForFunctionPointer<GetStateFunction>(spare);
        if (_buffer == 0) _buffer = Marshal.AllocHGlobal(16);
        if (_hook is null) _hook = Hook.Create<GetStateFunction>(address, _detour);
        else _hook.Enable();
        _owner = true;
        Log.Info($"[{_label}] Controller menu ready (XInputGetState hooked, loader menu switch {(_showMenu is null ? "not found" : "found")}).");
        return true;
    }

    private void StepDown()
    {
        EndCapture();
        _block = false;
        _owner = false;
        try { _hook?.Disable(); } catch { }
    }

    private void Fail(string problem)
    {
        _problem = problem;
        _failed = true;
        Log.Error($"[{_label}] Controller menu off: {problem}");
        try { StepDown(); } catch { }
        if (AppDomain.CurrentDomain.GetData(OwnerKey) as string == _token) AppDomain.CurrentDomain.SetData(OwnerKey, null);
    }

    private static int RevisionOf(string token) => int.TryParse(token.Split('|')[0], out var revision) ? revision : 0;
    private static string LabelOf(string token) => token.Split('|') is { Length: >= 3 } parts ? parts[2] : "another mod";

    // ---- controller --------------------------------------------------------

    // Game thread (and our Poll through Original, which skips this).
    private uint GetState(uint index, nint state)
    {
        var hook = _hook;
        uint result = hook is not null ? hook.Original(index, state) : _spare?.Invoke(index, state) ?? DeviceNotConnected;
        if (result != 0 || state == 0) return result;
        try
        {
            if (_block)
            {
                Marshal.WriteInt32(state, 0, Marshal.ReadInt32(state, 0) ^ int.MinValue);   // packet number
                Marshal.WriteInt64(state, 4, 0);    // buttons, triggers, left stick
                Marshal.WriteInt32(state, 12, 0);   // right stick
            }
            else if (Volatile.Read(ref _latched) is var latched and not 0)
            {
                Marshal.WriteInt16(state, 4, (short)PadRules.GameButtons((ushort)Marshal.ReadInt16(state, 4), false, latched));
                if ((latched & PadRules.LT) != 0) Marshal.WriteByte(state, 6, 0);
                if ((latched & PadRules.RT) != 0) Marshal.WriteByte(state, 7, 0);
            }
        }
        catch { }
        return result;
    }

    // Every slot, as the game would read it; a slot found empty is tried again every 2 s
    // (XInput is slow on empty slots).
    private void Poll()
    {
        var original = _hook!.Original;
        long now = Environment.TickCount64;
        int seen = 0;
        for (uint i = 0; i < 4; i++)
        {
            if (!_connected[i] && now < _retryAt[i]) continue;
            if (original(i, _buffer) == 0)
            {
                _connected[i] = true;
                _pads[i] = new PadRules.Pad((ushort)Marshal.ReadInt16(_buffer, 4), Marshal.ReadByte(_buffer, 6), Marshal.ReadByte(_buffer, 7),
                    Marshal.ReadInt16(_buffer, 8), Marshal.ReadInt16(_buffer, 10));
                seen++;
            }
            else { _connected[i] = false; _pads[i] = default; _retryAt[i] = now + 2000; }
        }
        _seen = seen;
        _before = _held;
        _held = GameHasFocus() ? PadRules.Held(PadRules.Merge(_pads), _before) : 0;
    }

    // ---- menu ----------------------------------------------------------------

    private bool Pressed(int bits) => PadRules.Pressed(_held, _before, bits);
    private bool Held(int bits) => (_held & bits) != 0;

    private void Control()
    {
        bool shown = Renderer.MenuShown;
        if (_captured && !shown && _focusFrames == 0) EndCapture();
        bool windows = _captured && Held(PadRules.View);

        if (!windows && Pressed(PadRules.L3 | PadRules.R3))
        {
            switch (PadRules.ChordAction(shown, _captured))
            {
                case PadRules.Chord.Open when _showMenu is not null:
                    _showMenu.SetValue(null, true);
                    StartCapture();
                    break;
                case PadRules.Chord.TakePad:
                    StartCapture();
                    break;
                case PadRules.Chord.Close:
                    CloseMenu();
                    return;
            }
        }
        if (!_captured) return;

        if (_focusFrames > 0) { ImGui.SetWindowFocus(MenuWindow); _focusFrames--; _lostFrames = 0; }
        else if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.AnyWindow)) { if (++_lostFrames >= 2) { EndCapture(); return; } }
        else _lostFrames = 0;

        if (Pressed(PadRules.B) && !windows)
        {
            if (PadRules.BackCloses(ImGui.IsAnyItemActive(), ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel))) { CloseMenu(); return; }
            Tap(ImGuiKey.Escape);
        }
        if (Pressed(PadRules.Y)) Tap(ImGuiKey.Delete);

        // View held: ImGui's window switching (Ctrl+Tab). Ctrl goes down first, Tab one frame later.
        if (windows)
        {
            bool next = Pressed(PadRules.Down) || Pressed(PadRules.Right) || Pressed(PadRules.StickDown) || Pressed(PadRules.StickRight);
            bool previous = Pressed(PadRules.Up) || Pressed(PadRules.Left) || Pressed(PadRules.StickUp) || Pressed(PadRules.StickLeft);
            if (Pressed(PadRules.View) || next) { Schedule(1, ImGuiKey.Tab, true); Schedule(2, ImGuiKey.Tab, false); }
            else if (previous) { _shiftUntil = _frame + 2; Schedule(1, ImGuiKey.Tab, true); Schedule(2, ImGuiKey.Tab, false); }
        }

        Set(ImGuiKey.ModCtrl, Held(PadRules.LB) || windows);
        Set(ImGuiKey.ModShift, Held(PadRules.RB) || _frame <= _shiftUntil);
        Set(ImGuiKey.UpArrow, !windows && Held(PadRules.Up | PadRules.StickUp));
        Set(ImGuiKey.DownArrow, !windows && Held(PadRules.Down | PadRules.StickDown));
        Set(ImGuiKey.LeftArrow, !windows && Held(PadRules.Left | PadRules.StickLeft));
        Set(ImGuiKey.RightArrow, !windows && Held(PadRules.Right | PadRules.StickRight));
        Set(ImGuiKey.Space, Held(PadRules.A));
        Set(ImGuiKey.PageUp, Held(PadRules.LT));
        Set(ImGuiKey.PageDown, Held(PadRules.RT));
    }

    private void StartCapture()
    {
        if (!_captured)
        {
            _captured = true;
            _block = true;
            var io = ImGui.GetIO();
            _navWasOn = (io.ConfigFlags & ImGuiConfigFlags.NavEnableKeyboard) != 0;
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        }
        _focusFrames = 6;     // the menu window exists from the next frame on
        _lostFrames = 0;
    }

    private void CloseMenu()
    {
        _showMenu?.SetValue(null, false);
        EndCapture();
    }

    private void EndCapture()
    {
        if (!_captured) return;
        _captured = false;
        _focusFrames = 0;
        Interlocked.Or(ref _latched, _held & 0xFFFF);   // held buttons and triggers stay hidden until released
        _block = false;
        ReleaseKeys();
        if (!_navWasOn) ImGui.GetIO().ConfigFlags &= ~ImGuiConfigFlags.NavEnableKeyboard;
    }

    private void Set(ImGuiKey key, bool down)
    {
        _sent.TryGetValue(key, out var was);
        if (was == down) return;
        ImGui.GetIO().AddKeyEvent(key, down);
        _sent[key] = down;
    }

    private void Tap(ImGuiKey key) { Set(key, true); Schedule(1, key, false); }

    private void Schedule(int frames, ImGuiKey key, bool down) => _scheduled.Add((_frame + frames, key, down));

    private void RunScheduled()
    {
        for (int i = 0; i < _scheduled.Count; i++)
        {
            if (_scheduled[i].Frame > _frame) continue;
            if (_captured) Set(_scheduled[i].Key, _scheduled[i].Down);
            _scheduled.RemoveAt(i--);
        }
    }

    private void ReleaseKeys()
    {
        foreach (var (key, down) in _sent.ToArray())
            if (down) ImGui.GetIO().AddKeyEvent(key, false);
        _sent.Clear();
        _scheduled.Clear();
        _shiftUntil = 0;
    }

    private static bool GameHasFocus()
    {
        var window = GetForegroundWindow();
        return window != 0 && GetWindowThreadProcessId(window, out var pid) != 0 && pid == (uint)Environment.ProcessId;
    }
}
