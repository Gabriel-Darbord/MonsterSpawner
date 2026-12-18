namespace MonsterSpawner;

// Pure rules of the controller menu (GamepadMenu.cs), kept apart so the
// offline checks can test them without the game. Same file in BeTheMonster,
// MonsterSpawner and HunterTools (each repository has its own copy).
internal static class PadRules
{
    // XInput buttons (XINPUT_GAMEPAD wButtons).
    public const int Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008, Start = 0x0010, View = 0x0020,
        L3 = 0x0040, R3 = 0x0080, LB = 0x0100, RB = 0x0200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
    // Bits XInput leaves unused, standing for the triggers pressed past the threshold.
    public const int LT = 0x0400, RT = 0x0800;
    // Left stick pushed past the threshold, above the 16 button bits.
    public const int StickUp = 0x10000, StickDown = 0x20000, StickLeft = 0x40000, StickRight = 0x80000;
    public const int Sticks = StickUp | StickDown | StickLeft | StickRight;
    public const int TriggerThreshold = 30;                 // XINPUT_GAMEPAD_TRIGGER_THRESHOLD
    public const int StickPress = 16000, StickRelease = 12000;   // of 32767: half way in, a little less to let go

    public readonly record struct Pad(int Buttons, int LeftTrigger, int RightTrigger, int LX, int LY);

    // Several controllers count as one: buttons of any, the strongest trigger, the stick pushed furthest.
    public static Pad Merge(IEnumerable<Pad> pads)
    {
        int buttons = 0, lt = 0, rt = 0, lx = 0, ly = 0;
        long best = -1;
        foreach (var pad in pads)
        {
            buttons |= pad.Buttons & 0xFFFF;
            lt = Math.Max(lt, pad.LeftTrigger);
            rt = Math.Max(rt, pad.RightTrigger);
            long length = (long)pad.LX * pad.LX + (long)pad.LY * pad.LY;
            if (length > best) { best = length; lx = pad.LX; ly = pad.LY; }
        }
        return new Pad(buttons, lt, rt, lx, ly);
    }

    // Everything held as bits: buttons, triggers and stick directions. A stick
    // direction held at the last frame stays held until the stick comes back
    // under StickRelease, so a stick resting near the threshold does not flicker.
    public static int Held(Pad pad, int before)
    {
        int held = pad.Buttons & 0xF3FF;
        if (pad.LeftTrigger > TriggerThreshold) held |= LT;
        if (pad.RightTrigger > TriggerThreshold) held |= RT;
        held |= Direction(pad.LY, (before & StickUp) != 0) ? StickUp : 0;
        held |= Direction(-pad.LY, (before & StickDown) != 0) ? StickDown : 0;
        held |= Direction(pad.LX, (before & StickRight) != 0) ? StickRight : 0;
        held |= Direction(-pad.LX, (before & StickLeft) != 0) ? StickLeft : 0;
        return held;
    }

    private static bool Direction(int value, bool wasHeld) => value > (wasHeld ? StickRelease : StickPress);

    public static bool Pressed(int held, int before, int bits) => (held & bits) == bits && (before & bits) != bits;

    public enum Chord { Open, TakePad, Close }

    // L3+R3: closed menu opens; open menu without the pad takes it; open menu with the pad closes.
    public static Chord ChordAction(bool menuShown, bool captured) =>
        !menuShown ? Chord.Open : captured ? Chord.Close : Chord.TakePad;

    // B goes back one step (stop editing a value, close a list) and, with nothing left to back out of, closes the menu.
    public static bool BackCloses(bool itemActive, bool popupOpen) => !itemActive && !popupOpen;

    // Buttons the game may see: none while the menu has the pad; otherwise all
    // but those still held since the menu let go of the pad.
    public static int GameButtons(int buttons, bool blocked, int latched) => blocked ? 0 : buttons & ~latched;

    // Latched buttons stop being hidden once released.
    public static int Unlatch(int latched, int held) => latched & held;
}
