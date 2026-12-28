using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using GillionsGameSync;

// Where the Game Sync windows open, with the plugin's own window file and the real ImGui; no game, services or network.
// Argument: the Dalamud library directory. Each frame follows Dalamud 15.0.5.0's WindowHost.DrawInternal: OnOpen once per
// opening, PreDraw, the size and its limits times the UI scale, Begin, Draw unless collapsed, End.
if (args.Length != 1) throw new ArgumentException("Argument: the Dalamud library directory.");
string libs = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) => {
    var file = Path.Combine(libs, name.Name + ".dll");
    return File.Exists(file) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(file) : null;
};
Game.Native = NativeLibrary.Load(Path.Combine(libs, "cimgui.dll"));
Placement.Run();

static class Placement {
    private static int passed;

    private static void Near(Vector2 actual, Vector2 expected, string name) {
        // ImGui puts a window on whole pixels.
        if (Vector2.Distance(actual, expected) > 1.5f) throw new Exception($"{name}: at {actual}, expected {expected}");
        passed++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run() {
        var screens = new (string Name, Vector2 Pos, Vector2 Size)[] {
            ("main monitor", new(0, 0), new(1920, 1080)),
            ("second monitor on the right", new(2560, 180), new(1920, 1080)),
            ("second monitor on the left", new(-1920, -200), new(1920, 1080)),
        };
        foreach (var screen in screens)
            foreach (float scale in new[] { 1f, 1.5f }) {
                string at = $"{screen.Name}, scale {scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                UpdateWindow(at, screen.Pos, screen.Size, scale);
                FirstTimeWindow("main", "main window", new(600, 460), at, screen.Pos, screen.Size, scale);
                FirstTimeWindow("pairing", "welcome window", new(460, 520), at, screen.Pos, screen.Size, scale);
            }
        TooLarge();
        FirstTimeTooLarge("main", "main window", new(600, 460));
        FirstTimeTooLarge("pairing", "welcome window", new(460, 520));
        MovedWhileCollapsed();
        OverlayUnchanged();
        Console.WriteLine($"Window placement passed: {passed} checks.");
    }

    private static void UpdateWindow(string at, Vector2 pos, Vector2 size, float scale) {
        var center = pos + size / 2;
        using (var game = new Game(pos, size, scale)) {
            var window = game.Window("notes");
            window.Open(); game.Frames(window, 3);
            Near(window.Size, new Vector2(560, 620) * scale, $"update window size, {at}");
            Near(window.Center, center, $"update window first opening, {at}");
            var moved = pos + new Vector2(80, 90);
            window.MoveTo = moved; game.Frames(window, 3);
            Near(window.Pos, moved, $"update window stays where the player moved it, {at}");
            // The game's interface is hidden, for example in a cutscene: Dalamud draws nothing and the window stays open.
            game.Hidden(5); game.Frames(window, 3);
            Near(window.Pos, moved, $"update window stays after a cutscene, {at}");
            window.Close(); game.Frames(window, 2);
            window.Open(); game.Frames(window, 3);
            Near(window.Center, center, $"update window opened again, {at}");
            var resized = new Vector2(700, 500) * scale;
            window.ResizeTo = resized; game.Frames(window, 2);
            window.Close(); game.Frames(window, 2);
            window.Open(); game.Frames(window, 3);
            Near(window.Size, resized, $"update window keeps the player's size, {at}");
            Near(window.Center, center, $"update window opened again in the player's size, {at}");
        }
        using (var game = new Game(pos, size, scale)) {
            var window = game.Window("notes");
            game.Saved(window, pos + new Vector2(20, 30), new Vector2(640, 520) * scale);
            window.Open(); game.Frames(window, 3);
            Near(window.Size, new Vector2(640, 520) * scale, $"update window keeps a saved size, {at}");
            Near(window.Center, center, $"update window with a saved place, {at}");
        }
        using (var game = new Game(pos, size, scale)) {
            // Collapsed, closed and opened again: Dalamud does not call Draw, and the player can still move the window.
            var window = game.Window("notes");
            window.Open(); game.Frames(window, 3);
            window.Collapse = true; game.Frames(window, 2);
            window.Close(); game.Frames(window, 2);
            int drawn = window.Drawn;
            window.Open(); game.Frames(window, 3);
            if (window.Drawn != drawn) throw new Exception($"update window opened collapsed was drawn, {at}");
            var moved = pos + new Vector2(300, 310);
            window.MoveTo = moved; game.Frames(window, 3);
            Near(window.Pos, moved, $"update window moved while collapsed, {at}");
        }
    }

    // The main and the welcome window: the center without a saved place, otherwise where the player left them.
    private static void FirstTimeWindow(string field, string name, Vector2 opens, string at, Vector2 pos, Vector2 size, float scale) {
        var center = pos + size / 2;
        using (var game = new Game(pos, size, scale)) {
            var window = game.Window(field);
            window.Open(); game.Frames(window, 3);
            Near(window.Size, opens * scale, $"{name} size, {at}");
            Near(window.Center, center, $"{name} without a saved place, {at}");
            var moved = pos + new Vector2(80, 90);
            window.MoveTo = moved; game.Frames(window, 3);
            window.Close(); game.Frames(window, 2);
            window.Open(); game.Frames(window, 3);
            Near(window.Pos, moved, $"{name} opened again stays where the player left it, {at}");
        }
        using (var game = new Game(pos, size, scale)) {
            var window = game.Window(field);
            var saved = pos + new Vector2(120, 140);
            game.Saved(window, saved, opens * scale);
            window.Open(); game.Frames(window, 3);
            Near(window.Pos, saved, $"{name} with a saved place, {at}");
        }
    }

    // A window larger than the screen: its title bar stays in view, on the screen's own top left corner.
    private static void TooLarge() {
        var pos = new Vector2(2560, 180);
        using var game = new Game(pos, new(1280, 720), 1.5f);
        var window = game.Window("notes");
        window.Open(); game.Frames(window, 3);
        Near(window.Pos, new(pos.X + (1280 - 840) / 2f, pos.Y), "update window larger than the screen keeps its title bar in view");
    }

    // #1884: the same for the main and the welcome window, which only open in the center until the player has moved them.
    private static void FirstTimeTooLarge(string field, string name, Vector2 opens) {
        var pos = new Vector2(2560, 180); var size = new Vector2(1280, 600); const float scale = 1.5f;
        using (var game = new Game(pos, size, scale)) {
            var window = game.Window(field);
            window.Open(); game.Frames(window, 3);
            Near(window.Pos, new(pos.X + (size.X - opens.X * scale) / 2, pos.Y), $"{name} larger than the screen keeps its title bar in view");
            var moved = pos + new Vector2(30, -50);
            window.MoveTo = moved; game.Frames(window, 3);
            window.Close(); game.Frames(window, 2);
            window.Open(); game.Frames(window, 3);
            Near(window.Pos, moved, $"{name} larger than the screen opened again stays where the player left it");
        }
        // A place saved on a monitor to the left of and above the game's own screen.
        using (var game = new Game(pos, size, scale)) {
            var window = game.Window(field);
            var saved = pos + new Vector2(-1500, -120);
            game.Saved(window, saved, opens * scale);
            window.Open(); game.Frames(window, 3);
            Near(window.Pos, saved, $"{name} saved on another monitor stays there");
        }
    }

    // #1884: opened collapsed, moved to a monitor to the left and above, then expanded: it stays there.
    private static void MovedWhileCollapsed() {
        var pos = new Vector2(2560, 180);
        using var game = new Game(pos, new(1920, 1080), 1f);
        var window = game.Window("notes");
        window.Open(); game.Frames(window, 3);
        window.Collapse = true; game.Frames(window, 2);
        window.Close(); game.Frames(window, 2);
        window.Open(); game.Frames(window, 3);
        var moved = pos + new Vector2(-1500, -120);
        window.MoveTo = moved; game.Frames(window, 3);
        window.Expand = true; game.Frames(window, 3);
        Near(window.Pos, moved, "update window moved to another monitor while collapsed stays when expanded");
    }

    // The Hunt overlay opens where Dalamud puts it, as before.
    private static void OverlayUnchanged() {
        using var game = new Game(new(0, 0), new(1920, 1080), 1f);
        var window = game.Window("hunts");
        window.Open(); game.Frames(window, 3);
        Near(window.Pos, new(60, 60), "Hunt overlay opens at ImGui's own place");
    }
}

// One game screen with its own ImGui; the font is ImGui's own, since only places and sizes count here.
// Platform windows are on, as in the game with more than one monitor: the game's screen then starts at its real place on the
// desktop. One large monitor list covers all screens used here.
sealed unsafe class Game : IDisposable {
    internal static nint Native;
    private static Vector2 screenPos, screenSize;
    private readonly float scale;
    private readonly PublicGameSyncUi ui;

