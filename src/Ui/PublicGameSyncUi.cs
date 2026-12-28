using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace GillionsGameSync;

// 0.0.127 (design v9.1 section 3): the pages of the one Gillions window.
internal enum GillionsPage { Status, Hunts, Settings, Support }

// The standard Dalamud WindowSystem owns placement, sizing and close handling.
// No custom persistence, UI framework, focus requests or network work in Draw.
// 0.0.127 (design v9.1 sections 2 and 3): one Gillions window with a page nav replaces Main and Settings (the Main ID is
// kept, so saved sizes carry over); the Hunt overlay is titled "Hunts · {zone}" (same ID) and has one title-bar button,
// Lock. Its height fits its rows (owner ruling B, 12-07): the overlay's draw sets it each frame, the width stays the
// player's.
internal sealed class PublicGameSyncUi : IDisposable {
    private readonly WindowSystem windows = new("GillionsGameSync");
    private readonly Surface main, pairing, hunts;
    private readonly HuntProgressState progress;
    private readonly Func<bool> locked;
    private readonly Action closeHunts;
    private readonly Action<GillionsPage> pageChosen;
    private readonly Action mainFitted;
    private readonly string huntsId;
    private readonly HuntProgressWindowGate huntWindow = new();
    private bool fitMainOnce;
    internal bool Visible => main.IsOpen || pairing.IsOpen;
    internal GillionsPage Page { get; private set; }
    internal PublicGameSyncUi(Action drawMain, Action drawPairing, Action drawHunts,
        HuntProgressState progress, Func<bool> locked, Action toggleLock, Action closeHunts, Action<GillionsPage> pageChosen,
        Action mainFitted, GillionsPage page, bool fitMainOnce, bool firstRun, bool testing) {
        this.progress=progress; this.locked=locked; this.closeHunts=closeHunts; this.pageChosen=pageChosen; this.mainFitted=mainFitted;
        Page=page; this.fitMainOnce=fitMainOnce;
        string badge=testing ? " [TESTING]" : "";
        string idSuffix=testing ? "Test" : "";
        huntsId="###GillionsHuntProgress"+idSuffix;
        main=new("Gillions Game Sync"+badge+"###GillionsGameSync"+idSuffix,drawMain,new(600,460),new(520,340),OpensAt.CenterFirstTime);
        pairing=new("Welcome to Gillions"+badge+"###GillionsPairing"+idSuffix,drawPairing,new(460,520),new(400,300),OpensAt.CenterFirstTime);
        // Minimum: the title bar and one row (17 px font: 24 + 23 + padding).
        hunts=new("Hunts"+huntsId,drawHunts,new(300,180),new(220,60));
        // Keep the player's chosen width through content changes and reopenings.
        // FirstUseEver and the unchanged ID let Dalamud/ImGui own persistence.
        hunts.Flags |= ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNavFocus | ImGuiWindowFlags.NoNavInputs;
        hunts.RespectCloseHotkey=false; hunts.DisableWindowSounds=true; hunts.DisableFadeInFadeOut=true;
        hunts.TitleBarButtons.Add(new TitleBarButton {
            Icon=FontAwesomeIcon.LockOpen, IconOffset=new Vector2(2,1), Priority=0,
            Click=_ => toggleLock(),
            ShowTooltip=() => ImGui.SetTooltip(locked() ? "Unlock position" : "Lock position"),
        });
        foreach(var window in new[]{main,pairing,hunts}) windows.AddWindow(window);
        pairing.IsOpen=firstRun;
    }
    // "Open" and /gillionssync open the last page used; the Dalamud cog opens Settings.
    internal void ShowMain()=>main.IsOpen=true;
    internal void ShowPage(GillionsPage page) { main.IsOpen=true; ChoosePage(page); }
    internal void ChoosePage(GillionsPage page) { if(page==Page) return; Page=page; pageChosen(page); }
    internal void ShowPairing()=>pairing.IsOpen=true;
    // Finishing pairing opens the Gillions window on Status, never a second Gillions window.
    internal void FinishPairing() { pairing.IsOpen=false; ShowPage(GillionsPage.Status); }
    internal void Draw() {
        hunts.Flags = locked() ? hunts.Flags | ImGuiWindowFlags.NoMove : hunts.Flags & ~ImGuiWindowFlags.NoMove;
        hunts.TitleBarButtons[0].Icon = locked() ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen;
        string area=progress.Display.Area;
        hunts.WindowName=(area.Length>0 ? "Hunts · "+area : "Hunts")+huntsId;
        bool requestedOpen=huntWindow.Prepare(progress.Visible,progress.InteractionRevision);
        hunts.IsOpen=requestedOpen;
        // The first open after the update shows the new layout at 600×460 once; then the player's size wins.
        bool fit=fitMainOnce && main.IsOpen;
        if(fit) main.SizeCondition=ImGuiCond.Always;
        windows.Draw();
        if(fit) { main.SizeCondition=ImGuiCond.FirstUseEver; fitMainOnce=false; mainFitted(); }
        if(huntWindow.Observe(requestedOpen,hunts.IsOpen,progress.InteractionRevision)) closeHunts();
    }
    // #1666: the update window, added after construction so the constructor stays as the tests build it. It opens by
    // itself once after an update and from Support's "What's new"; same ID per channel, so Dalamud keeps its size.
    private Surface? notes;
    internal void AddUpdateNotes(Action drawNotes, bool testing) {
        if(notes is not null) return;
        notes=new("What's new in Gillions Game Sync"+(testing ? " [TESTING]" : "")+"###GillionsUpdateNotes"+(testing ? "Test" : ""),
            drawNotes,new(560,620),new(440,400),OpensAt.CenterEveryTime);
        windows.AddWindow(notes);
    }
    internal void ShowUpdateNotes() { if(notes is not null) notes.IsOpen=true; }
    internal void CloseUpdateNotes() { if(notes is not null) notes.IsOpen=false; }
    public void Dispose()=>windows.RemoveAllWindows();
    // Where a window opens. LastPlace: where the player left it (Dalamud's own behavior).
    private enum OpensAt { LastPlace, CenterFirstTime, CenterEveryTime }
    private sealed class Surface : Window {
        private readonly Action draw;
        private readonly OpensAt opensAt;
        private bool placing, placed;
        internal Surface(string name,Action draw,Vector2 size,Vector2 minimum,OpensAt opensAt=OpensAt.LastPlace) : base(name) {
            this.draw=draw; this.opensAt=opensAt;
            // Constraints also repair a previously saved pathological width.
            // Standard scrolling keeps actions reachable in a shortened window;
            // FirstUseEver never fights the player's later size or placement.
            Size=size; SizeCondition=ImGuiCond.FirstUseEver;
            SizeConstraints=new WindowSizeConstraints {
                MinimumSize=minimum, MaximumSize=new Vector2(float.MaxValue,float.MaxValue)
            };
            AllowPinning=false; AllowClickthrough=false;
        }
        // Dalamud calls OnOpen once per opening, right before PreDraw. ImGuiCond.Appearing would also fire when the game's
        // interface comes back after a cutscene, and would take a window the player has moved back to the center.
        public override void OnOpen()=>placing=opensAt!=OpensAt.LastPlace;
        // The center of the game's main screen, which starts at Pos and not at 0,0 on a second monitor. The pivot centers the
        // size the window really gets: scaled, and the player's own when one is saved. FirstUseEver leaves a saved place alone.
        public override void PreDraw() {
            if(!placing) return;
            placing=false; placed=true;
            var screen=ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(screen.Pos+screen.Size/2,
                opensAt==OpensAt.CenterEveryTime ? ImGuiCond.Always : ImGuiCond.FirstUseEver,new Vector2(0.5f,0.5f));
        }
        public override void Draw() {
            if(placed) {
                placed=false;
                // A window larger than the screen keeps its title bar in view. Only one that stands in the center: a saved
                // place, or one the player chose while the window was collapsed, stays, on another monitor as well.
                var screen=ImGui.GetMainViewport(); var place=ImGui.GetWindowPos();
                var fromCenter=Vector2.Abs(place+ImGui.GetWindowSize()/2-screen.Pos-screen.Size/2);
                var visible=Vector2.Max(place,screen.Pos);
                if(visible!=place && fromCenter.X<=1 && fromCenter.Y<=1) ImGui.SetWindowPos(visible);
            }
            draw();
        }
    }
}
