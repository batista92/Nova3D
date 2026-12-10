# Presentation review

Fill this with evidence from the built game before calling its presentation
complete. The technical starter UI and a successful build are not evidence of
a finished menu. Use `GAME_DESIGN.md` as the intended design and
`Docs/Recipes/game-presentation.md` as the checklist.

Capture screenshots from the running game (for example with
`VisualCaptureSession`, as the GumMenus sample does in `--smoke` mode) and open
them before writing an observation.

| View | Screenshot path | Resolution | Observation | Fix or remaining issue |
|---|---|---|---|---|
| Main menu | | 1920x1080 | | |
| Main menu | | 1280x720 | | |
| Main menu | | 4:3 (e.g. 1024x768) | | |
| Main menu | | ultrawide (e.g. 2560x1080) | | |
| Settings | | | | |
| Pause | | | | |
| HUD and pickup | | | | |
| Victory | | | | |
| Defeat | | | | |

## Layout and identity checks

| Check | Result / evidence |
|---|---|
| Every control stays inside the window at all four sizes above | |
| Text is not clipped, wrapped unexpectedly or overlapping | |
| Rows and columns stay aligned (labels with explicit widths) | |
| `GumUiHost.PropertyErrors` is empty (all fonts generated) | |
| Registered fonts and palette match `GAME_DESIGN.md` | |
| Layout differs from the template starter and the GumMenus sample styles | |

## Interaction checks

| Check | Mouse | Keyboard | Gamepad | Evidence / limitation |
|---|---|---|---|---|
| Menu navigation and focus | | | | |
| Back / cancel | | | | |
| Continuous settings control | | | | |
| Setting survives restart | | | | |
| Pointer hits the control drawn under it after resize | | | | |
| Pickup cue and feedback | | | | |
| Reduced motion | | | | |

Do not mark an unavailable device as passed. State what was observed and what
still needs hands-on validation.
