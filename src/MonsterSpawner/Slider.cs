using System.Text.RegularExpressions;
using ImGuiNET;

namespace MonsterSpawner;

// Sliders that take a typed value and reset on right-click. Same behaviour in
// BeTheMonster, MonsterSpawner and HunterTools (each repository has its own
// copy). Double-click (or Ctrl+click, ImGui's own) turns the slider into a
// text field: type a number in the slider's own units (x25, 120 %), Enter or
// a click elsewhere applies it, Escape cancels; the value is kept within the
// slider's range. The first click of a double-click moves the slider, so the
// value from before it is put back first. Right-click sets the default value,
// and so does Delete while the slider is highlighted by keyboard or controller
// navigation (the controller's Y sends Delete, GamepadMenu.cs).
internal static class Slider
{
    public const string Hint = "Sliders: double-click to type a value, right-click to reset it.";
    private static uint _typing;
    private static int _typingFrames;
    private static float _beforeClick, _typed;

    // True when an edit is finished (released, typed or reset): the moment to save.
    public static bool Done { get; private set; }

    public static bool Float(string label, ref float value, float min, float max, string format, float reset, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        Done = false;
        uint id = ImGui.GetID(label);
        if (_typing == id)
        {
            if (_typingFrames++ == 0) { _typed = value; ImGui.SetKeyboardFocusHere(); }
            bool enter = ImGui.InputFloat(label, ref _typed, 0, 0, NumberFormat(format), ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
            bool cancel = ImGui.IsKeyPressed(ImGuiKey.Escape);
            bool left = ImGui.IsItemDeactivated() || (_typingFrames > 2 && !ImGui.IsItemActive());
            if (!cancel && (enter || left) && float.IsFinite(_typed))
            {
                value = Math.Clamp(_typed, min, max);
                Done = true;
            }
            if (cancel || enter || left) _typing = 0;
            return Done;
        }

        float before = value;
        bool changed = ImGui.SliderFloat(label, ref value, min, max, format, flags | ImGuiSliderFlags.AlwaysClamp);
        if (ImGui.IsItemActivated() && !ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) _beforeClick = before;   // not the second click
        Done = ImGui.IsItemDeactivatedAfterEdit();
        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            value = _beforeClick;
            changed = true;
            Done = false;
            _typing = id;
            _typingFrames = 0;
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right) || (ImGui.IsItemFocused() && ImGui.IsKeyPressed(ImGuiKey.Delete, false))) { value = reset; changed = Done = true; }
        return changed;
    }

    // "x%.2f" -> "%.2f", "health %.0f%%" -> "%.0f": the number alone, for typing.
    private static string NumberFormat(string format) => Regex.Match(format, @"%[-+ #0]*\d*(\.\d+)?[fFgGeE]") is { Success: true } match ? match.Value : "%.3f";
}
