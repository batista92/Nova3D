# Game design brief

Complete this before building menus, HUD and interactive objects. Replace the
starter examples with decisions based on this game's brief and available art.
Read `Docs/Recipes/game-presentation.md` for the implementation and review
contract. Keep this file short so another agent can use it without rediscovering
the intended design.

## Player and world

- Genre and core player action:
- Player fantasy and goal:
- Intended platform and input devices:
- UI reference resolution (canvas units, default 1920x1080) and smallest
  supported window:
- Available models, textures, audio and fonts (with paths):

## Visual direction

- Mood and visual references (describe why each fits):
- Palette: background, surface, primary action, warning and text (with values):
- Fonts: display/title and body families, files in `Assets/Fonts`, license:
- Type hierarchy in canvas units: title, section, body, HUD (body must stay
  readable at the smallest window):
- Shape language and spacing:
- World view behind the menu, or deliberate alternative:

## Menu composition

Pick the arrangement that fits this game, then describe it. Examples:
centered stack over an animated backdrop, full-height side panel with the world
visible, corner console/HUD panel, diegetic object in the scene, horizontal
bottom bar. Do not keep the template's top-left starter or copy one of the
GumMenus sample styles unchanged; those exist to show range.

- Chosen composition and anchor of each block (for example "panel docked left,
  600 units wide; title top-left inside it"):
- Why it fits this game better than the alternatives:
- What changes on ultrawide and 4:3 windows:

## Screens and controls

| Screen | Primary action | Supporting information | Focus/Back behavior |
|---|---|---|---|
| Main menu | | | |
| Settings | | | |
| Pause | | | |
| HUD | | | |
| Victory / defeat | | | |

For each setting, name its data type and fitting control. Continuous values
such as volume use a slider with a visible value; binary values use a toggle.
Record how the chosen value is saved and restored.

## Interactive feedback

| Object | Idle cue | Activation cue | Reduced motion behavior |
|---|---|---|---|
| Pickup | | | |
| Hazard | | | |
| Checkpoint / objective | | | |
| Exit / finish | | | |

## Acceptance

- Which screens and gameplay moments will be captured?
- What must be checked at the reference size, 1280x720, a 4:3 and an ultrawide
  window?
- Which input devices can be tested here, and which require a later test?
