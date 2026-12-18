# Controller menu

HunterTools 0.20.0, BeTheMonster 1.36.0 and MonsterSpawner 0.5.8 (2026-12-18): SharpPluginLoader's F9 menu and the mod windows can be used with a controller alone. Each repository has its own copy of the code (`GamepadMenu.cs`, `PadRules.cs`, and `Slider.cs` for the Y reset); with several mods installed, one copy drives the controller and the others' F9 line says which.

## Controls

| Button | Does |
| --- | --- |
| **L3+R3** (both sticks pressed) | Menu closed: opens it with the controller in it. Menu open while the game has the controller: the menu takes it back. Menu open with the controller: closes it. |
| **D-pad / left stick** | Move the highlight. On a section header: right opens, left closes. |
| **A** | Press a button, tick a box, open or close a section or a list, start or end adjusting a slider. |
| **Left / right while adjusting** | Change the value. Hold **LB** for fine steps (1/1000 of the range), **RB** for big steps (1/10). |
| **Y** | Reset the highlighted slider to its default (like right-click). |
| **B** | Back: stop adjusting, close a list. With nothing to back out of, close the menu. |
| **LT / RT** | Page up / down. |
| **View held + D-pad** | Go to the other windows (BeTheMonster's board, the Spawner window, HunterTools' status window), as Ctrl+Tab does. |

While the menu has the controller the game gets a neutral controller: the hunter and the camera stay still, the game keeps running (no pause). Buttons still held when the menu closes stay hidden from the game until released, so closing with B does not also do B's action in game. F9, the mouse and holding < work as before. Clicking the game with the mouse gives it the controller back; the menu stays open.

Limits: the stick that goes down first in L3+R3 reaches the game once. Typing a number into a slider still needs a keyboard. Flight, freecam and the Ctrl+key hotkeys stay on the keyboard. Controllers the game reads only through DirectInput (not XInput) are not covered; the Xbox controller and Sunshine's virtual controller are XInput.

## How it works

Read in SharpPluginLoader 2.0.0's source:
- The loader opens its menu only from the keyboard (`Renderer.MenuShown` is read-only). The menu is opened and closed through its private static `_showMenu`, found by reflection at load. If a loader version lacks it, F9 opens the menu and L3+R3 then takes the controller; the F9 line says so.
- The loader's ImGui backend reads XInput controller 0 only and never switches gamepad navigation on, and gamepad events a plugin adds lose to the backend's. So the mod reads all four XInput slots itself and drives ImGui's keyboard navigation (arrows, Space, Escape, Ctrl/Shift, PageUp/Down, Ctrl+Tab), switched on only while the menu has the controller. Any slot works: the phone's controller is slot 1 when the Xbox controller is on.
- The game reads controllers with `XInputGetState` from XINPUT9_1_0.dll (its import; the loader's backend uses xinput1_4.dll, a different DLL). That export is hooked (address from GetProcAddress, no game address guessed): while the menu has the controller the game gets no buttons and centred sticks (packet number flipped so the game takes the change).

Steam Input: with Steam Input on for MH:W, the game and the mod both see Steam's virtual controller, so buttons a Steam layout turns into keys never reach the menu. Native support makes an F9-on-long-press or right-stick-mouse layer unnecessary; if Steam Input stays on, keep the buttons above as plain gamepad buttons in the layout (a Steam action sending F9 still opens the menu the keyboard way, harmlessly).

## In-game test (one launch, solo or hub)

1. Open F9 with the keyboard: each mod's section shows a controller line; one shows the button list with "1 controller", the others "run by ...". The loader log has "Controller menu ready".
2. Close it. Press L3+R3: the menu opens; the left stick and right stick no longer move the hunter or the camera.
3. D-pad and left stick move the highlight; right/left open and close a section.
4. A on a checkbox (HunterTools Infinite stamina) toggles it.
5. A on a slider (HunterTools Hunter speed), then right a few times, with LB held, with RB held; A to finish. Y on it: back to default.
6. A on a list (HunterTools "Monster hits give me"): it opens; D-pad and A pick; B closes it without change.
7. LT/RT page through the menu.
8. Hold View and press down: the highlight goes to another window; release View; A on one of its buttons works.
9. B with nothing open: the menu closes and the hunter does not do B's action.
10. L3+R3 opens, L3+R3 closes.
11. F9 with the keyboard, click the game: the controller plays; L3+R3: the menu takes it.
12. If both the Xbox controller and the phone are connected: the phone's controller drives the menu too.
13. Afterwards the keyboard and mouse behave as before (arrow keys and F9, < for the cursor).

Report: anything that moved in game while the menu had the controller (that would mean the game also reads it another way), and any "Controller menu off" line in the F9 menu or the loader log.
