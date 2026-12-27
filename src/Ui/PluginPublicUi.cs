using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Plugin.Services;
using Dalamud.Utility;

namespace GillionsGameSync;

// 0.0.127 (design v9.1, handoffs/plugin-ui/DESIGN-20261206.md): one Gillions window with a page nav (Hunts, Status,
// Settings, Support), a one-row page header with status pills, and one row style everywhere. The player's Dalamud style
// is kept; Gillions pushes only accents, inside its own windows. Icons are drawn with the draw list (no icon font).
public sealed partial class Plugin {
    private readonly PublicGameSyncUi publicUi;
    private readonly ITextureProvider textureProvider;
    private readonly HuntProgressState huntProgress = new();
    // The pill text: a second font handle at 0.8× (never below 10 px); the normal font while it is not available.
    private IFontHandle? pillFont;
    private DateTime nextPublicUiUtc;
    private bool pairingRepair;
    private string publicConnectionFailure = "";
    private bool supportCopyAcknowledged;
    private void ObserveConnectionFailure(Exception error) {
        var observed = error is GillionsSyncRejectedException r ? r.Code switch {
            "DEVICE_INVALID" or "DEVICE_REVOKED" or "TOKEN_INVALID" => "DEVICE_INVALID",
            "UNSUPPORTED_CLIENT" or "VERSION_UNSUPPORTED" or "CLIENT_VERSION_UNSUPPORTED" => "VERSION_UNSUPPORTED",
            "ACCOUNT_DISABLED" or "TRIAL_EXPIRED" or SiteRefusalPolicy.CharacterNotLinked or SiteRefusalPolicy.ProductMismatch
                or SiteRefusalPolicy.CharacterMismatch => r.Code,
            _ => SiteRefusalPolicy.Rejected
        } : "UNAVAILABLE";
        // An unlinked character can't be fixed by pairing again, so for the same
        // character "not linked" wins over the presence check's "paired to another".
        if (observed == SiteRefusalPolicy.CharacterMismatch && publicConnectionFailure == SiteRefusalPolicy.CharacterNotLinked) return;
        publicConnectionFailure = observed;
        if (observed is SiteRefusalPolicy.CharacterNotLinked or SiteRefusalPolicy.CharacterMismatch) NotifyCharacter(observed);
    }
    // Character refusals belong to the character that caused them.
    private void ClearCharacterFailure() {
        if (publicConnectionFailure is SiteRefusalPolicy.CharacterNotLinked or SiteRefusalPolicy.CharacterMismatch) publicConnectionFailure = "";
    }
    // A sync proves reachability and the character link, but not the device's
    // paired character or product, which only presence checks; and the reverse.
    private void ClearConnectionFailure(bool presence) {
        if (presence ? publicConnectionFailure != SiteRefusalPolicy.CharacterNotLinked
            : publicConnectionFailure is not (SiteRefusalPolicy.CharacterMismatch or SiteRefusalPolicy.ProductMismatch)) publicConnectionFailure = "";
    }
    private readonly HashSet<string> characterNoticesShown = new(StringComparer.Ordinal);
    // Once per character and cause per session: the status row alone is easy to miss. 0.0.127 (design section 6.3): one
    // sentence that leads with the fix.
    private void NotifyCharacter(string cause) {
        if (!characterNoticesShown.Add(activeRetainerCharacterContentId + ":" + cause)) return;
        // Name the character (local chat only) so the player knows which one to link.
        var named = activeOwnedState is { CharacterName.Length: > 0 } c ? $"{c.CharacterName} ({c.CharacterWorld})" : "This character";
        chatGui.Print(cause == SiteRefusalPolicy.CharacterMismatch
            ? $"{named} isn't the character this device was paired with: pair again while playing it."
            : IsTesting ? $"{named} isn't linked to your Gillions TEST account: link it on Gillions → Preferences."
                : $"{named} isn't linked to your Gillions account: link it on Gillions → Preferences.", "Gillions");
    }
    private volatile PublicHealth publicHealth = new("Not connected","Character unavailable","Waiting for supported context",
        "Waiting for supported context","Waiting for supported context","Waiting for supported context",null,"Public","","unavailable");
#if GILLIONS_TEST_BUILD
    private const bool IsTesting=true;
#else
    private const bool IsTesting=false;
#endif
    private string UiOrigin => NativeProduct.RequestOrigin(configuration.ActiveSession?.Origin)
        ? configuration.ActiveSession!.Origin : GillionsEndpoints.DefaultServerUrl;
    private string PrivacyUrl => (SyncOrigin.TryNormalize(UiOrigin,out var current) ? current : GillionsEndpoints.DefaultServerUrl)+"/gillions-sync";
    private string ActionFeedback(bool pairing=false) => pairing && pairingFailureMessage.Length > 0
        ? pairingFailureMessage : PublicConnectionPresentation.ActionMessage(uiState.Message,pairing);
    private void DrawActionFeedback(bool pairing=false) {
        string message=ActionFeedback(pairing);
        if(message.Length>0) Label(message);
    }
    private void ShowPairingDestinationNotice() {
        if (!clientState.IsLoggedIn || string.IsNullOrEmpty(configuration.PairingDestinationNotice)) return;
        chatGui.Print($"Pairing destination changed from {configuration.PairingDestinationNotice} to {PublicUrlConfiguration.StableDestination}.", "Gillions");
        configuration.PairingDestinationNotice = "";
        RequestConfigurationSave();
    }
    private void PublishPublicHealth(DateTime now) {
        string code=publicConnectionFailure.Length>0 ? publicConnectionFailure : configuration.SyncBlockedCode;
        string state=PublicHealth.ConnectionState(HasPairedSession,false,code);
        // A refusal keeps its own state; otherwise the row reports the last presence Gillions accepted.
        string connection=disconnectAttempt is not null ? "Disconnecting" : pairingInFlight ? "Connecting"
            : HasPairedSession && SitePermissionOrigin && (code=="UNAVAILABLE" || state=="Connected")
                ? PublicHealth.Contact(activeOwnedState is not null && clientState.IsLoggedIn, lastPresenceSuccessUtc, now, SitePresenceInterval, code=="UNAVAILABLE")
            : code=="UNAVAILABLE" ? "Gillions unavailable" : state;
        string character=activeOwnedState is { } c ? $"{c.CharacterName} · {c.CharacterWorld}" : "Character unavailable";
        string waiting=HasPairedSession ? "Waiting for supported context" : "Gillions unavailable";
        string game=dataManager.GameData.Repositories.TryGetValue("ffxiv",out var repo) ? repo.Version : "unavailable";
        string hunts=waiting, partyFinder=waiting, fates=waiting, market=waiting;
        if (HasPairedSession) hunts=PublicHealth.HuntState(NativeCompatibility.SupportsRuntime(NativeFamily.Hunt, game),
            huntLocal.Reading, huntLocal.Progress.ExpiresAt>Environment.TickCount64 && huntLocal.Progress.Availability.Length==0);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (HasPairedSession) {
            long clock=Environment.TickCount64;
            bool loggedIn=activeOwnedState is not null && clientState.IsLoggedIn;
            bool fresh=SitePermissionOrigin && permissionAuthority.Fresh(clock);
            string Decision(string key) { var id=permissionAuthority.Identity(key,clock); return id.StartsWith("explicit:",StringComparison.Ordinal) ? "explicit" : id; }
            fates=PublicHealth.FateState(FatePolicy.Compatible(fateLocal.ObservedSource),fateSender.Binding.Length>0,fateSender.Grant?.Reason,
                fateSender.Grant?.Admission.Granted,fateSender.Grant?.PolicyEnabled,fateSender.Authorized(now,clock),fateLocal.ContextReady);
            market=PublicHealth.ContributionState(SitePermissionOrigin,loggedIn,fresh,Decision("marketContribution"),
                permissionAuthority.Allows("marketContribution",configuration.ContributeObservedMarketData,clock),
                marketAcceptedGeneration.Length>0 && marketAcceptedGeneration==configuration.ActiveSession?.Generation,
                // A refusal of this pairing is kept in the configuration.
                configuration.GillionsMarketBlockedGeneration.Length>0 && configuration.GillionsMarketBlockedGeneration==ContributionAuthority("marketContribution"),
                marketContributor.EndpointStopped);
            var contributor=partyFinderContributor as GillionsPartyFinderContributor;
            partyFinder=PublicHealth.ContributionState(SitePermissionOrigin,loggedIn,fresh,Decision("partyFinderContribution"),
                permissionAuthority.Allows("partyFinderContribution",configuration.EnableGillionsPartyFinderContributions,clock),
                true,contributor?.Stopped==true,contributor?.EndpointStopped==true);
        }
#else
        if (HasPairedSession) partyFinder=configuration.EnablePartyFinderContributions ? "Ready" : "Off";
#endif
        publicHealth=new(connection,character,hunts,partyFinder,fates,market,
            activeOwnedState?.LastSyncUtc,IsTesting ? "Testing" : "Public",PluginVersion,game,SectionStatusLines(now));
    }
    private static void Label(string text)=>ImGui.TextWrapped(text);