    internal Game(Vector2 pos, Vector2 size, float scale) {
        screenPos = pos; screenSize = size; this.scale = scale;
        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.DisplaySize = size; io.DeltaTime = 1f / 60; io.IniFilename = null; io.LogFilename = null; io.FontGlobalScale = scale;
        byte* pixels = null; int width = 0, height = 0, bytes = 0;
        io.Fonts.AddFontDefault(); io.Fonts.Build(); io.Fonts.GetTexDataAsRGBA32(0, &pixels, &width, &height, &bytes);
        io.Fonts.SetTexID(0, new ImTextureID(1ul));
        io.ConfigFlags |= ImGuiConfigFlags.ViewportsEnable;
        io.BackendFlags |= ImGuiBackendFlags.PlatformHasViewports | ImGuiBackendFlags.RendererHasViewports;
        var platform = ImGui.GetPlatformIO().Handle;
        platform->PlatformCreateWindow = platform->PlatformDestroyWindow = platform->PlatformShowWindow
            = (delegate* unmanaged<ImGuiViewport*, void>)&Nothing;
        platform->PlatformSetWindowPos = platform->PlatformSetWindowSize = (delegate* unmanaged<ImGuiViewport*, Vector2, void>)&NothingAt;
        platform->PlatformSetWindowTitle = (delegate* unmanaged<ImGuiViewport*, byte*, void>)&NothingNamed;
        ((delegate* unmanaged<ImGuiPlatformIO*, void*, void>)NativeLibrary.GetExport(Native, "ImGuiPlatformIO_Set_Platform_GetWindowPos"))
            (platform, (delegate* unmanaged<ImGuiViewport*, Vector2*, void>)&ScreenPos);
        ((delegate* unmanaged<ImGuiPlatformIO*, void*, void>)NativeLibrary.GetExport(Native, "ImGuiPlatformIO_Set_Platform_GetWindowSize"))
            (platform, (delegate* unmanaged<ImGuiViewport*, Vector2*, void>)&ScreenSize);
        // The monitor list is an ImVector: size, capacity, data. ImGui frees the data itself.
        var monitor = (ImGuiPlatformMonitor*)ImGui.MemAlloc((nuint)sizeof(ImGuiPlatformMonitor));
        *monitor = new() { MainPos = new(-4000, -4000), MainSize = new(12000, 12000), WorkPos = new(-4000, -4000), WorkSize = new(12000, 12000), DpiScale = 1 };
        var monitors = (int*)&platform->Monitors;
        monitors[0] = monitors[1] = 1; *(ImGuiPlatformMonitor**)(monitors + 2) = monitor;
        ImGui.GetMainViewport().Handle->PlatformHandle = (void*)1;
        ui = new PublicGameSyncUi(() => { }, () => { }, () => { }, new HuntProgressState(), () => false, () => { }, () => { },
            _ => { }, () => { }, GillionsPage.Status, false, false, false);
        ui.AddUpdateNotes(() => { }, false);
    }

