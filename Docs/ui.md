# UI

Nova3D uses Gum as the optional game-UI backend. Its integration benchmark lives
in `Nova3D.Benchmarks`; core `Nova3D` must not reference Gum.

The integration is intended for game menus and HUDs. Debug/editor tooling may
use a different immediate-mode UI in the future.

## U1 constraints

- Pin `Gum.MonoGame`; do not use a floating package version. Keep
  `KernSmith.MonoGameGum` (runtime fonts) at the identical version: both ship
  from the Gum repository in lockstep.
- Use Gum controls directly instead of creating `NovaButton`, `NovaLabel` or
  equivalent wrappers.
- Initialize and dispose UI-owned state on the graphics thread.
- Draw UI after the HDR scene has been resolved to the back buffer.
- Validate mouse, keyboard and gamepad independently.
- Report CPU time and managed allocations; do not call them GPU measurements.
- Resize must preserve anchors and usable hit targets.

## Spike controls

The CityBenchmark currently displays the U1 overlay automatically:

- mouse: point and click;
- keyboard: `Tab`/`Shift+Tab` to navigate and `Enter` or `Space` to activate;
- gamepad: D-pad/stick to navigate and the primary action button to activate.

The action button and slider exercise focus and interaction. The top-right
metrics label exercises resize anchoring and reports average Gum update CPU,
draw CPU and managed bytes per frame over 120 frames.

## U2 host

Install the optional package and create one host for the game lifetime:

```csharp
using Nova3D.UI.Gum;

var ui = new GumUiHost(this, new GumUiHostOptions
{
    ScalingMode = GumUiScalingMode.Fit,
    ReferenceResolution = new Point(1920, 1080),
    InputMode = GumUiInputMode.Overlay
});
ui.RegisterFont("Display", "Assets/Fonts/MyDisplay-Regular.ttf");
```

Call `ui.Update(gameTime)` before routing gameplay input and `ui.Draw()` after
world post-processing. Dispose the host on the graphics thread. The host owns
Gum initialization, input-device registration, resize scaling, diagnostics and
full `Uninitialize`; it does not own gameplay controls individually or wrap
their APIs.

`Overlay` captures pointer input only while a Gum control is under the cursor or
being dragged. `Exclusive` captures mouse, keyboard and gamepad, which is suited
to full-screen menus and modal screens. Read `CapturesMouse`,
`CapturesKeyboard` and `CapturesGamePad` before forwarding input to gameplay.
With the core input router, call `GumInputCapture.Read(ui)` after `ui.Update`
and pass the resulting flags to `InputContextRouter.Update`. Activate a
blocking menu context for pause/modals; a held key is suppressed until neutral
when the menu closes, preventing it from triggering gameplay.

### Scaling and resolution changes

Author menus and HUDs in canvas units of a fixed reference resolution and let
the host scale them. `GumUiCanvasLayout.Compute` is the pure policy; the host
reapplies it before Gum updates whenever the back buffer size changes
(window resize, `ApplyChanges`, fullscreen toggle).

| Policy | Zoom | Canvas | Use |
|---|---|---|---|
| `Fit` | min(window / reference) | grows on the free axis; the whole reference area is always visible | menus and HUDs (recommended, template default) |
| `ZoomHeight` | window height / reference height | width follows aspect; may be narrower than the reference on 4:3 | layouts that only anchor horizontally |
| `ZoomWidth` | window width / reference width | height follows aspect | vertical/portrait layouts |
| `Expand` | 1 | equals the window | tools/debug UI; does **not** scale with resolution |

`ReferenceResolution` defaults to 1920x1080 for `Fit`. For `ZoomHeight` and
`ZoomWidth`, set it explicitly: without it those modes keep Gum's legacy
behavior of using the window size at host creation as the reference, so the
same menu gets a different scale depending on the startup resolution.
`DefaultZoom` multiplies every policy and must be positive. Read
`GumUiHost.Layout` for the current canvas size and zoom.

