using System.Diagnostics;
using Gum;
using Gum.Forms;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Wireframe;
using KernSmith.Gum;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RenderingLibrary;

namespace Nova3D.UI.Gum;

/// <summary>Owns one Gum service lifecycle without wrapping Gum controls.</summary>
public sealed class GumUiHost : IDisposable
{
    private const int MaximumRecordedPropertyErrors = 64;
    private static GumUiHost? _active;
    private readonly Game _game;
    private readonly GumUiHostOptions _options;
    private readonly Point? _referenceResolution;
    private readonly List<string> _propertyErrors = new();
    private readonly List<(string Family, string? Style)> _registeredFonts = new();
    private readonly Action<string> _propertyErrorHandler;
    private readonly KernSmithFontCreator? _fontCreator;
    private readonly bool _previousOversampling;
    private Point _appliedBackBuffer;
    private long _updateAllocatedBytes;
    private bool _disposed;

    public GumUiHost(Game game, GumUiHostOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (_active is not null)
            throw new InvalidOperationException("Only one GumUiHost can be active at a time.");

        _game = game;
        _options = options ?? new GumUiHostOptions();
        _options.Validate();
        _referenceResolution = _options.EffectiveReferenceResolution;
        _propertyErrorHandler = RecordPropertyError;
        _previousOversampling = TextRuntime.UseFontOversampling;
        bool initialized = false;
        try
        {
            Service.Initialize(game, DefaultVisualsVersion.V3);
            initialized = true;
            Service.ContentLoader!.XnaContentManager = game.Content;
            CustomSetPropertyOnRenderable.PropertyAssignmentError += _propertyErrorHandler;

            if (_options.EnableRuntimeFonts)
            {
                _fontCreator = new KernSmithFontCreator(game.GraphicsDevice);
                CustomSetPropertyOnRenderable.InMemoryFontCreator = _fontCreator;
                TextRuntime.UseFontOversampling = _options.CrispScaledText;
            }

            ConfigureScaling();

            FrameworkElement.KeyboardsForUiControl.Clear();
            if (_options.EnableKeyboard)
                FrameworkElement.KeyboardsForUiControl.Add(Service.Keyboard);
            FrameworkElement.GamePadsForUiControl.Clear();
            if (_options.EnableGamePads)
                FrameworkElement.GamePadsForUiControl.AddRange(Service.Gamepads);
            InputMode = _options.InputMode;
            Navigation.Reset(_options.EnableKeyboard, _options.EnableGamePads);
            _active = this;
        }
        catch
        {
            ReleaseGlobalHooks();
            if (initialized) Service.Uninitialize();
            throw;
        }
    }

    public GumService Service => GumService.Default;
    public GumUiInputMode InputMode { get; set; }
    public GumUiAccessibilitySettings Accessibility => _options.Accessibility;
    public GumUiNavigationInput Navigation { get; } = new();
    public GumUiFrameStatistics Statistics { get; private set; }
    public bool PointerOverUi { get; private set; }
    public bool CapturesMouse => InputMode == GumUiInputMode.Exclusive || PointerOverUi;
    public bool CapturesKeyboard => InputMode == GumUiInputMode.Exclusive;
    public bool CapturesGamePad => InputMode == GumUiInputMode.Exclusive;

    /// <summary>The scaling policy in use.</summary>
    public GumUiScalingMode ScalingMode => _options.ScalingMode;

    /// <summary>
    /// The design resolution UI coordinates are authored against, or null for Expand and for
    /// legacy ZoomHeight/ZoomWidth without <see cref="GumUiHostOptions.ReferenceResolution"/>.
    /// </summary>
    public Point? ReferenceResolution => _referenceResolution;

    /// <summary>Current canvas size and zoom. Updated before UI layout when the back buffer changes.</summary>
    public GumUiCanvasLayout Layout => new(Service.CanvasWidth, Service.CanvasHeight, Camera.Zoom);

    /// <summary>
    /// Gum property assignments that failed since the host started, such as a font that could not be
    /// generated and fell back to Gum's default. Empty in a correctly configured game; check it in
    /// smoke tests because Gum otherwise only writes these messages to standard error.
    /// </summary>
    public IReadOnlyList<string> PropertyErrors => _propertyErrors;

    public void Update(GameTime gameTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        ApplyReferenceLayoutIfResized();
        Service.Update(gameTime);
        Navigation.Update(_options.EnableKeyboard, _options.EnableGamePads);
        double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _updateAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        PointerOverUi = Service.Cursor.FrameworkElementOver is not null ||
                        (Service.Cursor.PrimaryDown &&
                         Service.Cursor.FrameworkElementPushed is not null);
        Statistics = Statistics with
        {
            UpdateMilliseconds = Smooth(Statistics.UpdateMilliseconds, elapsed)
        };
    }

