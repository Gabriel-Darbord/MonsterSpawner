using System.Runtime.InteropServices;
using ImGuiNET;

namespace MonsterSpawner;

// Hold < (VK_OEM_102, the key left of W on AZERTY): the mouse cursor shows and
// stays free, to click any mod window without opening the F9 menu. Same key and
// behaviour in BeTheMonster, MonsterSpawner and HunterTools (each repository
// has its own copy); with several installed they draw the same window, so they
// do one thing together. It never shows or hides a mod window.
// The game centres the cursor every frame while the camera follows the mouse.
// SharpPluginLoader stops that, in its own sMhMouse update hook, whenever an
// ImGui window is hovered or focused (it sets Gui+0x147A8 for the game's
// "cmp [rax+0x147A8], r15b" at +0x4898F0, and keeps clicks and camera turns from
// the game). So while < is held an invisible full-screen window is drawn behind
// every other one and focused when < goes down: the loader then frees the
// cursor at the right moment of the frame. (0.12.1-0.13.1 wrote the flag from
// the render thread, too late in the frame: the cursor stayed centred.)
internal sealed class FreeCursor
{
    private const int CursorKey = 0xE2;
    private const string BackdropName = "##ModsFreeCursorBackdrop";   // shared by the three mods
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private volatile bool _held;
    private bool _active;

    public bool Held => _held;

    // Game thread.
    public void Poll(bool focused) => _held = focused && (GetAsyncKeyState(CursorKey) & 0x8000) != 0;

    // Render thread, every frame (OnImGuiFreeRender), whether a window is shown or not.
    public void Render()
    {
        if (_held)
        {
            ImGui.GetIO().MouseDrawCursor = true;
            var viewport = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(viewport.Pos);
            ImGui.SetNextWindowSize(viewport.Size);
            ImGui.SetNextWindowViewport(viewport.ID);
            if (!_active) ImGui.SetNextWindowFocus();
            _active = true;
            ImGui.Begin(BackdropName, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking);
            ImGui.End();
        }
        else if (_active)
        {
            _active = false;
            ImGui.GetIO().MouseDrawCursor = false;
            ImGui.SetWindowFocus((string)null!);
        }
    }
}