Choose font sizes for the smallest supported window: with a 1920x1080
reference, a 1280x720 window renders at 2/3 scale and 1024x768 at 0.53.
`CrispScaledText` (default on) regenerates fonts at the effective screen size so
scaled text stays sharp; disable it only for deliberate pixel-art text.

### Sizing and anchoring rules (Gum 2026.9)

These defaults caused clipped and oversized menus in generated games:

| Control | Default width units | Default height units |
|---|---|---|
| `Panel`, `StackPanel`, `Label` | `RelativeToChildren` | `RelativeToChildren` |
| `Button` | `Absolute` | `RelativeToChildren` (Height is padding around the text) |
| `CheckBox`, `Slider` | `Absolute` | `Absolute` |

- With `RelativeToChildren`, `Width`/`Height` are **padding added to the
  content**, not the size. `new Button { Height = 92 }` with 34-unit text is
  about 180 units tall. Set `WidthUnits`/`HeightUnits =
  DimensionUnitType.Absolute` when the number is meant as the size, including
  label columns that must align.
- `Anchor(...)` and `Dock(...)` reset `X`/`Y` (and `Dock` may change units).
  Assign offsets and explicit units **after** calling them.
- `RectangleRuntime` (Gum's replacement for the obsolete
  `ColoredRectangleRuntime`) defaults to unfilled with a 1-unit white outline.
  Set `IsFilled = true`, `FillColor` and `StrokeWidth = 0` for solid panels.
- `GumUiAccessibilitySettings.ApplyHitTarget` raises absolute dimensions and
  sets `MinWidth`/`MinHeight` for relative ones; it never inflates padding.

`Samples/GumMenus` applies these rules and its `--smoke` mode verifies them:
it resizes through four windows per style, checks that every interactive
control stays inside the canvas, that `PropertyErrors` is empty and that the
pointer at a control's center hits that control, and writes PNG evidence.

## Scene flow observation

`SceneFlowController` belongs to core Nova3D and owns no Gum object. A game
subscribes to its `StateChanged` event and maps phases to its own Gum screens;
Gum is an observer, never the source of the current phase. For example, a
game-owned handler can clear/push its menu screen on `Menu`, HUD on `Playing`
and a pause modal on `Paused`. Button handlers request `flow.Start`, `Pause`,
`Resume`, `Restart` or `ReturnToMenu`; they do not mutate screens as a substitute
for changing the flow. Run these transitions on the graphics thread. Let the
`GumUiScreenStack` own pushed screens, and dispose it before `GumUiHost`.

No `Nova3D.UI.Gum` reference is required by core scene loading or flow.

## U3 navigation

`GumUiScreen` groups a direct Gum root control with navigation metadata. It does
not replace or wrap the controls inside that root:

```csharp
var root = new Panel();
root.Dock(Gum.Wireframe.Dock.Fill);

var resume = new Button { Text = "Resume" };
root.AddChild(resume);

var pause = new GumUiScreen(root, "Pause")
{
    InitialFocus = resume,
    InputMode = GumUiInputMode.Exclusive,
    CoversPrevious = false
};

screens.Push(pause);
```

After `Push`, `GumUiScreenStack` owns the screen. `Pop`, `Clear` or disposing the
stack detaches and disposes it. Do not reuse or manually dispose a pushed screen.
Only the top screen receives `Update`:

- `CoversPrevious = true` hides the previous screen, suitable for normal menu
  navigation;
- `CoversPrevious = false` leaves it visible without updating it, suitable for
  pause menus and modal dialogs;
- `InitialFocus` restores deterministic keyboard/gamepad navigation on entry;
- the top screen determines the host input mode.

`Enter` and `Leave` are lifecycle hooks for game-specific behavior. Animated
transitions are intentionally not part of the U3 foundation.

The validation overlay provides an options screen, a pause modal, Back/Resume
actions and `Escape` navigation. The pause modal includes the explicit Exit
action because `Escape` is reserved for navigation during the spike.