    /// <summary>Draw after the world and post-processing have resolved to the back buffer.</summary>
    public void Draw()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        Service.Draw();
        double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long allocated = _updateAllocatedBytes +
                         GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Statistics = new GumUiFrameStatistics(
            Statistics.UpdateMilliseconds,
            Smooth(Statistics.DrawMilliseconds, elapsed),
            allocated);
    }

    /// <summary>
    /// Registers a TTF/OTF/WOFF file shipped with the game under a font family name, so
    /// <see cref="GumFontStyle"/> can use it on every platform without relying on system fonts.
    /// Relative paths are resolved from <see cref="AppContext.BaseDirectory"/>. Call during setup,
    /// before creating controls that use the family. Register bold or italic files with
    /// <paramref name="style"/> "Bold", "Italic" or "Bold Italic".
    /// </summary>
    public void RegisterFont(string family, string path, string? style = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_fontCreator is null)
            throw new InvalidOperationException(
                "RegisterFont requires GumUiHostOptions.EnableRuntimeFonts = true.");

        string fullPath = Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
        string extension = Path.GetExtension(fullPath).ToLowerInvariant();
        if (extension is not (".ttf" or ".otf" or ".woff"))
            throw new ArgumentException(
                $"Font '{fullPath}' must be a .ttf, .otf or .woff file.", nameof(path));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException(
                $"Font file for family '{family}' was not found. Copy it to the output directory " +
                "(for example Assets/Fonts with CopyToOutputDirectory) or pass an absolute path.",
                fullPath);

        // KernSmith keeps registered fonts in a process-wide table; the host unregisters them on Dispose.
        KernSmithFontCreator.RegisterFont(family, File.ReadAllBytes(fullPath), style);
        _registeredFonts.Add((family, style));
    }

    public void Dispose()
    {
        if (_disposed) return;
        FrameworkElement.KeyboardsForUiControl.Clear();
        FrameworkElement.GamePadsForUiControl.Clear();
        ReleaseGlobalHooks();
        Service.Uninitialize();
        _active = null;
        _disposed = true;
    }

    private static Camera Camera => SystemManagers.Default.Renderer.Camera;

    private void ConfigureScaling()
    {
        if (_referenceResolution is not null)
        {
            ApplyReferenceLayout(force: true);
            return;
        }

        switch (_options.ScalingMode)
        {
            case GumUiScalingMode.Expand:
                Service.EnableExpandToWindow(_options.DefaultZoom);
                break;
            case GumUiScalingMode.ZoomHeight:
                Service.EnableZoomToWindow(WindowZoomMode.HeightDominant, _options.DefaultZoom);
                break;
            case GumUiScalingMode.ZoomWidth:
                Service.EnableZoomToWindow(WindowZoomMode.WidthDominant, _options.DefaultZoom);
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void ApplyReferenceLayoutIfResized()
    {
        if (_referenceResolution is not null) ApplyReferenceLayout(force: false);
    }

    private void ApplyReferenceLayout(bool force)
    {
        PresentationParameters presentation = _game.GraphicsDevice.PresentationParameters;
        var backBuffer = new Point(presentation.BackBufferWidth, presentation.BackBufferHeight);
        if (!force && backBuffer == _appliedBackBuffer) return;
        if (backBuffer.X <= 0 || backBuffer.Y <= 0) return; // minimized window

        GumUiCanvasLayout layout = GumUiCanvasLayout.Compute(
            _options.ScalingMode, backBuffer.X, backBuffer.Y,
            _referenceResolution!.Value, _options.DefaultZoom);
        Camera camera = Camera;
        camera.X = 0f;
        camera.Y = 0f;
        camera.Zoom = layout.Zoom;
        Service.CanvasWidth = layout.CanvasWidth;
        Service.CanvasHeight = layout.CanvasHeight;
        Service.Root.UpdateLayout();
        _appliedBackBuffer = backBuffer;
    }

    private void RecordPropertyError(string message)
    {
        if (_propertyErrors.Count < MaximumRecordedPropertyErrors)
            _propertyErrors.Add(message);
    }

    private void ReleaseGlobalHooks()
    {
        CustomSetPropertyOnRenderable.PropertyAssignmentError -= _propertyErrorHandler;
        foreach ((string family, string? style) in _registeredFonts)
            KernSmithFontCreator.UnregisterFont(family, style);
        _registeredFonts.Clear();
        if (_fontCreator is not null &&
            ReferenceEquals(CustomSetPropertyOnRenderable.InMemoryFontCreator, _fontCreator))
        {
            CustomSetPropertyOnRenderable.InMemoryFontCreator = null;
        }
        TextRuntime.UseFontOversampling = _previousOversampling;
    }

    private static double Smooth(double previous, double current) =>
        previous <= 0d ? current : previous * 0.95d + current * 0.05d;
}
