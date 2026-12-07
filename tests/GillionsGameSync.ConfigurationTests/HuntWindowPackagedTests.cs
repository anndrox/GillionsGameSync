using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

// Exact assembly/window properties only; no Draw, game, network or OS input.
internal static class HuntWindowPackagedTests {
    internal static void Run(Assembly assembly, bool testing) {
        const BindingFlags nonpublic=BindingFlags.NonPublic|BindingFlags.Instance;
        var type=assembly.GetType("GillionsGameSync.PublicGameSyncUi",true)!;
        var state=Activator.CreateInstance(assembly.GetType("GillionsGameSync.HuntProgressState",true)!,true)!;
        Action noop=()=>{};
        // 0.0.127 (design v9.1 section 3): one Gillions window with a page nav; no separate Settings window.
        var pageType=assembly.GetType("GillionsGameSync.GillionsPage",true)!;
        using var ui=(IDisposable)Activator.CreateInstance(type,nonpublic,null,
            [noop,noop,noop,state,(Func<bool>)(()=>false),noop,noop,
             Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(pageType),typeof(HuntWindowPackagedTests).GetMethod(nameof(IgnorePage),BindingFlags.NonPublic|BindingFlags.Static)!.MakeGenericMethod(pageType)),
             noop,Enum.ToObject(pageType,0),false,false,testing],null)!;
        var hunts=(Window)type.GetField("hunts",nonpublic)!.GetValue(ui)!;
        int checks=0;
        void Check(bool value,string message) { checks++; if(!value) throw new InvalidOperationException(message); }
        Check((hunts.Flags&(ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoResize|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoScrollbar))==0,
            "Hunt Progress must be resizable, scrollable and use normal saved geometry.");
        Check(hunts.Size==new Vector2(300,180)&&hunts.SizeCondition==ImGuiCond.FirstUseEver,
            "Hunt initial dimensions must apply only on first use, never on every open/frame.");
        Check(hunts.SizeConstraints is { } bounds&&bounds.MinimumSize==new Vector2(220,60)
            &&bounds.MaximumSize==new Vector2(float.MaxValue,float.MaxValue),
            "Hunt Progress requires a readable scaled minimum without a fixed maximum.");
        var passive=ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoNavFocus|ImGuiWindowFlags.NoNavInputs;
        Check((hunts.Flags&passive)==passive&&!hunts.RespectCloseHotkey&&hunts.DisableWindowSounds&&hunts.DisableFadeInFadeOut,
            "Manual resize must preserve passive overlay/focus/sound boundaries.");
        Check(hunts.WindowName=="Hunts###GillionsHuntProgress"+(testing?"Test":""), "Hunt geometry must be channel-separated, with Public identity unchanged.");
        foreach(var (name,size,minimum,id,saved) in new[]{
            ("main",new Vector2(600,460),new Vector2(520,340),"Gillions Game Sync","GillionsGameSync"),
            ("pairing",new Vector2(460,520),new Vector2(400,300),"Welcome to Gillions","GillionsPairing")}) {
            var window=(Window)type.GetField(name,nonpublic)!.GetValue(ui)!;
            Check((window.Flags&(ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoResize|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoScrollbar))==0,
                name+" must respect player resizing, saved geometry and standard scrolling.");
            Check(window.Size==size&&window.SizeCondition==ImGuiCond.FirstUseEver,name+" default must not fight later resizing/reopen.");
            Check(window.SizeConstraints is { } limits&&limits.MinimumSize==minimum&&limits.MaximumSize==new Vector2(float.MaxValue,float.MaxValue),
                name+" must repair previously saved narrow widths using standard constraints.");
            Check(window.WindowName==id+(testing?" [TESTING]":"")+"###"+saved+(testing?"Test":""),name+" must isolate saved geometry without changing Public identity.");
        }
        Check(type.GetField("settings",nonpublic) is null,"0.0.127: Settings is a page of the one Gillions window, not a second window.");
        Console.WriteLine($"Exact packaged windows: {checks} geometry/persistence/passive/manual-sizing checks PASS; no live UI or game invocation.");
    }
    private static void IgnorePage<T>(T page) { }
}