    internal Driven Window(string field) => new((Window)typeof(PublicGameSyncUi)
        .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui)!);

    // What Dalamud's saved window file holds for this window: the place counts from the game screen's corner, and the name is
    // the part from ### on.
    internal void Saved(Driven window, Vector2 at, Vector2 savedSize) {
        at -= screenPos;
        string name = window.Value.WindowName[window.Value.WindowName.IndexOf("###", StringComparison.Ordinal)..];
        ImGui.LoadIniSettingsFromMemory($"[Window][{name}]\nPos={(int)at.X},{(int)at.Y}\nSize={(int)savedSize.X},{(int)savedSize.Y}\nCollapsed=0\n\n");
    }

    [UnmanagedCallersOnly] private static void Nothing(ImGuiViewport* screen) { }
    [UnmanagedCallersOnly] private static void NothingAt(ImGuiViewport* screen, Vector2 value) { }
    [UnmanagedCallersOnly] private static void NothingNamed(ImGuiViewport* screen, byte* title) { }
    [UnmanagedCallersOnly] private static void ScreenPos(ImGuiViewport* screen, Vector2* value) => *value = screenPos;
    [UnmanagedCallersOnly] private static void ScreenSize(ImGuiViewport* screen, Vector2* value) => *value = screenSize;