## U4 HUD

HUD content remains made of direct Gum controls. `GumValueBinding<T>` is a
small change detector: it applies a value only when it differs from the last
one, so labels and bars are updated without rebuilding the visual tree:

```csharp
var healthText = new Label();
var healthBar = new Slider { Minimum = 0, Maximum = 100, IsEnabled = false };
var textBinding = new GumValueBinding<int>(value => healthText.Text = $"HP {value}");
var barBinding = new GumValueBinding<int>(value => healthBar.Value = value);

textBinding.Set(health);
barBinding.Set(health);
```

Use Gum anchors on the existing controls for responsive HUD layout. The host's
scaling policy owns the virtual canvas; HUD code must not cache the initial
back-buffer size.

`GumWorldMarker` projects a `Vector3` with the game's real view, projection and
`Viewport`, then converts the result to the current Gum canvas. It hides the
control behind the camera or outside the viewport by default. Set
`ClampToCanvas` to keep an off-screen indicator at `CanvasMargin`.

`GumNotificationQueue` creates a fixed pool of ordinary Gum `Label` controls at
construction and reuses them. `Enqueue` never creates a control and `Update`
does not allocate. Capacity is explicit; when all slots are active, the next
slot is replaced. The queue does not own the containing screen—the screen stack
continues to own and dispose the visual tree.

The CityBenchmark U4 overlay validates a bottom-left health label/bar,
bottom-right notifications, resize anchors and a marker projected over the
world origin. Its metrics remain CPU/allocation measurements, not GPU timings.

## U5 themes and fonts

`GumUiTheme` is a set of reusable visual tokens for Gum V3 controls. It applies
colors and `GumFontStyle` to existing `Button`, `Label`, `Slider` and `CheckBox`
instances; it does not create, own, wrap or dispose those controls:

```csharp
var theme = new GumUiTheme
{
    SurfaceColor = new Color(82, 56, 36),     // buttons, tracks, check boxes
    ForegroundColor = new Color(250, 240, 220), // text on SurfaceColor
    AccentColor = new Color(196, 98, 45),     // focus, slider thumb, check mark
    LabelColor = new Color(46, 34, 24),       // labels on a light panel
    TitleFont = new GumFontStyle(76, family: "Marcellus"),
    BodyFont = new GumFontStyle(28, family: "Crimson Text"),
    ButtonFont = new GumFontStyle(30, family: "Marcellus")
};
theme.ValidateAccessibility(ui.Accessibility);          // foreground vs surface
theme.ValidateLabelContrast(panelColor, ui.Accessibility); // labels vs their panel

var title = new Label { Text = "Northern Passes" };
theme.Apply(title, title: true);
```

The default token values are a neutral technical starter, not a style. Every
game chooses its own palette, fonts and composition from `GAME_DESIGN.md`.

The helper targets Gum's typed V3 visuals initialized by `GumUiHost`. If a game
replaces a control with a custom visual, it must style that visual directly;
silently guessing child names would make themes brittle.

### Fonts

Gum renders a `FontSize`, `FontFamily`, bold or italic other than its built-in
18-pixel default only when a font generator is available. `GumUiHost` registers
KernSmith (`KernSmith.MonoGameGum`, pinned to the Gum version) as Gum's
in-memory generator when `EnableRuntimeFonts` is true (default). Without it,
Gum silently fell back to the default font: before this fix every theme font
size and family was ignored, which made all generated games share one look.

Ship the game's fonts instead of relying on system fonts:

```csharp
ui.RegisterFont("Space Mono", "Assets/Fonts/SpaceMono-Regular.ttf");
ui.RegisterFont("Space Mono", "Assets/Fonts/SpaceMono-Bold.ttf", "Bold");
```

