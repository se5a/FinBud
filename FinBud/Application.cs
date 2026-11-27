using System.Diagnostics;
using System.Runtime.InteropServices;
using ImGuiNET;
using SDL3;

namespace FinBud;

/// <summary>
/// SDL3 window + SDL3 2D renderer + Dear ImGui host.
/// Based on the FinBud SDL3-ImGui template's Application loop, using Pulsar4X's
/// ImGui 1.92 SDL3 platform/renderer backends (Platform/ImGuiSDL3*.cs).
/// </summary>
public sealed class Application : IDisposable
{
    public readonly nint Window;
    public readonly nint Renderer;
    private readonly ImGuiSDL3 _platform;
    private readonly ImGuiSDL3Renderer _imguiRenderer;

    public bool IsRunning { get; private set; }

    private readonly Stopwatch _timer = Stopwatch.StartNew();
    private TimeSpan _time = TimeSpan.Zero;
    private SDL.Rect _screenClipRect;
    private bool _disposed;
    private nint _iniPath;

    /// <summary>Stop after this many frames (0 = run until closed). Used for headless smoke checks.</summary>
    public int MaxFrames { get; set; }

    public Application(string title, int width, int height)
    {
        // Only the core video subsystem: no TTF/image/mixer (ImGui uses its own font atlas,
        // and the file-picker icons are plain BMPs loaded by SDL core).
        if (!SDL.Init(SDL.InitFlags.Video))
            throw new Exception($"SDL_Init failed: {SDL.GetError()}");

        Window = SDL.CreateWindow(title, width, height, SDL.WindowFlags.Resizable);
        if (Window == IntPtr.Zero)
            throw new Exception($"SDL_CreateWindow failed: {SDL.GetError()}");

        Renderer = SDL.CreateRenderer(Window, null);
        if (Renderer == IntPtr.Zero)
            throw new Exception($"SDL_CreateRenderer failed: {SDL.GetError()}");

        SDL.SetRenderVSync(Renderer, 1);
        SetupScreenClipRect();

        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);

        var io = ImGui.GetIO();
        // Recover from unbalanced Begin/End etc. instead of asserting (same settings as Pulsar4X).
        io.ConfigErrorRecovery = true;
        io.ConfigErrorRecoveryEnableAssert = false;
        io.ConfigErrorRecoveryEnableTooltip = true;
        io.ConfigErrorRecoveryEnableDebugLog = true;
        // Window layout goes in the data folder, not the working directory. ImGui keeps the pointer, so it is
        // freed only after the context is destroyed.
        if (DataFolder.Root != "")
        {
            _iniPath = Marshal.StringToCoTaskMemUTF8(DataFolder.ImGuiIniPath);
            unsafe { io.NativePtr->IniFilename = (byte*)_iniPath; }
        }

        _platform = new ImGuiSDL3(Window, Renderer);
        _imguiRenderer = new ImGuiSDL3Renderer(Renderer);