    private static void End() { ImGui.Render(); ImGui.UpdatePlatformWindows(); }

    internal void Hidden(int frames) {
        for (int i = 0; i < frames; i++) { ImGui.NewFrame(); End(); }
    }

    internal void Frames(Driven window, int frames) {
        for (int i = 0; i < frames; i++) { ImGui.NewFrame(); window.Frame(scale); End(); }
    }

    public void Dispose() { ui.Dispose(); ImGui.DestroyContext(); }
}

// Dalamud's part for one window: WindowHost.DrawInternal and ApplyConditionals, version 15.0.5.0.
sealed class Driven(Window value) {
    private bool lastOpen;
    internal Window Value => value;
    internal Vector2 Pos, Size;
    internal int Drawn;
    internal bool Collapse, Expand;
    internal Vector2 Center => Pos + Size / 2;
    internal Vector2? MoveTo, ResizeTo;
    internal void Open() => value.IsOpen = true;
    internal void Close() => value.IsOpen = false;

    internal void Frame(float scale) {
        if (!value.IsOpen) {
            if (lastOpen) { lastOpen = false; value.OnClose(); }
            return;
        }
        if (!lastOpen) { lastOpen = true; value.OnOpen(); }
        value.PreDraw();
        if (value.Position is { } position) ImGui.SetNextWindowPos(position, value.PositionCondition);
        if (value.Size is { } size) ImGui.SetNextWindowSize(size * scale, value.SizeCondition);
        if (value.SizeConstraints is { } limits) ImGui.SetNextWindowSizeConstraints(limits.MinimumSize * scale, limits.MaximumSize);
        bool open = true;
        if (Expand) { ImGui.SetNextWindowCollapsed(false); Expand = false; }
        if (ImGui.Begin(value.WindowName, ref open, value.Flags)) { Drawn++; value.Draw(); }
        // The player's collapse, drag and resize.
        if (Collapse) { ImGui.SetWindowCollapsed(true); Collapse = false; }
        if (MoveTo is { } to) { ImGui.SetWindowPos(to); MoveTo = null; }
        if (ResizeTo is { } resized) { ImGui.SetWindowSize(resized); ResizeTo = null; }
        Pos = ImGui.GetWindowPos(); Size = ImGui.GetWindowSize();
        ImGui.End();
        value.PostDraw();
    }
}
