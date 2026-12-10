# Fonts

Typography is part of the game's identity. Choose fonts that fit the art
direction in `GAME_DESIGN.md` (for example a chunky display face for an arcade
racer, a classical serif for an exploration game, a monospace for a sci-fi
console) instead of keeping Gum's default font.

1. Add `.ttf`, `.otf` or `.woff` files here together with their license file.
   Use fonts whose license allows redistribution with the game, such as the SIL
   Open Font License. Do not depend on fonts installed on the developer's PC.
2. Register each file once, after creating `GumUiHost` and before creating
   controls:

   ```csharp
   ui.RegisterFont("Display", "Assets/Fonts/MyDisplay-Regular.ttf");
   ui.RegisterFont("Body", "Assets/Fonts/MyBody-Regular.ttf");
   ui.RegisterFont("Body", "Assets/Fonts/MyBody-Bold.ttf", "Bold");
   ```

3. Use the family names in `GumUiTheme` / `GumFontStyle`:

   ```csharp
   TitleFont = new GumFontStyle(84, family: "Display"),
   BodyFont = new GumFontStyle(28, family: "Body"),
   ButtonFont = new GumFontStyle(30, family: "Body", isBold: true)
   ```

Sizes are in 1920x1080 canvas units when the host uses `GumUiScalingMode.Fit`.
Check the smallest supported window: at 1280x720 a 24-unit body font renders
at 16 pixels. After running the game, `GumUiHost.PropertyErrors` must be empty;
a font that could not be generated is reported there and falls back to Gum's
default font.

Files in `Assets/` are copied to the output directory by the project file.