    // ---- Tokens (design section 1). Sizes are for the 17 px font and scale with it.
    private static readonly Vector4 UiGreen = new(.55f,.86f,.67f,1);
    private static readonly Vector4 UiAmber = new(.95f,.77f,.45f,1);
    private static readonly Vector4 UiRed = new(1,.64f,.65f,1);
    private static readonly Vector4 UiGold = new(.92f,.78f,.48f,1);
    private static readonly Vector4 UiGoldLine = new(.68f,.52f,.24f,1);
    private static readonly Vector4 UiTeal = new(.54f,.86f,.87f,1);
    private static readonly Vector4 UiNavy = new(.055f,.10f,.16f,1);
    private static float UiScale => ImGui.GetFontSize()/17f;
    private static uint Colour(Vector4 colour, float alpha=1) => ImGui.GetColorU32(new Vector4(colour.X,colour.Y,colour.Z,colour.W*alpha));
    private static uint DimColour => ImGui.GetColorU32(ImGuiCol.TextDisabled);
    private static Vector4 LevelColour(int level) => level switch { 0 => UiGreen, 1 => UiAmber, 2 => UiRed, _ => ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled] };
    // Teal hover (28 %, held 38 %) and teal checkmarks, inside Gillions windows only.
    private static void PushAccents() {
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered,new Vector4(UiTeal.X,UiTeal.Y,UiTeal.Z,.28f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive,new Vector4(UiTeal.X,UiTeal.Y,UiTeal.Z,.38f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark,UiTeal);
    }
    private static void PopAccents() => ImGui.PopStyleColor(3);

    // ---- Icons, drawn bare with the draw list.
    private static void IconFlag(ImDrawListPtr ink, Vector2 min, float size, uint colour) {
        var start=min+new Vector2(size*.22f,size*.12f);
        ink.AddLine(start,start+new Vector2(0,size*.78f),colour,Math.Max(1,size*.09f));
        ink.AddTriangleFilled(start,start+new Vector2(size*.66f,size*.2f),start+new Vector2(0,size*.42f),colour);
    }
    private static void IconCross(ImDrawListPtr ink, Vector2 centre, float radius, uint colour) {
        float t=Math.Max(1,radius*.28f);
        ink.AddLine(centre-new Vector2(radius,radius),centre+new Vector2(radius,radius),colour,t);
        ink.AddLine(centre+new Vector2(-radius,radius),centre+new Vector2(radius,-radius),colour,t);
    }
    private static void IconChevron(ImDrawListPtr ink, Vector2 centre, float radius, bool open, uint colour) {
        float t=Math.Max(1,radius*.3f);
        if(open) { ink.AddLine(centre+new Vector2(-radius,-radius*.45f),centre+new Vector2(0,radius*.55f),colour,t); ink.AddLine(centre+new Vector2(0,radius*.55f),centre+new Vector2(radius,-radius*.45f),colour,t); }
        else { ink.AddLine(centre+new Vector2(-radius*.45f,-radius),centre+new Vector2(radius*.55f,0),colour,t); ink.AddLine(centre+new Vector2(radius*.55f,0),centre+new Vector2(-radius*.45f,radius),colour,t); }
    }
    private static void IconDiamond(ImDrawListPtr ink, Vector2 centre, float radius, uint colour) =>
        ink.AddQuadFilled(centre-new Vector2(radius,0),centre-new Vector2(0,radius),centre+new Vector2(radius,0),centre+new Vector2(0,radius),colour);
    private static void IconCheck(ImDrawListPtr ink, Vector2 centre, float radius, uint colour) {
        float t=Math.Max(1,radius*.3f);
        ink.AddLine(centre+new Vector2(-radius,0),centre+new Vector2(-radius*.25f,radius*.7f),colour,t);
        ink.AddLine(centre+new Vector2(-radius*.25f,radius*.7f),centre+new Vector2(radius,-radius*.7f),colour,t);
    }
    private static void IconWarning(ImDrawListPtr ink, Vector2 centre, float radius, uint colour) {
        ink.AddTriangle(centre+new Vector2(0,-radius),centre+new Vector2(radius,radius*.8f),centre+new Vector2(-radius,radius*.8f),colour,Math.Max(1,radius*.2f));
        ink.AddLine(centre+new Vector2(0,-radius*.35f),centre+new Vector2(0,radius*.2f),colour,Math.Max(1,radius*.2f));
        ink.AddCircleFilled(centre+new Vector2(0,radius*.5f),Math.Max(.8f,radius*.12f),colour);
    }
    private static void IconMarker(ImDrawListPtr ink, Vector2 centre, float radius, uint colour) {
        ink.AddCircle(centre-new Vector2(0,radius*.35f),radius*.55f,colour,12,Math.Max(1,radius*.22f));
        ink.AddTriangleFilled(centre+new Vector2(-radius*.45f,0),centre+new Vector2(radius*.45f,0),centre+new Vector2(0,radius),colour);
    }
    private static void IconSync(ImDrawListPtr ink, Vector2 centre, float radius, uint colour) {
        ink.PathArcTo(centre,radius,-MathF.PI*.15f,MathF.PI*1.45f,12);
        ink.PathStroke(colour,ImDrawFlags.None,Math.Max(1,radius*.25f));
        var tip=centre+new Vector2(MathF.Cos(-MathF.PI*.15f),MathF.Sin(-MathF.PI*.15f))*radius;
        ink.AddTriangleFilled(tip+new Vector2(-radius*.5f,-radius*.1f),tip+new Vector2(radius*.45f,-radius*.2f),tip+new Vector2(0,radius*.55f),colour);
    }
    private static void IconExternal(ImDrawListPtr ink, Vector2 centre, float radius, uint colour) {
        float t=Math.Max(1,radius*.25f);
        ink.AddLine(centre+new Vector2(-radius,radius),centre+new Vector2(radius,-radius),colour,t);
        ink.AddLine(centre+new Vector2(-radius*.1f,-radius),centre+new Vector2(radius,-radius),colour,t);
        ink.AddLine(centre+new Vector2(radius,-radius),centre+new Vector2(radius,radius*.1f),colour,t);
    }
    private static void IconPage(ImDrawListPtr ink, GillionsPage page, Vector2 centre, float radius, uint colour) {
        float t=Math.Max(1,radius*.2f);
        switch(page) {
            case GillionsPage.Hunts:
                ink.AddCircle(centre,radius*.7f,colour,16,t);
                ink.AddLine(centre-new Vector2(radius,0),centre-new Vector2(radius*.35f,0),colour,t); ink.AddLine(centre+new Vector2(radius*.35f,0),centre+new Vector2(radius,0),colour,t);
                ink.AddLine(centre-new Vector2(0,radius),centre-new Vector2(0,radius*.35f),colour,t); ink.AddLine(centre+new Vector2(0,radius*.35f),centre+new Vector2(0,radius),colour,t);
                break;
            case GillionsPage.Status:
                ink.AddLine(centre+new Vector2(-radius,0),centre+new Vector2(-radius*.45f,0),colour,t);
                ink.AddLine(centre+new Vector2(-radius*.45f,0),centre+new Vector2(-radius*.15f,-radius*.8f),colour,t);
                ink.AddLine(centre+new Vector2(-radius*.15f,-radius*.8f),centre+new Vector2(radius*.2f,radius*.8f),colour,t);
                ink.AddLine(centre+new Vector2(radius*.2f,radius*.8f),centre+new Vector2(radius*.5f,0),colour,t);
                ink.AddLine(centre+new Vector2(radius*.5f,0),centre+new Vector2(radius,0),colour,t);
                break;
            case GillionsPage.Settings:
                ink.AddCircle(centre,radius*.45f,colour,12,t);
                for(int i=0;i<8;i++) { float a=i*MathF.PI/4; var d=new Vector2(MathF.Cos(a),MathF.Sin(a)); ink.AddLine(centre+d*radius*.6f,centre+d*radius,colour,t*1.4f); }
                break;
            default:
                ink.AddCircle(centre,radius,colour,16,t);
                ink.AddLine(centre+new Vector2(0,-radius*.1f),centre+new Vector2(0,radius*.55f),colour,t*1.2f);
                ink.AddCircleFilled(centre+new Vector2(0,-radius*.45f),Math.Max(.8f,radius*.14f),colour);
                break;
        }
    }
    // A long name is cut with "…"; the full name is in the tooltip.
    private static string Fit(string text, float width) {
        if(width<=0) return "";
        if(ImGui.CalcTextSize(text).X<=width) return text;
        for(int length=text.Length-1;length>0;length--) {
            string cut=text[..length].TrimEnd()+"…";
            if(ImGui.CalcTextSize(cut).X<=width) return cut;
        }
        return "…";
    }
    private static string Ago(DateTime utc) {
        var age=DateTime.UtcNow-utc;
        if(age.TotalMinutes<1) return "just now";
        if(age.TotalHours<1) return $"{(int)age.TotalMinutes} min ago";
        if(age.TotalDays<1) return $"{(int)age.TotalHours} h ago";
        return $"{(int)age.TotalDays} d ago";
    }
    // A text button that reads as a link: dim, teal on hover; external links add the ↗ arrow.
    private static bool DimLink(string label, bool external=false) {
        float s=UiScale;
        var size=ImGui.CalcTextSize(label)+new Vector2(external ? 12*s : 0,0);
        var min=ImGui.GetCursorScreenPos();
        bool clicked=ImGui.InvisibleButton(label,size);
        bool hovered=ImGui.IsItemHovered();
        var ink=ImGui.GetWindowDrawList();
        uint colour=hovered ? Colour(UiTeal) : DimColour;
        ink.AddText(min,colour,label);
        if(external) IconExternal(ink,min+new Vector2(size.X-4*s,size.Y/2),3*s,colour);
        if(hovered) { ImGui.SetMouseCursor(ImGuiMouseCursor.Hand); ink.AddLine(min+new Vector2(0,size.Y),min+size,colour,1); }
        return clicked;
    }
    // A framed button that opens a website page; the ↗ arrow is drawn in its right padding.
    private static void ExternalButton(string label, string url) {
        float s=UiScale;
        if(ImGui.Button(label+"    ##"+label)) Util.OpenLink(url);
        var max=ImGui.GetItemRectMax(); var min=ImGui.GetItemRectMin();
        IconExternal(ImGui.GetWindowDrawList(),new Vector2(max.X-ImGui.GetStyle().FramePadding.X-5*s,(min.Y+max.Y)/2),3.5f*s,ImGui.GetColorU32(ImGuiCol.Text));
    }
    private static void Link(string label,string url) { if(ImGui.Button(label)) Util.OpenLink(url); }
    private static void DimLine(string text) { ImGui.PushStyleColor(ImGuiCol.Text,ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]); Label(text); ImGui.PopStyleColor(); }
    private static void Tooltip(string text) { ImGui.BeginTooltip(); ImGui.PushTextWrapPos(ImGui.GetFontSize()*24); ImGui.TextUnformatted(text); ImGui.PopTextWrapPos(); ImGui.EndTooltip(); }
    private static void BeginPolishedSpacing(float itemGap = 7) {
        var style = ImGui.GetStyle();
        var scale = UiScale;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(style.ItemSpacing.X, itemGap * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(6, 4) * scale);
    }
    private static void EndPolishedSpacing() => ImGui.PopStyleVar(2);

    // ---- Section headers: one slim row, the title in gold, a dim summary, and a chevron when it can collapse. The open
    // state is kept for the session.
    private readonly Dictionary<string,bool> sectionOpen = new(StringComparer.Ordinal);
    private bool Section(string title, string summary="", bool collapsible=false, bool openByDefault=true, string? tooltip=null) {
        float s=UiScale;
        ImGui.Dummy(new Vector2(0,4*s));
        bool open=!collapsible || sectionOpen.GetValueOrDefault(title,openByDefault);
        var min=ImGui.GetCursorScreenPos();
        float width=ImGui.GetContentRegionAvail().X, height=ImGui.GetFrameHeight();
        bool clicked=ImGui.InvisibleButton("##section "+title,new Vector2(Math.Max(1,width),height));
        bool hovered=ImGui.IsItemHovered();
        var ink=ImGui.GetWindowDrawList();
        float textY=min.Y+(height-ImGui.GetTextLineHeight())/2;
        // A collapsible section is a full-width band with its chevron at the right edge (the mockups' section rows).
        float inset=collapsible ? 6*s : 0;
        if(collapsible) {
            var band=ImGui.GetStyle().Colors[(int)(hovered ? ImGuiCol.HeaderHovered : ImGuiCol.FrameBg)];
            ink.AddRectFilled(min,min+new Vector2(width,height),ImGui.GetColorU32(band with { W=band.W*(hovered ? .6f : .45f) }),3*s);
        }
        ink.AddText(new Vector2(min.X+inset,textY),Colour(UiGold),title);
        float x=min.X+inset+ImGui.CalcTextSize(title).X+8*s;
        if(summary.Length>0) { string cut=Fit(summary,width-(x-min.X)-22*s); ink.AddText(new Vector2(x,textY),DimColour,cut); }
        if(collapsible) {
            IconChevron(ink,new Vector2(min.X+width-10*s,min.Y+height/2),3.5f*s,open,hovered ? Colour(UiTeal) : DimColour);
            if(hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if(clicked) { open=!open; sectionOpen[title]=open; }
        }
        if(hovered && tooltip is { Length: > 0 }) Tooltip(tooltip);
        return open;
    }

    // ---- Status words (design section 3 table). Level: 0 green, 1 amber, 2 red, 3 grey.
    internal static (string Word, int Level) ConnectionWord(string state) => state switch {
        "Connected" => ("Connected",0),
        "Connecting" or "Waiting for supported context" => ("Connecting",1),
        PublicHealth.PausedLoggedOut => ("Logged out",1),
        "Not connected" => ("Not connected",1),
        "Disconnecting" => ("Disconnecting",2),
        "Gillions unavailable" or "Temporarily unavailable" => ("Retrying",2),
        _ when PublicHealth.IsNotInTouch(state) => ("Retrying",2),
        PublicHealth.CharacterNotLinked => ("Not linked",2),
        PublicHealth.OtherCharacter => ("Other character",2),
        "Authorization expired or revoked" or PublicHealth.ReconnectRequired => ("Reconnect",2),
        PublicHealth.Refused => ("Refused",2),
        "Account unavailable" => ("Account",2),
        "Update required" => ("Update needed",2),
        _ => (state,2),
    };
    // While pill 1 shows one of these states, every feature shows this word (a display override); null: its own word.
    internal static (string Word, int Level)? FeatureOverride(string state) => ConnectionWord(state).Word switch {
        "Connected" => null,
        "Connecting" or "Logged out" or "Disconnecting" or "Not linked" or "Other character" => ("Waiting",3),
        "Update needed" => ("Update needed",2),
        _ => ("Unavailable",3),
    };
    internal static (string Word, int Level) FeatureWord(string status) => status switch {
        "Ready" => ("Ready",0),
        "Off" => ("Off",3),
        "Off on Gillions" => ("Off on Gillions",3),
        "Not available on Gillions" => ("Not on Gillions",3),
        PublicHealth.StoppedUntilReload => ("Stopped",2),
        "Waiting for supported context" => ("Waiting",3),
        "Update required" => ("Update needed",2),
        PublicHealth.UnsupportedGame => (PublicHealth.UnsupportedGame,1),
        DutyPauseStatus => ("Paused in duty",3),
        _ => ("Unavailable",3),
    };
    private static void Dot(ImDrawListPtr ink, Vector2 centre, int level, float s) => ink.AddCircleFilled(centre,4*s,ImGui.GetColorU32(LevelColour(level)));

    // ---- The one Gillions window.
    private void DrawMainPublic() {
        PushAccents();
        BeginPolishedSpacing(4);
        try { DrawMainContent(); }
        finally { EndPolishedSpacing(); PopAccents(); }
    }

    private void DrawMainContent() {
        float s=UiScale;
        var page=publicUi.Page;
        ImGui.PushStyleColor(ImGuiCol.ChildBg,UiNavy);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,new Vector2(8,8)*s);
        if(ImGui.BeginChild("##nav",new Vector2(136*s,0),false,ImGuiWindowFlags.NoScrollbar)) DrawNav(page);
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        ImGui.SameLine(0,0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,new Vector2(10,6)*s);
        if(ImGui.BeginChild("##page",Vector2.Zero,false,ImGuiWindowFlags.AlwaysUseWindowPadding)) {
            DrawPageHeader(page);
            switch(page) {
                case GillionsPage.Hunts: DrawHuntsPage(); break;
                case GillionsPage.Settings: DrawSettingsPage(); break;
                case GillionsPage.Support: DrawSupportPage(); break;
                default: DrawStatusPage(); break;
            }
        }
        ImGui.EndChild();
        ImGui.PopStyleVar();
    }

    private static string PageTitle(GillionsPage page) => page switch {
        GillionsPage.Hunts => "Hunts", GillionsPage.Settings => "Settings", GillionsPage.Support => "Support", _ => "Status",
    };

    // Nav (136 px, navy): the coin, "Gillions" and the version, a gold rule, then Hunts, Status, a faint rule, Settings, Support.
    private void DrawNav(GillionsPage active) {
        float s=UiScale;
        var ink=ImGui.GetWindowDrawList();
        var start=ImGui.GetCursorScreenPos();
        float coin=28*s;
        if(textureProvider?.GetFromManifestResource(typeof(Plugin).Assembly,"GillionsGameSync.Branding.png").TryGetWrap(out var icon,out _) == true)
            ImGui.Image(icon.Handle,new Vector2(coin,coin));
        else ImGui.Dummy(new Vector2(coin,coin));
        ink.AddText(start+new Vector2(coin+6*s,0),Colour(UiGold),"Gillions");
        ink.AddText(start+new Vector2(coin+6*s,ImGui.GetTextLineHeight()),DimColour,PluginVersion);
        // The two lines of text are taller than the coin: the rule keeps clear of the version at every scale.
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(coin,Math.Max(coin,2*ImGui.GetTextLineHeight())+3*s));
        var rule=ImGui.GetCursorScreenPos();
        float width=ImGui.GetContentRegionAvail().X;
        ink.AddLine(rule,rule+new Vector2(width,0),Colour(UiGoldLine),Math.Max(1,s));
        ImGui.Dummy(new Vector2(0,4*s));
        NavItem(GillionsPage.Hunts,active);
        NavItem(GillionsPage.Status,active);
        rule=ImGui.GetCursorScreenPos();
        ink.AddLine(rule+new Vector2(0,2*s),rule+new Vector2(width,2*s),ImGui.GetColorU32(ImGuiCol.Separator),1);
        ImGui.Dummy(new Vector2(0,4*s));
        NavItem(GillionsPage.Settings,active);
        NavItem(GillionsPage.Support,active);
    }

    private void NavItem(GillionsPage page, GillionsPage active) {
        float s=UiScale;
        var min=ImGui.GetCursorScreenPos();
        var size=new Vector2(ImGui.GetContentRegionAvail().X,ImGui.GetFrameHeight()+2*s);
        bool clicked=ImGui.InvisibleButton("##nav "+page,size);
        bool hovered=ImGui.IsItemHovered(), on=page==active;
        var ink=ImGui.GetWindowDrawList();
        if(hovered && !on) ink.AddRectFilled(min,min+size,Colour(UiTeal,.28f));
        if(on) ink.AddRectFilled(min,min+new Vector2(2*s,size.Y),Colour(UiGoldLine));
        uint colour=on ? Colour(UiGold) : hovered ? ImGui.GetColorU32(ImGuiCol.Text) : Colour(ImGui.GetStyle().Colors[(int)ImGuiCol.Text],.85f);
        IconPage(ink,page,min+new Vector2(14*s,size.Y/2),5.5f*s,colour);
        ink.AddText(min+new Vector2(26*s,(size.Y-ImGui.GetTextLineHeight())/2),colour,PageTitle(page));
        if(hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if(clicked) publicUi.ChoosePage(page);
    }

    // Page header (one row, every page): the page icon and title, then three status pills on the right. Pills 1 and 3 open
    // Status; pill 2 drops first when the window is narrow (its text moves to pill 1's tooltip). A pill whose colour is
    // worse than its word adds the ⚠, and its tooltip says why.
    private void DrawPageHeader(GillionsPage page) {
        float s=UiScale;
        var h=publicHealth;
        var ink=ImGui.GetWindowDrawList();
        var min=ImGui.GetCursorScreenPos();
        float width=ImGui.GetContentRegionAvail().X, height=ImGui.GetFrameHeight();
        IconPage(ink,page,min+new Vector2(7*s,height/2),6*s,Colour(UiGold));
        ink.AddText(min+new Vector2(18*s,(height-ImGui.GetTextLineHeight())/2),Colour(UiGold),PageTitle(page));
        float titleEnd=18*s+ImGui.CalcTextSize(PageTitle(page)).X+12*s;

        var (word,wordLevel)=ConnectionWord(h.Connection);
        // The dot is the worse of the word's colour and the sync health level (a refused category, an isolation pause,
        // lost contact or a clock ahead), so "Connected" can still show amber or red; then the ⚠ says the colour is worse.
        int health=HasPairedSession ? (int)HealthLevel : 0;
        int pill1Level=Math.Max(wordLevel,health);
        bool pill1Warn=pill1Level>wordLevel;
        string character=h.Character;
        string pill2=character.Contains(" · ",StringComparison.Ordinal)
            ? character.Split(' ')[0]+" · "+character[(character.IndexOf(" · ",StringComparison.Ordinal)+3)..] : character;
        bool behind=behindLine is { Length: > 0 };
        string pill3=h.LastSync is { } last ? Ago(last) : "Not synced";

        float pad=6*s, dot=10*s, warn=12*s, gap=6*s, x;
        bool showPill2;
        (bool Clicked, bool Hovered) pill1, pill2Hit=default, pill3Hit;
        using (pillFont is { Available: true } handle ? handle.Push() : null) {
            float w1=pad+dot+ImGui.CalcTextSize(word).X+(pill1Warn ? warn : 0)+pad;
            float w2=pad+ImGui.CalcTextSize(pill2).X+pad;
            float w3=pad+dot+ImGui.CalcTextSize(pill3).X+(behind ? warn : 0)+pad;
            showPill2=titleEnd+w1+w2+w3+2*gap<=width;
            x=min.X+width-w3;
            pill3Hit=Pill("##pill3",new Vector2(x,min.Y),new Vector2(w3,height),pill3,behind ? 1 : 3,behind,s,icon:true);
            if(showPill2) { x-=gap+w2; pill2Hit=Pill("##pill2",new Vector2(x,min.Y),new Vector2(w2,height),pill2,-1,false,s); }
            x-=gap+w1;
            pill1=Pill("##pill1",new Vector2(x,min.Y),new Vector2(w1,height),word,pill1Level,pill1Warn,s);
        }
        // Tooltips are built only on hover, in the normal font.
        if(pill1.Hovered) {
            string healthTip=HasPairedSession ? HealthTooltip() : "";
            Tooltip((showPill2 ? "" : character+"\n")+h.Connection+(pill1Warn ? "\n\nThe dot is "+(pill1Level==2 ? "red" : "amber")+" because:\n" : "\n\n")
                +(healthTip.Length>0 ? healthTip+"\n" : "")+"Click to open Status.");
        }
        if(pill2Hit.Hovered) Tooltip(character);
        if(pill3Hit.Hovered) Tooltip((h.LastSync is { } at ? $"Last sync: {at.ToLocalTime():g}" : "No successful sync yet.")
            +(behind ? "\n\nBehind: "+behindLine : "")+"\nClick to open Status.");
        if(pill1.Clicked || pill3Hit.Clicked) publicUi.ChoosePage(GillionsPage.Status);
        ImGui.SetCursorScreenPos(min);
        ImGui.Dummy(new Vector2(width,height));
        var rule=ImGui.GetCursorScreenPos();
        ink.AddLine(rule,rule+new Vector2(width,0),ImGui.GetColorU32(ImGuiCol.Separator),1);
        ImGui.Dummy(new Vector2(0,2*s));
    }

    // level: dot colour (-1 no dot; 3 grey); icon: the ↻ instead of a dot. Pill 2 is not clickable.
    private static (bool Clicked, bool Hovered) Pill(string id, Vector2 min, Vector2 size, string text, int level, bool warn, float s, bool icon=false) {
        ImGui.SetCursorScreenPos(min);
        bool clicked=ImGui.InvisibleButton(id,size);
        bool hovered=ImGui.IsItemHovered(), clickable=id!="##pill2";
        var ink=ImGui.GetWindowDrawList();
        float inset=3*s;
        var top=min+new Vector2(0,inset); var bottom=min+size-new Vector2(0,inset);
        ink.AddRectFilled(top,bottom,ImGui.GetColorU32(hovered && clickable ? ImGuiCol.FrameBgHovered : ImGuiCol.FrameBg),(bottom.Y-top.Y)/2);
        float x=min.X+6*s, mid=min.Y+size.Y/2;
        if(icon) { IconSync(ink,new Vector2(x+4*s,mid),3.5f*s,level==1 ? Colour(UiAmber) : DimColour); x+=10*s; }
        else if(level>=0) { Dot(ink,new Vector2(x+4*s,mid),level,s); x+=10*s; }
        ink.AddText(new Vector2(x,mid-ImGui.GetTextLineHeight()/2),ImGui.GetColorU32(ImGuiCol.Text),text);
        x+=ImGui.CalcTextSize(text).X;
        if(warn) IconWarning(ink,new Vector2(x+7*s,mid),4.5f*s,Colour(UiAmber));
        if(hovered && clickable) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return (clicked && clickable, hovered);
    }

    // ---- Status page (design section 3.2).
    private sealed record StatusWarning(string Line, string Full, int Level, string? Button, Action? Fix, string? Url);

    private List<StatusWarning> StatusWarnings(PublicHealth h) {
        var list=new List<StatusWarning>();
        string state=h.Connection;
        string releases=IsTesting ? "https://github.com/anndrox/GillionsGameSync-Testing/releases" : "https://github.com/anndrox/GillionsGameSync/releases";
        void Repair() { pairingRepair=true; publicUi.ShowPairing(); }
        if(state=="Not connected" || state=="Authorization expired or revoked")
            list.Add(new(state=="Not connected" ? "Connect Game Sync to your Gillions account." : "Authorization expired: connect again.",
                "Connect Game Sync to your Gillions account to use supported current-game features.",state=="Not connected" ? 1 : 2,
                "Connect to Gillions",() => { pairingRepair=HasPairedSession; publicUi.ShowPairing(); },null));
        else if(state=="Update required")
            list.Add(new("Update Game Sync to keep syncing.","Gillions needs a newer Game Sync.",2,"Update Game Sync",null,releases));
        else if(state=="Gillions unavailable" || PublicHealth.IsNotInTouch(state))
            list.Add(new("Gillions can't be reached. Game Sync retries on its own.","Gillions is temporarily unreachable. Local history is preserved; Game Sync will retry safely.",2,null,null,null));
        else if(state=="Account unavailable")
            list.Add(new("Check your account on Gillions.","Check your Gillions account access on the website.",2,"Open Gillions",null,UiOrigin));
        else if(state==PublicHealth.CharacterNotLinked)
            list.Add(new(IsTesting ? "Not linked to your Gillions TEST account. Link it on Gillions → Preferences." : "Not linked to your Gillions account. Link it on Gillions → Preferences.",
                (IsTesting ? "This character is not linked to your Gillions TEST account." : "This character is not linked to your Gillions account.")
                +" Add it on the website in Preferences (for example from the Lodestone), then use Sync now. Nothing is uploaded for it until then.",2,"Open Gillions",null,UiOrigin));
        else if(state==PublicHealth.OtherCharacter)
            list.Add(new("Pair again while playing this character.","This character isn't the one this device was paired with. Pair again while playing this character to use Hunts, Party Finder, FATEs and Market here.",2,"Reconnect",Repair,null));
        else if(state==PublicHealth.ReconnectRequired)
            list.Add(new("Create a new pairing code and reconnect.",IsTesting ? "Gillions TEST paired this device for a different Game Sync product. Create a new pairing code for Game Sync Testing and reconnect."
                : "Gillions paired this device for a different Game Sync product. Create a new pairing code and reconnect.",2,"Reconnect",Repair,null));
        else if(state==PublicHealth.Refused)
            list.Add(new("Check this device and character on Gillions.","Gillions refused this device's request. Local history is preserved. Check the device and character on the website.",2,"Open Gillions",null,UiOrigin));
        if(uiState.Model.Warning is { } warnings)
            foreach(var full in warnings.Split("\n\n",StringSplitOptions.RemoveEmptyEntries))
                list.Add(full switch {
                    _ when full.StartsWith("Your Gillions trial has ended",StringComparison.Ordinal) => new("Your Gillions trial has ended. Check your account on Gillions. "+PluginWindowModel.ActiveAgainPressSync,full,2,"Open Gillions",null,UiOrigin),
                    _ when full.StartsWith("This Gillions account is disabled",StringComparison.Ordinal) => new("This Gillions account is disabled. Check it on Gillions. "+PluginWindowModel.ActiveAgainPressSync,full,2,"Open Gillions",null,UiOrigin),
                    _ when full.StartsWith("Offline storage is full",StringComparison.Ordinal) => new("Offline storage is full. Recording is paused.",full,1,null,null,null),
                    _ when full.StartsWith("Pair this device to continue",StringComparison.Ordinal) => new("Pair this device to continue.",full,1,"Connect to Gillions",() => { pairingRepair=HasPairedSession; publicUi.ShowPairing(); },null),
                    // PC audit 12-24 finding 1: automatic sync off, with the way to turn it on.
                    PluginWindowModel.AutomaticOff => new("Automatic sync is off.",full,1,"Turn on automatic sync",() => QueueUiAction(() => { configuration.AutomaticSync = true; RequestConfigurationSave(); }),null),
                    _ when full.StartsWith("Recording resumed after an offline-storage gap",StringComparison.Ordinal) => new("Recording resumed after an offline-storage gap.",full,1,null,null,null),
                    _ => new(full,full,1,null,null,null),
                });
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        // 0.0.129.6 (owner 12-16): Hunt uploads waiting for the PC clock.
        if(HuntClockText() is { } clock) list.Add(new(clock.Short,clock.Full,1,null,null,null));
#endif
        return list;
    }

    private void DrawStatusPage() {
        float s=UiScale;
        var h=publicHealth;
        var warnings=StatusWarnings(h);
        bool stripOpensGillions=false;
        if(warnings.Count>0) {
            var first=warnings[0];
            stripOpensGillions=first.Url==UiOrigin;
            ImGui.Dummy(new Vector2(0,2*s));
            var min=ImGui.GetCursorScreenPos();
            ImGui.Indent(8*s);
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(first.Line);
            ImGui.PopTextWrapPos();
            if(ImGui.IsItemHovered()) Tooltip(first.Full);
            if(warnings.Count>1) {
                ImGui.SameLine();
                ImGui.TextDisabled($"+{warnings.Count-1} more");
                if(ImGui.IsItemHovered()) Tooltip(string.Join("\n\n",warnings.Skip(1).Select(w => w.Full)));
            }
            if(first.Button is { } button) {
                if(first.Url is { } url) ExternalButton(button,url);
                else if(ImGui.Button(button)) first.Fix?.Invoke();
            }
            ImGui.Unindent(8*s);
            var max=new Vector2(min.X,ImGui.GetItemRectMax().Y);
            ImGui.GetWindowDrawList().AddRectFilled(min,max+new Vector2(2*s,0),ImGui.GetColorU32(LevelColour(first.Level)));
        }
        Section("Features");
        DrawFeatureHealth(h);
        ImGui.Dummy(new Vector2(0,4*s));
        // Actions: Sync now (on while a sync runs, which queues it; off with its reason on hover) · Open Gillions ↗ · Privacy ↗.
        ImGui.BeginDisabled(!uiState.Model.CanSync);
        if(ImGui.Button("Sync now")) _=SyncAsync();
        ImGui.EndDisabled();
        if(uiState.Model.SyncTooltip(uiState.Paired) is { } syncTip && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Tooltip(syncTip);
        if(!stripOpensGillions) { ImGui.SameLine(); ExternalButton("Open Gillions",UiOrigin); }
        ImGui.SameLine(); ExternalButton("Privacy",PrivacyUrl);
        if(ImGui.IsItemHovered()) Tooltip("Privacy and data controls are managed on Gillions.");
        if(ActionFeedback() is { Length: > 0 } result) DimLine(result);
        if(Section("Connection",PublicUrlConfiguration.DestinationLabel(UiOrigin),collapsible:true,openByDefault:false)) {
#if GILLIONS_TEST_BUILD
            DimLine("Testing pairs separately with HTTPS TEST; keep Public disabled while Testing is enabled.");
            if(configuration.ActiveSession is not null && !NativeProduct.TransportOrigin(configuration.ActiveSession.Origin))
                DimLine("Your non-TEST pairing is inactive and kept; don't copy or reset Public settings.");
#endif
            ImGui.BeginDisabled(disconnectAttempt is not null);
            if(ImGui.Button("Reconnect")) { pairingRepair=true; publicUi.ShowPairing(); }
            if(uiState.Paired) { ImGui.SameLine(); if(ImGui.Button("Disconnect Game Sync")) QueueUiAction(() => _ = DisconnectAsync()); }
            ImGui.EndDisabled();
            if(disconnectAttempt is not null) DimLine("Disconnecting from Gillions…");
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if(Section("Sharing",SharingSummary(),collapsible:true,openByDefault:false)) DrawSharingStatus();
#endif
    }

#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // "{n} on · {n} off", counted from the Sharing lines, or "unavailable".
    private string SharingSummary() {
        var status=consentStatus;
        if(status is null || DateTime.UtcNow>=appearanceLease) return "unavailable";
        int on=status.Categories.Count(category => category.DisplayState=="On");
        return $"{on} on · {status.Categories.Count-on} off";
    }
#endif

    // Features: a dot and a short word each; the full status sentence is on hover. While pill 1 shows a state with an
    // override word, every feature shows that word.
    private void DrawFeatureHealth(PublicHealth health) {
        if(!ImGui.BeginTable("FeatureHealth",2,ImGuiTableFlags.SizingFixedFit)) return;
        ImGui.TableSetupColumn("Feature",ImGuiTableColumnFlags.WidthFixed,120*UiScale);
        ImGui.TableSetupColumn("Health",ImGuiTableColumnFlags.WidthStretch);
        var forced=FeatureOverride(health.Connection);
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if (inDuty) {
            DrawFeatureRow("Hunts",DutyPauseStatus,forced);
            DrawFeatureRow("Routing location",DutyPauseStatus,forced);
        } else
#endif
            DrawFeatureRow("Hunts",health.Hunts,forced);
        DrawFeatureRow("Party Finder",health.PartyFinder,forced);
        DrawFeatureRow("FATEs",health.Fates,forced);
        DrawFeatureRow("Market",health.Market,forced);
        ImGui.EndTable();
    }
    private static void DrawFeatureRow(string name,string status,(string Word,int Level)? forced) {
        float s=UiScale;
        var (word,level)=forced ?? FeatureWord(status);
        // One row: dot, name, then the short word in its own column; the full status sentence is on hover.
        ImGui.TableNextRow(); ImGui.TableNextColumn();
        var min=ImGui.GetCursorScreenPos();
        Dot(ImGui.GetWindowDrawList(),min+new Vector2(4*s,ImGui.GetTextLineHeight()/2),level,s);
        ImGui.SetCursorScreenPos(min+new Vector2(14*s,0));
        ImGui.TextUnformatted(name);
        bool hovered=ImGui.IsItemHovered();
        ImGui.TableNextColumn();
        ImGui.PushStyleColor(ImGuiCol.Text,DimColour); ImGui.TextUnformatted(word); ImGui.PopStyleColor();
        if(hovered || ImGui.IsItemHovered()) Tooltip(forced is null ? status : $"{status} ({word} while the connection is not ready.)");
    }

    // ---- Settings page (design section 3.3): one dim line under each control.
    private static void SettingsGroup(string name) {
        ImGui.Dummy(new Vector2(0,4*UiScale));
        ImGui.TextColored(UiGold, name);
    }
    private static void SettingsHelp(string description) {
        ImGui.Indent(ImGui.GetFrameHeight()+ImGui.GetStyle().ItemInnerSpacing.X);
        DimLine(description);
        ImGui.Unindent(ImGui.GetFrameHeight()+ImGui.GetStyle().ItemInnerSpacing.X);
    }

    // #1668 (owner 12-24, PC review 12-26): the overlay's only control outside the overlay, at the right edge under "Targets".
    // Off: Show overlay turns the setting on and opens it once the overlay has taken the new setting (turning the setting on
    // resets an earlier open). Closed by its X: the line says it comes back in the next zone; Show overlay opens it now and
    // Turn off turns the setting off. On: Hide overlay turns the setting off.
    private void DrawHuntOverlayButton() {
        var state = SettingsChoices.OverlayState(configuration.ShowHuntProgress, huntProgress.Suppressed);
        string? line = SettingsChoices.OverlayLine(state);
        string[] buttons = SettingsChoices.OverlayButtons(state);
        var style = ImGui.GetStyle();
        float width = buttons.Sum(label => ImGui.CalcTextSize(label).X + style.FramePadding.X * 2) + style.ItemSpacing.X * (buttons.Length - 1);
        if (line is not null) width += ImGui.CalcTextSize(line).X + style.ItemSpacing.X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, ImGui.GetContentRegionAvail().X - width));
        if (line is not null) {
            ImGui.AlignTextToFramePadding();
            ImGui.PushStyleColor(ImGuiCol.Text, style.Colors[(int)ImGuiCol.TextDisabled]);
            ImGui.TextUnformatted(line);
            ImGui.PopStyleColor();
            ImGui.SameLine();
        }
        for (int i = 0; i < buttons.Length; i++) {
            if (i > 0) ImGui.SameLine();
            string label = buttons[i];
            if (!ImGui.Button(label)) continue;
            QueueUiAction(() => PressHuntOverlayButton(state, label));
        }
    }
    // Framework thread (QueueUiAction). The state is the one the button was drawn in.
    private void PressHuntOverlayButton(SettingsChoices.Overlay state, string label) {
        bool show = label == SettingsChoices.ShowOverlay;
        if (show && state == SettingsChoices.Overlay.Off) {
            configuration.ShowHuntProgress = true; huntOverlayOpenPending = true; RequestConfigurationSave();
        } else if (show) {
            huntProgress.Open();
        } else {
            configuration.ShowHuntProgress = false; RequestConfigurationSave();
        }
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        NoteHuntOverlayChoice(show); // 0.0.129.6: an overlay the player opened counts as a hunts page
#endif
    }
    private bool huntOverlayOpenPending; // Show pressed with the setting off: open once the overlay has taken it. Framework thread.

    // #1668 (owner 12-24): only what concerns the player's privacy. The overlay button moved to the Hunts page, the overlay's
    // own lock icon keeps Lock position, sound is part of the FATE alert choice and alerts always go to Echo.
    private void DrawSettingsPage() {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        SettingsGroup("Hunt route");
        var skipFate = configuration.SkipHuntFateTargets;
        if (ImGui.Checkbox("Skip FATE targets", ref skipFate)) QueueUiAction(() => {
            configuration.SkipHuntFateTargets = skipFate;
            huntRoutePendingTrigger = RouteChange.Bill; // #1479: the routable targets changed, as a bill change does
            RequestConfigurationSave();
        });
        SettingsHelp("Leaves out hunt targets known only from a FATE. All others stay in the route.");
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        SettingsGroup("Map");
        var mapFlags = configuration.EnableMapFlagRequests;
        if (ImGui.Checkbox(MapFlagPolicy.Label, ref mapFlags))
            QueueUiAction(() => { configuration.EnableMapFlagRequests = mapFlags; RequestConfigurationSave(); });
        SettingsHelp("Asks Gillions every few seconds for places you picked there, and tells it when one has arrived.");
#endif
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        DrawAlertSettings();
#endif
    }

#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
    // The same keys as DrawHuntAwarenessSettings (PluginHuntAwareness.cs, kept unchanged so the hunt native fingerprint does
    // not move), shown as one choice: Off, On, On with sound (SettingsChoices.FateAlerts).
    private void DrawAlertSettings() {
        int alerts = SettingsChoices.FateAlerts(configuration.TrackedFateAlerts, configuration.TrackedFateAlertSound);
        var sonar = configuration.UseSonarChatMessages;
        SettingsGroup("Alerts");
        ImGui.TextUnformatted("FATE alerts in game");
        ImGui.Indent(ImGui.GetFrameHeight());
        for (int choice = 0; choice < SettingsChoices.AlertLabels.Length; choice++) {
            if (choice > 0) ImGui.SameLine();
            int picked = choice;
            if (ImGui.RadioButton(SettingsChoices.AlertLabels[choice], alerts == choice) && alerts != choice) QueueUiAction(() => {
                (configuration.TrackedFateAlerts, configuration.TrackedFateAlertSound) = SettingsChoices.FateAlerts(picked, configuration.TrackedFateAlertSound);
                RequestConfigurationSave();
            });
        }
        ImGui.Unindent(ImGui.GetFrameHeight());
        SettingsHelp("Asks Gillions about every 30 seconds which FATEs you watch and which of them are up. The Hunts page asks this too while it's open.");
        if (ImGui.Checkbox("Use Sonar's chat messages", ref sonar)) QueueUiAction(() => {
            configuration.UseSonarChatMessages = sonar;
            if (!sonar) { huntSonar = null; sonarFates.Clear(); currentHuntAvailability = HuntAvailability.Unknown; }
            RequestConfigurationSave();
        });
        SettingsHelp("Reads Sonar's chat messages and can tell Gillions that a hunt target is up, without sending the messages.");
    }
#endif

    // ---- Support page (design section 3.4).
    private void DrawSupportPage() {
        var h=publicHealth;
        ImGui.TextUnformatted($"Game Sync {PluginVersion} · {h.Channel}");
        ImGui.TextDisabled("Game "+h.GameVersion);
        if(ImGui.Button("Copy support summary")) { ImGui.SetClipboardText(h.SupportSummary()); supportCopyAcknowledged=true; }
        ImGui.SameLine();
        // Support: one zip of the local sync journal (no tokens, names or IDs) on the Desktop.
        if(ImGui.Button("Export sync log")) ExportSyncLog();
        ImGui.SameLine();
        if(ImGui.Button("What's new")) OpenUpdateNotesOnRequest(); // #1666
        if(supportCopyAcknowledged) DimLine("Support summary copied.");
        if(exportStatus is { Length: > 0 } exported) {
            DimLine(exported);
            if(exported.StartsWith("Sync log saved: ",StringComparison.Ordinal) && ImGui.SmallButton("Open folder"))
                Util.OpenLink(System.IO.Path.GetDirectoryName(exported["Sync log saved: ".Length..]) ?? "");
        }
        if(Section("Sync details",h.LastSync is { } ago ? "last sync "+Ago(ago) : "no sync yet",collapsible:true,openByDefault:false)) {
            Label(h.LastSync is { } last ? $"Last successful sync: {last.ToLocalTime():g}" : "No successful sync recorded for this character.");
            // Each section's result from the last sync this session, with its last-sent time and any reason it was skipped.
            if(h.Sections is { Count: > 0 } sections) foreach(var line in sections) DimLine(line);
        }
        // Release B point 9: the worst 8 components by last minute's p95, then the total. Empty until a minute has passed.
        if(Isolation.Report is { Length: > 0 } frameRows && Section("Frame time",collapsible:true,openByDefault:false)
            && ImGui.BeginTable("FrameTime",2,ImGuiTableFlags.SizingFixedFit)) {
            foreach(var row in frameRows) {
                ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Label);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Over ? row.Range+" (over budget)" : row.Range);
            }
            ImGui.EndTable();
        }