Relative paths resolve from the executable directory; copy the files with
`CopyToOutputDirectory`. Register during setup, before creating controls that
use the family. The host unregisters its fonts on `Dispose`. Gum still owns
generated fonts and caches; `GumFontStyle` only assigns `FontFamily`,
`FontSize`, bold and italic and never disposes font resources.

Gum reports failed property assignments (for example a font that could not be
generated) only on standard error. `GumUiHost.PropertyErrors` records them;
it must be empty in a smoke run.

## U5 gamepad navigation and accessibility

Gum continues to own directional focus navigation and primary activation. Give
every navigable screen an `InitialFocus`; the screen stack restores it when a
screen is pushed or revealed. The host additionally exposes a single edge-based
back action:

```csharp
ui.Update(gameTime);
if (ui.Navigation.BackPressed)
    screens.Pop();
```

`BackPressed` maps keyboard `Escape` and gamepad `B`/`Back` without firing every
frame while held. `BackPlayer` identifies the gamepad that requested it and is
`null` for keyboard. Keyboard/gamepad options on `GumUiHostOptions` also govern
this action. Do not poll the same buttons again in gameplay while UI captures
that device.

Configure the baseline accessibility policy on the host:

```csharp
Accessibility = new GumUiAccessibilitySettings
{
    TextScale = 1.0f,
    MinimumHitTarget = 44f,
    MinimumContrastRatio = 4.5f,
    ReducedMotion = true
}
```

Passing this policy to `GumUiTheme.Apply` scales text and expands interactive
controls to the minimum target. Call `theme.ValidateAccessibility(policy)` once
after constructing a theme; it checks foreground/surface contrast using relative
luminance. This is intentionally a basic foundation, not a screen-reader API.
`ReducedMotion` is exposed for game-owned transitions and animations; the
current screen stack has no animated transitions, so it already honors it.

The benchmark uses a 44-pixel minimum target, a 4.5:1 contrast requirement and
the same back flow for keyboard and controller. Visual validation must still
cover focus visibility, D-pad/stick movement, `A`, `B`, resize and text clipping.

## U5 project template

Generate a 3D starter with the optional UI integration using:

```powershell
dotnet new nova3d -n MyUiGame --ui
```

The option conditionally adds `Nova3D.UI.Gum` and activates `Game/UiOverlay.cs`,
a deliberately unstyled lifecycle starter using `Fit` at 1920x1080. It is not a
menu design; replace it from `GAME_DESIGN.md` and add fonts under
`Assets/Fonts` (see its README).
The generated lifecycle follows the same host contract as the benchmark:
initialize after `base.Initialize`, update before gameplay input, draw after the
world and dispose before world resources. Without `--ui`, neither the package
reference nor UI code is active. `--ui` can be combined with `--physics`.

## UI gate result

The optional UI gate was approved on 2026-09-24. The validation covered the Gum
host lifecycle, rendering after the 3D scene, resize behavior, mouse/keyboard/
gamepad interaction, screen navigation, modal input, responsive HUD elements,
notifications, world markers, themes, basic accessibility and the `--ui`
template workflow.

The CityBenchmark overlay exposes smoothed CPU update/draw time and managed
bytes per frame while running over the full 3D benchmark. These values are
diagnostics rather than GPU measurements and remain visible for future
regression comparisons. Package and template validation additionally built all
four generated variants: default, `--physics`, `--ui`, and `--physics --ui`.

The v0.2 visual presentation is intentionally utilitarian. Visual polish,
custom art direction and richer animation are future product work and were not
gate blockers; functional behavior and architectural isolation were approved.
`Samples/GumMenus` now shows three unrelated menu identities (arcade, frontier
and terminal) built from the same Gum controls, settings and screen stack, to
show agents the range expected instead of one layout to copy.

Gate invariants:

- core `Nova3D` has no Gum dependency;
- the default template has no Gum package or UI source file;
- UI controls remain direct Gum controls;
- lifecycle and GPU-thread ownership are explicit;
- gameplay actions remain game-owned;
- performance diagnostics stay available in the benchmark.
