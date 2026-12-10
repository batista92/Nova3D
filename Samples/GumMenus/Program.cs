using GumMenusSample;
using GumMenusSample.Styles;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Nova3D.Production.VisualTesting;
using Nova3D.UI.Gum;

// Usage:
//   dotnet run --project Samples/GumMenus                 interactive; F1/F2/F3 switch styles
//   dotnet run --project Samples/GumMenus -- --smoke [dir] resize/font/hit-test check + screenshots
int smokeIndex = Array.IndexOf(args, "--smoke");
string? smokeOutput = smokeIndex < 0 ? null
    : smokeIndex + 1 < args.Length ? args[smokeIndex + 1]
    : Path.Combine(AppContext.BaseDirectory, "smoke");

using var game = new GumMenusGame(smokeOutput);
game.Run();
return game.SmokeFailure is null ? 0 : 1;

internal sealed class GumMenusGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private readonly MenuStyle[] _styles = { new ArcadeStyle(), new FrontierStyle(), new TerminalStyle() };
    private readonly MenuSettings _settings = new();
    private readonly MenuSmoke? _smoke;
    private GumUiHost? _host;
    private GumUiScreenStack? _screens;
    private MenuContext? _context;
    private int _styleIndex;
    private KeyboardState _previousKeyboard;

    public GumMenusGame(string? smokeOutput)
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
            GraphicsProfile = GraphicsProfile.HiDef
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "Nova3D Sample - GumMenus (F1 Arcade · F2 Frontier · F3 Terminal)";
        if (smokeOutput is not null)
        {
            _smoke = new MenuSmoke(this, _graphics, Path.GetFullPath(smokeOutput));
            IsFixedTimeStep = false;
        }
    }

    public string? SmokeFailure => _smoke?.Failure;
    internal GumUiHost Host => _host!;
    internal int StyleCount => _styles.Length;
    internal MenuScreen? Current { get; private set; }
    internal string CurrentStyleName => _styles[_styleIndex].Name;

    protected override void Initialize()
    {
        base.Initialize();
        _host = new GumUiHost(this, new GumUiHostOptions
        {
            // Author every screen against 1920x1080; Fit keeps it whole at any window size.
            ScalingMode = GumUiScalingMode.Fit,
            ReferenceResolution = new Point(1920, 1080),
            InputMode = GumUiInputMode.Exclusive,
            Accessibility = new GumUiAccessibilitySettings { MinimumHitTarget = 44f }
        });

        // Fonts ship with the sample (SIL OFL); register before creating controls.
        _host.RegisterFont("Bungee", "Assets/Fonts/Bungee-Regular.ttf");
        _host.RegisterFont("Marcellus", "Assets/Fonts/Marcellus-Regular.ttf");
        _host.RegisterFont("Crimson Text", "Assets/Fonts/CrimsonText-Regular.ttf");
        _host.RegisterFont("Crimson Text", "Assets/Fonts/CrimsonText-Bold.ttf", "Bold");
        _host.RegisterFont("Space Mono", "Assets/Fonts/SpaceMono-Regular.ttf");
        _host.RegisterFont("Space Mono", "Assets/Fonts/SpaceMono-Bold.ttf", "Bold");

        _screens = new GumUiScreenStack(_host);
        _context = new MenuContext(_host, _settings, ShowOptions, Back, Play: () => { }, Quit: Exit);
        ShowStyle(0);
    }

    internal void ShowStyle(int index)
    {
        _styleIndex = index;
        _screens!.Clear();
        Push(_styles[index].CreateMainMenu(_context!));
    }

    internal void ShowOptions() => Push(_styles[_styleIndex].CreateOptions(_context!));

    private void Push(MenuScreen screen)
    {
        Current = screen;
        _screens!.Push(screen.Screen);
    }

    private void Back()
    {
        if (_screens!.Count > 1)
        {
            // Options screens rebuild the main menu so its references stay current.
            ShowStyle(_styleIndex);
        }
        else Exit();
    }

    protected override void Update(GameTime gameTime)
    {
        _host!.Update(gameTime);
        if (_smoke is null)
        {
            KeyboardState keyboard = Keyboard.GetState();
            for (int i = 0; i < _styles.Length; i++)
            {
                Keys key = Keys.F1 + i;
                if (keyboard.IsKeyDown(key) && _previousKeyboard.IsKeyUp(key)) ShowStyle(i);
            }
            _previousKeyboard = keyboard;
        }
        if (_host.Navigation.BackPressed) Back();
        _screens!.Update(gameTime);
        _styles[_styleIndex].Update((float)gameTime.TotalGameTime.TotalSeconds, _settings.ReducedMotion);
        _smoke?.Update();
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(_styles[_styleIndex].Backdrop);
        _host!.Draw();
        _smoke?.AfterDraw();
        base.Draw(gameTime);
    }

    protected override void UnloadContent()
    {
        _screens?.Dispose();
        _host?.Dispose();
        base.UnloadContent();
    }
}

/// <summary>
/// Windowed regression: for every style it changes the back buffer, then verifies fonts resolved,
/// every interactive control lies inside the canvas, and the pointer hits the primary control.
/// Each step also writes a PNG through VisualCaptureSession as presentation evidence.
/// </summary>
internal sealed class MenuSmoke
{
    private static readonly Point[] Resolutions = { new(1920, 1080), new(1280, 720), new(1024, 768), new(2560, 1080) };
    private const int SettleFrames = 6;