#if GILLIONS_TEST_BUILD
        if(Section("Testing diagnostics",collapsible:true,openByDefault:false)) {
            Label("Diagnostics stay local. Private exports contain gameplay details: do not share configuration or credentials.");
            if(ImGui.Button("FATE diagnostics")) fateLocal.Show();
            ImGui.SameLine(); if(ImGui.Button("Hunt diagnostics")) huntLocal.Show();
            ImGui.SameLine(); if(ImGui.Button("Submarine diagnostics")) submarineLocal.Show();
            if(ImGui.Button("Daily / weekly facts diagnostics")) dashboardLocal.Show();
            ImGui.SameLine(); if(ImGui.Button("Beastmaster diagnostics")) beastmasterLocal.Show();
            DimLine($"Sonar lines ignored: {ignoredSonarLines}");
            // Origin selection is Testing-only connection setup, not a policy editor.
            if(!uiState.Paired && ImGui.Button("Use shared TEST for next pairing")) {
                uiServerAddress=PersonalSyncPolicy.Origin;
                QueueUiAction(()=> { configuration.ServerUrl=PersonalSyncPolicy.Origin; RequestConfigurationSave(); });
            }
        }
#endif
        ImGui.Dummy(new Vector2(0,6*UiScale));
        ImGui.PushStyleColor(ImGuiCol.Text,ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.TextUnformatted("Party Finder ·"); ImGui.SameLine();
        ImGui.TextUnformatted("Data provided by"); ImGui.SameLine();
        ImGui.PopStyleColor();
        if(ImGui.SmallButton("xivpf.com")) Util.OpenLink("https://xivpf.com");
    }

    // ---- Pairing window (design section 4): same content and order, restyled.
    private void DrawPairingPublic() {
        PushAccents();
        BeginPolishedSpacing();
        try { DrawPairingContent(); }
        finally { EndPolishedSpacing(); PopAccents(); }
    }

    private void DrawPairingBranding() {
        // First-run composition: two-line identity, deliberate negative space,
        // and one full approved coin/Aetheryte accent at right. No new artwork.
        float scale=UiScale;
        var start=ImGui.GetCursorScreenPos();
        var band=new Vector2(ImGui.GetContentRegionAvail().X,56*scale);
        var ink=ImGui.GetWindowDrawList();
        ink.AddRectFilled(start,start+band,Colour(UiNavy));
        ink.AddLine(start+new Vector2(0,band.Y),start+band,Colour(UiGoldLine),scale);
        ink.AddText(ImGui.GetFont(),23*scale,start+new Vector2(12,2)*scale,Colour(UiGold),"GILLIONS");
        ink.AddText(ImGui.GetFont(),17*scale,start+new Vector2(12,30)*scale,Colour(UiTeal),"Game Sync");
        if(textureProvider?.GetFromManifestResource(typeof(Plugin).Assembly,"GillionsGameSync.Branding.png").TryGetWrap(out var icon,out _) == true) {
            ImGui.SetCursorScreenPos(start+new Vector2(band.X-56*scale,4*scale));
            ImGui.Image(icon.Handle,new Vector2(48*scale,48*scale));
        }
        ImGui.SetCursorScreenPos(start); ImGui.Dummy(band);
    }

    private static void DrawConnection(string state) {
        float s=UiScale;
        var (word,level)=ConnectionWord(state);
        var min=ImGui.GetCursorScreenPos();
        Dot(ImGui.GetWindowDrawList(),min+new Vector2(4*s,ImGui.GetTextLineHeight()/2),level,s);
        ImGui.SetCursorScreenPos(min+new Vector2(12*s,0));
        ImGui.TextUnformatted(state=="Connected" ? "Connected to Gillions" : word);
        if(ImGui.IsItemHovered() && state!="Connected") Tooltip(state);
    }

    private void DrawPairingContent() {
        DrawPairingBranding();
        if(uiState.Paired && !pairingRepair) {
            ImGui.TextColored(UiGold,"Game Sync is ready");
            Label("Connected as: "+publicHealth.Character);
            DimLine("Privacy and data controls are managed on Gillions.");
            if(DimLink("Open privacy & data settings",external:true)) Util.OpenLink(PrivacyUrl);
            ImGui.SameLine(); if(DimLink("Open Gillions",external:true)) Util.OpenLink(UiOrigin);
            if(ImGui.Button("Finish")) { publicUi.FinishPairing(); QueueUiAction(()=> { configuration.OnboardingCompleted=true; RequestConfigurationSave(); }); }
            return;
        }
        if(uiState.Paired && pairingRepair) {
            ImGui.TextColored(UiGold,"Reconnect Game Sync");
            DrawConnection(publicHealth.Connection); Label(publicHealth.Character);
            Label("You already have a saved pairing. Enter a new code only if you want to reconnect this device. Reconnect requests new authorization; saved history is not erased.");
        } else {
            ImGui.TextColored(UiGold, "Connect Game Sync");
            Label("Connect this device to use Hunts and other Gillions tools while you play. Game Sync never automates play. Some public-world observations may be shared according to your Gillions settings.");
        }
        string nextOrigin=PublicConnectionPresentation.PairingOrigin(uiServerAddress);
        ImGui.TextDisabled(pairingRepair ? "Next pairing destination" : "Saved pairing destination");
        ImGui.SameLine(); ImGui.TextUnformatted(PublicUrlConfiguration.DestinationLabel(uiServerAddress));
        if (uiState.Pairing) DimLine("Waiting for Gillions authorization…");
        else DrawConnection(publicHealth.Connection);
        if(nextOrigin.Length>0) Link("Connect to Gillions",PublicConnectionPresentation.PairingUrl(uiServerAddress));
        else Label("The saved pairing destination is invalid. Choose the approved default before entering a code.");
        if(nextOrigin.Length>0) { if(DimLink("Learn about data & privacy",external:true)) Util.OpenLink(nextOrigin+"/gillions-sync"); }
        var defaultDestination = IsTesting ? "https://test.gillions.app" : PublicUrlConfiguration.StableDestination;
        if (nextOrigin.Length == 0 || !IsTesting && uiServerAddress != defaultDestination) {
            if(nextOrigin.Length>0) ImGui.SameLine(0,16*UiScale);
            if(DimLink(IsTesting ? "Use default pairing destination" : "Use gillions.app")) {
                uiServerAddress = defaultDestination;
                QueueUiAction(() => { configuration.ServerUrl = defaultDestination; RequestConfigurationSave(); });
            }
        }
        DrawActionFeedback(pairing:true);
        ImGui.Separator();
        DrawPairingControls(uiState);
    }

    // ---- Hunt rows (overlay and Hunts page): one line each, frame height, full width. A clickable row is a Selectable
    // with AllowOverlap (so a page row's ✕ can sit on it); the tint comes from the row rect, so it stays while the ✕ is
    // hovered. A row with no action is plain: no tint, no hand. The click is taken on release only when the mouse moved
    // less than 4 px × scale since the press (a drag never clicks), and the Selectable owns the press, so dragging by a
    // row never moves the window. Right-click opens the row's menu from the row rect (plain rows have no item for it).
    private readonly record struct HuntRowHit(Vector2 Min, Vector2 Max, bool Hovered, bool Clicked, bool Menu);
    private Vector2 huntRowPressedAt;
    private HuntRowHit HuntRow(bool clickable) {
        float s=UiScale, height=ImGui.GetFrameHeight();
        var min=ImGui.GetCursorScreenPos();
        var size=new Vector2(Math.Max(1,ImGui.GetContentRegionAvail().X),height);
        bool clicked=false, held=false;
        if(clickable) {
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered,Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.HeaderActive,Vector4.Zero);
            clicked=ImGui.Selectable("##row",false,ImGuiSelectableFlags.AllowItemOverlap,size);
            ImGui.SetItemAllowOverlap();
            ImGui.PopStyleColor(2);
            if(ImGui.IsItemActivated()) huntRowPressedAt=ImGui.GetMousePos();
            held=ImGui.IsItemActive();
            if(clicked && Vector2.Distance(huntRowPressedAt,ImGui.GetMousePos())>=4*s) clicked=false;
        } else ImGui.Dummy(size);
        var max=min+size;
        bool hovered=ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && ImGui.IsMouseHoveringRect(min,max);
        if(clickable && (hovered || held)) {
            ImGui.GetWindowDrawList().AddRectFilled(min,max,Colour(UiTeal,held ? .38f : .28f));
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }
        bool menu=hovered && ImGui.IsMouseReleased(ImGuiMouseButton.Right);
        return new(min,max,hovered,clicked,menu);
    }

    // A tooltip waits for a short hover (0.15 s, as ImGui's DelayShort), so passing over the rows doesn't pop it.
    private uint hoverId;
    private long hoverSince;
    private int hoverFrame;
    private bool HoverDelay(uint id) {
        int frame=ImGui.GetFrameCount();
        long now=Environment.TickCount64;
        if(id!=hoverId || frame>hoverFrame+1) { hoverId=id; hoverSince=now; }
        hoverFrame=frame;
        return now-hoverSince>=150;
    }

    // Draws a row's text parts: the 2 px gold bar on the followed row, then the lead slots and the name (cut with "…"), and
    // the right-aligned count. lead: the x offset where the name starts; right: the width kept free on the right.
    private static void HuntRowText(HuntRowHit hit, string name, string count, float lead, float right, bool gold, bool dim) {
        float s=UiScale;
        var ink=ImGui.GetWindowDrawList();
        float textY=hit.Min.Y+(hit.Max.Y-hit.Min.Y-ImGui.GetTextLineHeight())/2;
        uint text=gold ? Colour(UiGold) : dim ? DimColour : ImGui.GetColorU32(ImGuiCol.Text);
        if(gold) ink.AddRectFilled(hit.Min,new Vector2(hit.Min.X+2*s,hit.Max.Y),Colour(UiGoldLine));
        float countWidth=ImGui.CalcTextSize(count).X;
        float countX=hit.Max.X-right-countWidth;
        ink.AddText(new Vector2(hit.Min.X+lead,textY),text,Fit(name,countX-hit.Min.X-lead-6*s));
        ink.AddText(new Vector2(countX,textY),dim ? DimColour : ImGui.GetColorU32(ImGuiCol.Text),count);
    }

    private void ClickHuntRow(uint targetId, uint mapId, string name, uint fateId) {
        // A click on a frozen row resolves against live data: a target that is gone does nothing.
        if(!huntLocal.TabBills.Rows.Any(row => row.TargetId==targetId && row.MapId==mapId && !row.Target.Complete)) return;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        ClickHuntTarget(targetId,mapId,name,fateId);
#else
        FlagHuntTarget(targetId,mapId,name,fateId,following:false);
#endif
    }

    // ---- Hunt overlay (design section 2). Height B: title bar + rows (up to 8, then the body scrolls); the width stays
    // the player's. The rows hold still under the mouse. 0.0.127 records the overlay boundary: a row click opens the map
    // only through QueueUiAction (ClickHuntRow / ClickHuntTarget); the draw itself never does.
    private readonly HuntRowHold<HuntProgressRow> overlayHold = new(row => row.Key);
    private bool overlayMenuOpen;
    private enum OverlayAction : byte { None, Follow, Skipped, Flag }

    private void DrawHuntProgress() {
        PushAccents();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,new Vector2(ImGui.GetStyle().ItemSpacing.X,2*UiScale));
        try { DrawHuntOverlay(); }
        finally { ImGui.PopStyleVar(); PopAccents(); }
    }

    private void DrawHuntOverlay() {
        float s=UiScale;
        long now=Environment.TickCount64;
        var display=huntProgress.Display;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        huntOverlayDrawnUntil=now+1000; // 0.0.129.6: drawn = visible (HuntsPageOpen)
#endif
        bool pointer=ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows|ImGuiHoveredFlags.AllowWhenBlockedByPopup) || overlayMenuOpen;
        var rows=overlayHold.Rows(display.Rows,display.Area,pointer,now);
        overlayMenuOpen=false;
        var style=ImGui.GetStyle();
        float rowHeight=ImGui.GetFrameHeight();
        float body=rows.Length==0
            ? ImGui.CalcTextSize(display.Status.Length>0 ? display.Status : " ",false,Math.Max(1,ImGui.GetContentRegionAvail().X)).Y
            : Math.Min(rows.Length,8)*rowHeight+(Math.Min(rows.Length,8)-1)*style.ItemSpacing.Y;
        float title=ImGui.GetFontSize()+2*style.FramePadding.Y;
        ImGui.SetWindowSize(new Vector2(ImGui.GetWindowWidth(),title+body+2*style.WindowPadding.Y));
        if(rows.Length==0) { DimLine(display.Status); return; }
        var fates=fateLocal.Hunts;
        if(rows.Any(row => row.FateId!=0)) fateLocal.RequestHunts();
        var point=huntOverlayPoint;
        string? followed=huntProgress.Followed;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        bool following=HuntRouteActive;
        var plan=huntRoutePlan;
        var skipped=huntRouteSkipped;