        LoadIcons();
        ReceiptWindow.TextureCreator = CreatePreviewTexture;
        ReceiptWindow.TextureFreer = SDL.DestroyTexture;
        long maxTexture = SDL.GetNumberProperty(SDL.GetRendererProperties(Renderer), SDL.Props.RendererMaxTextureSizeNumber, 0);
        if (maxTexture > 0)
            ReceiptWindow.MaxTextureSize = (int)maxTexture;
    }

    /// <summary>Receipt preview: a static RGBA texture from pixels decoded (and shrunk if needed) off the frame loop.</summary>
    private nint CreatePreviewTexture(PreviewPixels pixels)
    {
        var texture = SDL.CreateTexture(Renderer, SDL.PixelFormat.ABGR8888, SDL.TextureAccess.Static, pixels.Width, pixels.Height);
        if (texture == IntPtr.Zero)
            return IntPtr.Zero;
        if (!SDL.UpdateTexture(texture, IntPtr.Zero, pixels.Rgba, pixels.Width * 4))
        {
            SDL.DestroyTexture(texture);
            return IntPtr.Zero;
        }
        return texture;
    }

    ~Application() => Dispose();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        GC.SuppressFinalize(this);
        IsRunning = false;

        foreach (var tex in IMWindows.ImageDict.Values)
        {
            if (tex != IntPtr.Zero)
                SDL.DestroyTexture(tex);
        }
        IMWindows.ImageDict.Clear();
        ReceiptWindow.FreeImage(now: true);

        _imguiRenderer.Dispose();
        _platform.Dispose();
        ImGui.DestroyContext();
        if (_iniPath != IntPtr.Zero)
            Marshal.FreeCoTaskMem(_iniPath);
        _iniPath = IntPtr.Zero;
        SDL.DestroyRenderer(Renderer);
        SDL.DestroyWindow(Window);
        SDL.Quit();
    }

    public void Run()
    {
        SDL.SetRenderDrawColor(Renderer, 25, 12, 20, 255);
        IsRunning = true;
        int frames = 0;

        while (IsRunning)
        {
            ImGui.GetIO().DeltaTime = Math.Max((float)(_timer.Elapsed - _time).TotalSeconds, 1e-4f);
            _time = _timer.Elapsed;

            PollEvents();
            if (!IsRunning)
                break;

            Update();
            Render();

            if (IMWindows.QuitRequested)
                IsRunning = false;
            if (MaxFrames > 0 && ++frames >= MaxFrames)
                IsRunning = false;
        }
    }

    private void PollEvents()
    {
        if (ImGui.GetIO().WantTextInput && !SDL.TextInputActive(Window))
            SDL.StartTextInput(Window);
        else if (!ImGui.GetIO().WantTextInput && SDL.TextInputActive(Window))
            SDL.StopTextInput(Window);

        while (SDL.PollEvent(out var ev))
        {
            _platform.ProcessEvent(ev);

            switch ((SDL.EventType)ev.Type)
            {
                case SDL.EventType.WindowCloseRequested:
                case SDL.EventType.Quit:
                    IsRunning = false;
                    break;
                case SDL.EventType.WindowResized:
                case SDL.EventType.WindowPixelSizeChanged:
                    SetupScreenClipRect();
                    break;
            }
        }
    }

    private void Update()
    {
        _platform.NewFrame();
        ImGui.NewFrame();

        IMWindows.MainWindow();

        ImGui.EndFrame();
    }

    private void Render()
    {
        SDL.RenderClear(Renderer);
        SDL.SetRenderClipRect(Renderer, _screenClipRect);

        ImGui.Render();
        // ImGui 1.92 creates/updates its textures (font atlas) during the frame, so upload them
        // after ImGui.Render() and before drawing. Pulsar's backend does this in NewFrame(); calling
        // it before ImGui.NewFrame() leaves the atlas un-uploaded on the first frame and cimgui asserts
        // ("ImDrawCmd is referring to ImTextureData that wasn't uploaded") when the menu bar draws.
        _imguiRenderer.NewFrame();
        _imguiRenderer.RenderDrawData(ImGui.GetDrawData());

        SDL.RenderPresent(Renderer);
    }

    private void LoadIcons()
    {
        foreach (var kvp in IMWindows.Imagefilenames)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Resources", kvp.Value);
            nint texture = IntPtr.Zero;
            var surface = SDL.LoadBMP(path);
            if (surface != IntPtr.Zero)
            {
                texture = SDL.CreateTextureFromSurface(Renderer, surface);
                SDL.DestroySurface(surface);
            }
            if (texture == IntPtr.Zero)
                Console.Error.WriteLine($"FinBud: could not load icon '{path}': {SDL.GetError()}");

            // IntPtr.Zero means "no icon"; MainWindow falls back to a text button.
            IMWindows.ImageDict[kvp.Key] = texture;
        }
    }

    private void SetupScreenClipRect()
    {
        SDL.GetWindowSize(Window, out int w, out int h);
        _screenClipRect = new SDL.Rect { X = 0, Y = 0, W = w, H = h };
    }
}
