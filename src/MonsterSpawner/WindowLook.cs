using System.Numerics;
using System.Text.Json;
using ImGuiNET;

namespace MonsterSpawner;

// Window look shared in style with the user's other mods (HunterTools,
// BeTheMonster). Each mod keeps its own copy of this file: the repositories
// are independent and never reference one another. Settings live in
// %APPDATA%\MonsterSpawner\window.json, outside the game folder.
public sealed class WindowLook
{
    public bool Visible { get; set; } = true;
    public float Background { get; set; } = .85f;   // window background opacity
    public float Content { get; set; } = 1;         // text and control opacity
    public float X { get; set; } = 16;
    public float Y { get; set; } = 400;   // below the HunterTools window

    public const float MinContent = .3f;

    public WindowLook Sanitized()
    {
        Background = float.IsFinite(Background) ? Math.Clamp(Background, 0, 1) : .85f;
        Content = float.IsFinite(Content) ? Math.Clamp(Content, MinContent, 1) : 1;
        if (!float.IsFinite(X) || !float.IsFinite(Y) || X is < -100 or > 10000 || Y is < -100 or > 10000) { X = 16; Y = 400; }
        return this;
    }
}

internal static class Theme
{
    public static readonly Vector4 Accent = new(.95f, .62f, .25f, 1), Dim = new(.62f, .64f, .70f, 1), Faint = new(.45f, .47f, .52f, 1),
        OnColor = new(.45f, .88f, .50f, 1), ValueColor = new(.93f, .93f, .96f, 1);

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonsterSpawner", "window.json");
    private static readonly object Gate = new();
    private const int Vars = 7, Colors = 21;

    public static WindowLook Load(Action<string> error)
    {
        try
        {
            if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<WindowLook>(File.ReadAllText(SettingsPath)) is { } loaded)
                return loaded.Sanitized();
        }
        catch (Exception ex) { error($"Window settings not read, using defaults: {ex.Message}"); }
        return new WindowLook();
    }

    public static void Save(WindowLook look, Action<string> error)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
                var temporary = SettingsPath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(look, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temporary, SettingsPath, true);
            }
            catch (Exception ex) { error($"Window settings not saved: {ex.Message}"); }
        }
    }

    // Dark window with an amber accent; every Push is matched by Pop in a finally.
    public static void Push(WindowLook look)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, look.Content);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(10, 2));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(.06f, .065f, .08f, 1));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(.07f, .075f, .09f, .98f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(Accent.X, Accent.Y, Accent.Z, .35f * look.Background + .1f));
        ImGui.PushStyleColor(ImGuiCol.TitleBg, new Vector4(.16f, .11f, .06f, Math.Max(look.Background, .4f)));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(.24f, .15f, .07f, Math.Max(look.Background, .4f)));
        ImGui.PushStyleColor(ImGuiCol.Text, ValueColor);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, Faint);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.16f, .17f, .21f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.42f, .28f, .13f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.58f, .37f, .15f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(.12f, .13f, .16f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(.20f, .17f, .14f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(.28f, .20f, .12f, 1));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Accent);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, Accent);
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(.24f, .15f, .07f, 1));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(.34f, .21f, .09f, 1));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(.44f, .27f, .11f, 1));
        ImGui.PushStyleColor(ImGuiCol.Separator, new Vector4(.25f, .26f, .30f, 1));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, new Vector4(.25f, .26f, .30f, 1));
    }

    public static void Pop()
    {
        ImGui.PopStyleColor(Colors);
        ImGui.PopStyleVar(Vars);
    }

    // Call inside the window: remembers where it was dragged once the mouse is released.
    public static bool Remember(WindowLook look)
    {
        var position = ImGui.GetWindowPos();
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left) || Vector2.Distance(position, new Vector2(look.X, look.Y)) <= 1) return false;
        look.X = position.X; look.Y = position.Y;
        return true;
    }

    public static void Heading(string text) => ImGui.TextColored(Accent, text);

    public static void Field(string label, string value, Vector4? color = null)
    {
        ImGui.TextColored(Dim, label);
        ImGui.SameLine();
        ImGui.TextColored(color ?? ValueColor, value);
    }

    // Opacity sliders for the F9 menu (Slider.cs: double-click or Ctrl+click
    // types a value, right-click resets it); returns true when a change should be saved.
    public static bool OpacityControls(WindowLook look, string id)
    {
        bool save = false;
        var defaults = new WindowLook();
        float background = look.Background * 100, content = look.Content * 100;
        ImGui.SetNextItemWidth(220);
        if (Slider.Float($"Background##{id}", ref background, 0, 100, "%.0f%%", defaults.Background * 100)) look.Background = background / 100;
        save |= Slider.Done;
        ImGui.SetNextItemWidth(220);
        if (Slider.Float($"Text##{id}", ref content, WindowLook.MinContent * 100, 100, "%.0f%%", defaults.Content * 100)) look.Content = content / 100;
        save |= Slider.Done;
        ImGui.TextColored(Faint, Slider.Hint);
        return save;
    }

    public static void PushMenuHeaders()
    {
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(.24f, .15f, .07f, 1));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(.34f, .21f, .09f, 1));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(.44f, .27f, .11f, 1));
    }

    public static void PopMenuHeaders() => ImGui.PopStyleColor(3);
}
