using FinBud;

// Every runtime file lives in the per-user data folder (migrated once from an older FinBud folder).
DataFolder.Initialise();

using var app = new Application("FinBud", 1280, 800);

// "--frames N": render N frames and exit (startup smoke check, e.g. with SDL_VIDEO_DRIVER=dummy).
int idx = Array.IndexOf(args, "--frames");
if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out var frames))
    app.MaxFrames = frames;

app.Run();
