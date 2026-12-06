using System.Diagnostics;
using System.Runtime.InteropServices;
using ImGuiNET;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Memory;

namespace MonsterSpawner;

// Hold < (VK_OEM_102, the key left of W on AZERTY): the mouse cursor shows and
// stays free, to click any mod window without opening the F9 menu. Same key and
// behaviour in BeTheMonster, MonsterSpawner and HunterTools (each repository
// has its own copy); with several installed they do the same thing at once.
// It never shows or hides a window.
// The game centres the cursor every frame while the camera follows the mouse;
// SharpPluginLoader stops that over an ImGui window by setting Gui+0x147A8
// (read by "cmp [rax+0x147A8], r15b" at MonsterHunterWorld.exe+0x4898F0).
// The same flag is set here while < is held, only once those instruction bytes
// are checked; otherwise the cursor still shows but may be re-centred.
internal sealed class FreeCursor
{
    private const int CursorKey = 0xE2;
    private const int InhibitRva = 0x4898F0, InhibitField = 0x147A8;
    private const string InhibitBytes = "4438B8A8470100";
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private readonly bool _inhibit;
    private volatile bool _held;
    private bool _active;

    public FreeCursor()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var expected = Convert.FromHexString(InhibitBytes);
            var actual = new byte[expected.Length];
            Marshal.Copy(process.MainModule!.BaseAddress + InhibitRva, actual, 0, actual.Length);
            _inhibit = actual.AsSpan().SequenceEqual(expected);
        }
        catch { _inhibit = false; }
    }

    public bool Held => _held;

    // Game thread.
    public void Poll(bool focused) => _held = focused && (GetAsyncKeyState(CursorKey) & 0x8000) != 0;

    // Render thread, every frame (OnImGuiFreeRender), whether a window is shown or not.
    public void Render()
    {
        if (_held)
        {
            _active = true;
            ImGui.GetIO().MouseDrawCursor = true;
            var gui = Gui.SingletonInstance;
            if (_inhibit && gui is not null && gui.Instance != 0) MemoryUtil.GetRef<byte>(gui.Instance + InhibitField) = 1;
        }
        else if (_active)
        {
            _active = false;
            ImGui.GetIO().MouseDrawCursor = false;
            ImGui.SetWindowFocus((string)null!);
        }
    }
}