#endif
        foreach(var row in rows) {
            var action=OverlayAction.None;
            bool fateUp=false;
            HuntsFateRow? fate=null;
            if(row.FateId!=0 && fates.Map==row.MapId) {
                fate=Array.Find(fates.Rows,candidate => candidate.Id==row.FateId);
                fateUp=fate is { Position: not null };
            }
            bool isSkipped=false;
            if(!row.Complete && row.TargetId!=0) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                if(following && plan.Legs.Any(leg => leg.Stop.TargetId==row.TargetId && leg.Stop.MapId==row.MapId)) action=OverlayAction.Follow;
                else if(following && skipped.Any(stop => stop.TargetId==row.TargetId && stop.MapId==row.MapId)) { action=OverlayAction.Skipped; isSkipped=true; }
                else
#endif
                if(point?.Matches(row.TargetId,row.MapId)==true || fateUp) action=OverlayAction.Flag;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                // 0.0.127.1: else its own spawn point (FlagHuntTarget's last source); a row with no point stays plain.
                else if(HuntBillSpawnKnown(row.TargetId,row.MapId,row.FateId)) action=OverlayAction.Flag;
#endif
            }
            bool gold=!row.Complete && row.Key==followed;
            ImGui.PushID(row.Key);
            var hit=HuntRow(action!=OverlayAction.None);
            var ink=ImGui.GetWindowDrawList();
            var mid=new Vector2(hit.Min.X+8*s,(hit.Min.Y+hit.Max.Y)/2);
            if(gold) IconFlag(ink,mid-new Vector2(4.5f*s,5.5f*s),11*s,Colour(UiGold));
            else if(row.Complete) IconCheck(ink,mid,4*s,Colour(UiGreen));
            else if(row.FateId!=0) IconDiamond(ink,mid,3.5f*s,DimColour);
            HuntRowText(hit,row.Name,isSkipped ? "skipped" : $"{row.Current}/{row.Required}",18*s,0,gold,row.Complete || isSkipped);
            if(hit.Clicked && overlayHold.Click(row.Key,now)) {
                uint target=row.TargetId, map=row.MapId, fateId=row.FateId; string name=row.Name;
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
                QueueUiAction(()=>NoteHuntOverlayChoice(true)); // #1668: a click makes an overlay that opened by itself the player's
#endif
                QueueUiAction(()=>ClickHuntRow(target,map,name,fateId));
            }
            if(hit.Hovered && HoverDelay(ImGui.GetID("##hover")))
                Tooltip(OverlayTooltip(row,action,gold,fate,fateUp,now));
            if(hit.Menu) ImGui.OpenPopup("##menu");
            if(ImGui.BeginPopup("##menu")) {
                overlayMenuOpen=true;
                DrawOverlayMenu(row,action);
                ImGui.EndPopup();
            }
            ImGui.PopID();
        }
    }

    private static string OverlayTooltip(HuntProgressRow row, OverlayAction action, bool gold, HuntsFateRow? fate, bool fateUp, long now) {
        string left=row.Complete ? "Done" : $"{row.Remaining} left";
        string bills=row.Bills.Length>0 ? "\n"+row.Bills : "";
        string fateLine=row.FateId==0 || row.Complete ? "" : fateUp ? $" · its FATE is up, {fate!.TimeLeft(now)}" : " · its FATE is down";
        return action switch {
            OverlayAction.Follow when gold => $"{row.Name}\n{left} · your current target{(row.FateId!=0 ? " · FATE target" : "")}{bills}\nClick: mark it on your map again\nRight-click: skip, hide",
            OverlayAction.Follow => $"{row.Name}\n{left}{fateLine}{bills}{(row.FateId!=0 && !fateUp ? "\nIts FATE is down: Gillions may move on until it's up." : "")}\nClick: hunt this next (marks it on your map)\nRight-click: skip, hide",
            OverlayAction.Skipped => $"{row.Name}\nSkipped · {left}{bills}\nClick: hunt this next",
            OverlayAction.Flag => $"{row.Name}\n{left}{fateLine}{bills}\nClick: mark it on your map",
            _ when row.Complete => $"{row.Name}\nDone",
            _ => $"{row.Name}\n{left}{fateLine}{bills}\nNo map point yet: search the zone, or pick it on Gillions.",
        };
    }

    private void DrawOverlayMenu(HuntProgressRow row, OverlayAction action) {
#if GILLIONS_TEST_BUILD || GILLIONS_PUBLIC_BUILD
        if(action==OverlayAction.Follow && ImGui.MenuItem("Skip this target")) {
            uint target=row.TargetId, map=row.MapId;
            QueueUiAction(()=>SkipHuntTarget(target,map));
        }
        if(action is OverlayAction.Follow or OverlayAction.Skipped && huntRouteSkipped is { Length: > 0 } skipped) {
            if(ImGui.MenuItem(skipped.Length==1 ? $"Restore {skipped[0].Name} (skipped)" : $"Restore {skipped.Length} skipped targets")) QueueUiAction(RestoreSkippedHuntRoute);
            if(ImGui.IsItemHovered()) Tooltip("Also clears targets Gillions put off while their FATE or B rank is down.");
        }
#endif
        if(ImGui.MenuItem("Open Hunts page")) publicUi.ShowPage(GillionsPage.Hunts);
        if(ImGui.MenuItem("Hide until next zone")) QueueUiAction(()=>huntProgress.Close());
    }
}