    private readonly GumMenusGame _game;
    private readonly GraphicsDeviceManager _graphics;
    private readonly string _output;
    private readonly List<(int Style, bool Options, Point Size)> _steps = new();
    private int _step = -1;
    private int _frame;
    private VisualCaptureSession? _capture;
    private bool _hoverPending;
    private int _hoverAttempts;

    public MenuSmoke(GumMenusGame game, GraphicsDeviceManager graphics, string output)
    {
        _game = game;
        _graphics = graphics;
        _output = output;
        for (int style = 0; style < 3; style++)
        {
            foreach (Point size in Resolutions) _steps.Add((style, false, size));
            _steps.Add((style, true, new Point(1280, 720)));
            _steps.Add((style, true, new Point(1024, 768)));
        }
    }

    private readonly List<string> _failures = new();
    public string? Failure => _failures.Count == 0 ? null : string.Join(Environment.NewLine, _failures);

    public void Update()
    {
        if (_hoverPending)
        {
            MenuScreen current = _game.Current!;
            object? over = _game.Host.Service.Cursor.FrameworkElementOver;
            // The OS pointer is asynchronous; allow a few frames before judging the hit test.
            if (!ReferenceEquals(over, current.Primary) && ++_hoverAttempts < 4)
            {
                MovePointerToPrimary();
                return;
            }
            _hoverPending = false;
            if (!ReferenceEquals(over, current.Primary))
            {
                var cursor = _game.Host.Service.Cursor;
                string Bounds(Gum.Forms.Controls.FrameworkElement e) =>
                    $"({e.AbsoluteLeft:F0},{e.AbsoluteTop:F0})-({e.AbsoluteLeft + e.ActualWidth:F0},{e.AbsoluteTop + e.ActualHeight:F0})";
                Fail($"pointer at the primary control's center {Bounds(current.Primary)} hit " +
                     (over is Gum.Forms.Controls.FrameworkElement hit ? $"{hit.GetType().Name} {Bounds(hit)}" : "nothing") +
                     $"; cursor canvas ({cursor.XRespectingGumZoomAndBounds():F0},{cursor.YRespectingGumZoomAndBounds():F0})");
            }
            NextStep();
            return;
        }

        if (_step < 0) { NextStep(); return; }
        _frame++;
        if (_frame == SettleFrames)
        {
            (int style, bool options, Point size) = _steps[_step];
            string name = $"{_game.CurrentStyleName}-{(options ? "options" : "main")}-{size.X}x{size.Y}";
            _capture = new VisualCaptureSession(_game.GraphicsDevice,
                new VisualCapturePlan(name, size.X, size.Y, seed: 1, TimeSpan.FromSeconds(1d / 60d), 0),
                _output, "DesktopGL");
        }
    }

    public void AfterDraw()
    {
        if (_capture is null) return;
        VisualCaptureResult? result = _capture.CompleteFrame();
        if (result is null) return;
        _capture = null;
        CheckLayout();
        _hoverAttempts = 0;
        MovePointerToPrimary();
        _hoverPending = true;
    }

    /// <summary>Moves the OS pointer over the primary control; Gum reads it on the next Update.</summary>
    private void MovePointerToPrimary()
    {
        GumUiCanvasLayout layout = _game.Host.Layout;
        var primary = _game.Current!.Primary;
        Mouse.SetPosition(
            (int)((primary.AbsoluteLeft + primary.ActualWidth / 2f) * layout.Zoom),
            (int)((primary.AbsoluteTop + primary.ActualHeight / 2f) * layout.Zoom));
    }

    private void CheckLayout()
    {
        GumUiHost host = _game.Host;
        if (host.PropertyErrors.Count > 0)
            Fail("Gum property errors: " + string.Join(" | ", host.PropertyErrors));

        GumUiCanvasLayout layout = host.Layout;
        foreach (var control in _game.Current!.Interactive)
        {
            float left = control.AbsoluteLeft, top = control.AbsoluteTop;
            float right = left + control.ActualWidth, bottom = top + control.ActualHeight;
            if (left < -0.5f || top < -0.5f || right > layout.CanvasWidth + 0.5f || bottom > layout.CanvasHeight + 0.5f)
                Fail($"{control.GetType().Name} '{control.Name}' at ({left:F0},{top:F0})-({right:F0},{bottom:F0}) " +
                     $"is outside the {layout.CanvasWidth:F0}x{layout.CanvasHeight:F0} canvas");
        }
    }

    private void NextStep()
    {
        _step++;
        _frame = 0;
        if (_step >= _steps.Count)
        {
            Console.WriteLine(Failure is null
                ? $"GumMenus smoke PASS | {_steps.Count} captures | 3 styles | fonts, bounds, hit-test | {_output}"
                : $"GumMenus smoke FAIL | {_failures.Count} issue(s) | captures in {_output}{Environment.NewLine}{Failure}");
            _game.Exit();
            return;
        }

        (int style, bool options, Point size) = _steps[_step];
        Mouse.SetPosition(0, 0); // keep hover state out of the evidence screenshot
        _game.ShowStyle(style);
        if (options) _game.ShowOptions();
        if (_graphics.PreferredBackBufferWidth != size.X || _graphics.PreferredBackBufferHeight != size.Y)
        {
            _graphics.PreferredBackBufferWidth = size.X;
            _graphics.PreferredBackBufferHeight = size.Y;
            _graphics.ApplyChanges();
        }
    }

    private void Fail(string message)
    {
        (int style, bool options, Point size) = _steps[_step];
        _failures.Add($"  {_game.CurrentStyleName} {(options ? "options" : "main")} {size.X}x{size.Y}: {message}");
    }
}
