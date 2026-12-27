using System.Net;
using System.Text;
using GillionsGameSync;

// PC audit 12-24 findings 1 and 2 (PP 12-24): joined replays of the real PairAsync, the real account-block and block-clearing
// lines, the real refusal reading (SyncResponsePolicy.ReadFailureAsync) and the real window model. The Site answers below
// are the shapes Gillions sends (ok:false with a code and an error text); a proxy page is HTML.
int assertions = 0, passed = 0, failed = 0;
void Check(bool value, string message) { assertions++; if (!value) throw new Exception(message); }
async Task Case(string name, Func<Task> run) {
    try { await run(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
}
const string Origin = "https://test.gillions.app";
Plugin Paired(bool automatic = true) {
    var p = new Plugin();
    p.configuration.ActiveSession = new PairedSession(Origin, "device-1", "token-1-at-least-twenty-four");
    p.configuration.DeviceId = "device-1"; p.configuration.DeviceToken = "token-1-at-least-twenty-four"; p.configuration.AutomaticSync = automatic;
    return p;
}
static Task<GillionsHttpException> Failure(int status, string body, string type = "application/json") =>
    SyncResponsePolicy.ReadFailureAsync(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, type) }, default);
static string Answer(string code, string error) => "{\"ok\":false,\"code\":\"" + code + "\",\"error\":\"" + error + "\"}";
const string ProxyPage = "<html><head><title>403 Forbidden</title></head><body><center><h1>403 Forbidden</h1></center><hr><center>nginx</center></body></html>";
// A plugin or PC restart (PP 12-24: no account is active again within one session): a new plugin with what was saved. Dalamud saves the
// whole configuration together, and the real PluginConfiguration keeps every block field across a save and load
// (ConfigurationTests, BlockRecordRestartTests); this copies every field of the stub, and nothing that was not saved.
Plugin Restarted(Plugin before) {
    var after = new Plugin();
    foreach (var field in typeof(StubConfiguration).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
        field.SetValue(after.configuration, field.GetValue(before.configuration));
    before.Dispose();
    return after;
}
void Enrolls(Plugin p) { p.Handler.Status = HttpStatusCode.OK; p.Handler.Body = "{\"ok\":true,\"device_id\":\"device-2\",\"token\":\"token-2-at-least-twenty-four\"}"; }
void Kept(Plugin p, string what) {
    Check(p.configuration.ActiveSession?.DeviceId == "device-1" && p.configuration.DeviceId == "device-1"
        && p.configuration.DeviceToken == "token-1-at-least-twenty-four" && !p.configuration.PairingRequired, what + ": the working pairing was not kept");
    Check(p.configuration.PairingCode == "" && p.pairingFailureMessage != "", what + ": the code was kept or no failure was shown");
    Check(p.Window().CanSync, what + ": the window no longer offers a sync");
}

foreach (var (code, error, warning) in new[] { ("TRIAL_EXPIRED", "Trial expired.", "trial has ended"), ("ACCOUNT_DISABLED", "Account disabled.", "account is disabled") }) {
    await Case($"{code}: blocked, then an accepted sync once the account is active again turns automatic sync back on", async () => {
        var p = Paired();
        p.Rejected(await Failure(403, Answer(code, error)));
        Check(!p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == code, "the block did not turn automatic sync off with its code");
        Check(p.Window().Warning?.Contains(warning, StringComparison.Ordinal) == true && p.Window().Warning?.Contains(PluginWindowModel.AutomaticOff, StringComparison.Ordinal) == false,
            "the window did not say why (or said the member turned it off): " + p.Window().Warning);
        // PC review 12-24 (r2): the line says what to do once the account is active again.
        Check(p.Window().Warning?.EndsWith("Check your account on the website. Account active again? Press Sync now.", StringComparison.Ordinal) == true,
            "the window did not say to press Sync now once the account is active again: " + p.Window().Warning);
        p.Accepted(0);
        Check(!p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == code, "a sync that sent nothing cleared the block");
        p.Accepted(1);
        Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "" && p.configuration.SyncBlockedMessage == "", "the accepted sync did not turn it back on");
        Check(p.Window().Warning is null, "a warning stayed after the account was active again: " + p.Window().Warning);
    });
    await Case($"{code}: blocked, then paired again with a new code turns automatic sync back on", async () => {
        var p = Paired();
        p.Rejected(await Failure(403, Answer(code, error)));
        p.configuration.PairingCode = "NEWCODE1"; Enrolls(p);
        await p.Pair();
        Check(p.configuration.ActiveSession?.DeviceId == "device-2" && p.configuration.DeviceToken == "token-2-at-least-twenty-four", "the new pairing was not taken");
        Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "" && p.Window().Warning is null, "the new pairing left automatic sync off");
    });
    // PC review 12-24 finding 2 (PP 12-24): a block remembers whether automatic sync was on; only then does the block ending turn it on.
    foreach (var ending in new[] { "an accepted sync", "a new pairing" }) {
        async Task End(Plugin p) {
            if (ending == "an accepted sync") { p.Accepted(1); return; }
            p.configuration.PairingCode = "NEWCODE1"; Enrolls(p);
            await p.Pair();
            Check(p.configuration.ActiveSession?.DeviceId == "device-2", "the new pairing was not taken");
        }
        void EndedOff(Plugin p, string what) {
            Check(!p.configuration.AutomaticSync, what + ": automatic sync was turned on");
            Check(p.configuration.SyncBlockedCode == "" && p.configuration.SyncBlockedMessage == "" && !p.configuration.SyncBlockedAutomaticWasOn, what + ": the block was not cleared");
            Check(p.Window().Warning == PluginWindowModel.AutomaticOff, what + ": the window did not offer the switch: " + p.Window().Warning);
        }
        await Case($"{code}: automatic sync off, then blocked, then {ending}: it stays off and the window offers the switch", async () => {
            var p = Paired(automatic: false);
            p.Rejected(await Failure(403, Answer(code, error)));
            Check(!p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == code && !p.configuration.SyncBlockedAutomaticWasOn, "the block did not record off");
            Check(p.Window().Warning?.Contains(warning, StringComparison.Ordinal) == true, "the window did not say why: " + p.Window().Warning);
            await End(p);
            EndedOff(p, "off, then blocked");
        });
        await Case($"{code}: on, blocked, the plugin restarted, then {ending}: it comes back on", async () => {
            var p = Paired();
            p.Rejected(await Failure(403, Answer(code, error)));
            p = Restarted(p);
            Check(!p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == code && p.configuration.SyncBlockedAutomaticWasOn, "the restart lost the block or its record");
            Check(p.Window().Warning?.EndsWith(PluginWindowModel.ActiveAgainPressSync, StringComparison.Ordinal) == true, "after the restart the window did not say to press Sync now: " + p.Window().Warning);
            await End(p);
            Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "" && !p.configuration.SyncBlockedAutomaticWasOn && p.Window().Warning is null,
                "after the restart the block ending did not turn it back on, or left the record");
        });
        await Case($"{code}: off, blocked, the plugin restarted, then {ending}: it stays off and the window offers the switch", async () => {
            var p = Paired(automatic: false);
            p.Rejected(await Failure(403, Answer(code, error)));
            p = Restarted(p);
            Check(!p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == code && !p.configuration.SyncBlockedAutomaticWasOn, "the restart changed the block or its record");
            await End(p);
            EndedOff(p, "off, blocked, restarted");
        });
        await Case($"{code}: a block saved by an older plugin without a record, then {ending}: it stays off and the window offers the switch", async () => {
            var p = Paired(automatic: false);
            p.configuration.SyncBlockedCode = code; p.configuration.SyncBlockedMessage = error;
            await End(p);
            EndedOff(p, "older block");
        });
        await Case($"{code}: on, blocked, blocked again, then {ending}: the first record is kept and it comes back on", async () => {
            var p = Paired();
            p.Rejected(await Failure(403, Answer(code, error)));
            p.Rejected(await Failure(403, Answer(code == "TRIAL_EXPIRED" ? "ACCOUNT_DISABLED" : "TRIAL_EXPIRED", "Blocked again.")));
            Check(!p.configuration.AutomaticSync && p.configuration.SyncBlockedAutomaticWasOn, "the second block overwrote the record");
            await End(p);
            Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "" && !p.configuration.SyncBlockedAutomaticWasOn && p.Window().Warning is null,
                "the block ending did not turn it back on, or left the record");
        });
    }
}
await Case("automatic sync the member turned off stays off, and the window says how to turn it on", async () => {
    var p = Paired(automatic: false);
    p.Accepted(1);
    Check(!p.configuration.AutomaticSync, "an accepted sync turned the member's choice back on");
    p.configuration.PairingCode = "NEWCODE1"; Enrolls(p);
    await p.Pair();
    Check(p.configuration.ActiveSession?.DeviceId == "device-2" && !p.configuration.AutomaticSync, "pairing again turned the member's choice back on");
    Check(p.Window().Warning == PluginWindowModel.AutomaticOff, "the window did not show the automatic-off line: " + p.Window().Warning);
});
foreach (var (status, code) in new[] { (400, "INVALID_PAIRING_CODE"), (404, "PAIRING_CODE_NOT_FOUND"), (409, "PAIRING_CODE_USED"), (410, "PAIRING_CODE_EXPIRED") }) {
    await Case($"a wrong or used code (HTTP {status}) keeps the working pairing", async () => {
        var p = Paired();
        p.configuration.PairingCode = "WRONG123"; p.Handler.Status = (HttpStatusCode)status; p.Handler.Body = Answer(code, "Pairing code is invalid or expired.");
        await p.Pair();
        Check(p.Handler.Requests == 1, "the code was not sent once");
        Kept(p, $"HTTP {status}");
        Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "", "a wrong code changed automatic sync");
    });
}
await Case("a failed connection while pairing keeps the working pairing", async () => {
    var p = Paired();
    p.configuration.PairingCode = "NEWCODE1"; p.Handler.Throw = new HttpRequestException("connection reset");
    await p.Pair();
    Kept(p, "connection reset");
    Check(p.ConnectionFailures == 1, "the failed connection was not counted");
});
await Case("an answer that is not a pairing keeps the working pairing", async () => {
    var p = Paired();
    p.configuration.PairingCode = "NEWCODE1"; p.Handler.Body = "{\"ok\":false}";
    await p.Pair();
    Kept(p, "ok:false");
});
await Case("a 403 from a proxy page is not an account block", async () => {
    var p = Paired();
    var proxy = await Failure(403, ProxyPage, "text/html");
    Check(!proxy.SiteAnswer, "the proxy page was read as an answer from Gillions");
    p.Rejected(proxy);
    Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "" && p.configuration.SyncBlockedMessage == "", "a proxy 403 turned automatic sync off");
    Check(p.Window().Warning is null, "a proxy 403 showed a warning: " + p.Window().Warning);
    var json403 = await Failure(403, "{\"message\":\"Forbidden\"}");
    p.Rejected(json403);
    Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "", "a proxy's own JSON 403 turned automatic sync off");
});
await Case("a 403 from a proxy page while pairing keeps the working pairing", async () => {
    var p = Paired();
    p.configuration.PairingCode = "NEWCODE1"; p.Handler.Status = HttpStatusCode.Forbidden; p.Handler.Body = ProxyPage;
    await p.Pair();
    Kept(p, "proxy 403");
    Check(p.configuration.AutomaticSync && p.configuration.SyncBlockedCode == "", "a proxy 403 while pairing changed automatic sync");
});
// #1668 (owner 12-24): Settings holds only what concerns privacy. FATE alerts is one choice of three over the two saved
// answers, and the Hunts page's overlay button names what it will do to the overlay as it is now.
await Case("FATE alerts: the choice read from the two saved answers", () => {
    Check(SettingsChoices.FateAlerts(false, false) == SettingsChoices.AlertsOff, "alerts off, sound off is not Off");
    Check(SettingsChoices.FateAlerts(false, true) == SettingsChoices.AlertsOff, "alerts off with the saved sound on is not Off");
    Check(SettingsChoices.FateAlerts(true, false) == SettingsChoices.AlertsOn, "alerts on, sound off is not On");
    Check(SettingsChoices.FateAlerts(true, true) == SettingsChoices.AlertsWithSound, "alerts on, sound on is not On with sound");
    return Task.CompletedTask;
});
await Case("FATE alerts: each choice saved as the two answers, and read back as itself", () => {
    Check(SettingsChoices.FateAlerts(SettingsChoices.AlertsOff, true) == (false, true) && SettingsChoices.FateAlerts(SettingsChoices.AlertsOff, false) == (false, false), "Off changes the saved sound");
    Check(SettingsChoices.FateAlerts(SettingsChoices.AlertsOn, true) == (true, false), "On does not save alerts on, sound off");
    Check(SettingsChoices.FateAlerts(SettingsChoices.AlertsWithSound, false) == (true, true), "On with sound does not save both on");
    Check(SettingsChoices.FateAlerts(7, true) == (false, true) && SettingsChoices.FateAlerts(-1, false) == (false, false), "an unknown choice does not save Off");
    for (int choice = 0; choice < 3; choice++) {
        var (alerts, sound) = SettingsChoices.FateAlerts(choice, true);
        Check(SettingsChoices.FateAlerts(alerts, sound) == choice, "choice " + choice + " does not read back as itself");
    }
    return Task.CompletedTask;
});
await Case("FATE alerts: the three labels in the order of the choices", () => {
    Check(SettingsChoices.AlertLabels.SequenceEqual(["Off", "On", "On with sound"]), "the labels are not Off, On, On with sound");
    Check(SettingsChoices.AlertLabels[SettingsChoices.AlertsOff] == "Off" && SettingsChoices.AlertLabels[SettingsChoices.AlertsOn] == "On"
        && SettingsChoices.AlertLabels[SettingsChoices.AlertsWithSound] == "On with sound", "a label does not match its choice");
    Check(SettingsChoices.EchoChatTab == 0, "Echo is not chat tab 0");
    return Task.CompletedTask;
});
// PC review 12-26: the overlay closed by its X says so in a line, with two choices; off has only Show overlay.
await Case("Hunts page: the overlay in its three states", () => {
    var off = SettingsChoices.OverlayState(settingOn: false, closedByPlayer: false);
    var offClosed = SettingsChoices.OverlayState(settingOn: false, closedByPlayer: true);
    var closed = SettingsChoices.OverlayState(settingOn: true, closedByPlayer: true);
    var on = SettingsChoices.OverlayState(settingOn: true, closedByPlayer: false);
    Check(off == SettingsChoices.Overlay.Off && offClosed == SettingsChoices.Overlay.Off, "the setting off is not Off");
    Check(closed == SettingsChoices.Overlay.ClosedUntilNextZone, "the setting on with the overlay closed is not Closed until the next zone");
    Check(on == SettingsChoices.Overlay.On, "the setting on and the overlay not closed is not On");
    Check(SettingsChoices.OverlayLine(off) is null, "the setting off shows a line");
    Check(SettingsChoices.OverlayButtons(off).SequenceEqual(["Show overlay"]), "the setting off does not offer only Show overlay");
    Check(SettingsChoices.OverlayLine(closed) == "Closed until the next zone", "the closed overlay does not say Closed until the next zone");
    Check(SettingsChoices.OverlayButtons(closed).SequenceEqual(["Show overlay", "Turn off"]), "the closed overlay does not offer Show overlay and Turn off");
    Check(SettingsChoices.OverlayLine(on) is null, "the overlay on shows a line");
    Check(SettingsChoices.OverlayButtons(on).SequenceEqual(["Hide overlay"]), "the overlay on does not offer only Hide overlay");
    return Task.CompletedTask;
});
foreach (var accepted in new[] { true, false })
await Case($"Another character while the code is on its way ({(accepted ? "accepted" : "refused")}): the window says so and the pairing from before stays", async () => {
    var p = Paired(); p.configuration.PairingCode = "NEWCODE1"; Enrolls(p);
    if (!accepted) { p.Handler.Status = HttpStatusCode.Unauthorized; p.Handler.Body = Answer("PAIRING_INVALID", "Pairing code is invalid."); }
    p.Handler.Arrives = () => p.CharacterChanged = true;
    await p.Pair();
    Kept(p, "an interrupted pairing");
    Check(p.pairingFailureMessage == PluginWindowModel.PairingInterrupted && p.pairingFailureMessage.Contains("Create a new code"), "the pairing window does not say what happened: " + p.pairingFailureMessage);
    Check(p.settingsMessage == p.pairingFailureMessage, "the main window does not show it");
    Check(p.ConnectionFailures == 0, "an interrupted pairing counted as a lost connection");
    p.CharacterChanged = false; p.Handler.Arrives = null; p.configuration.PairingCode = "NEWCODE2"; Enrolls(p);
    await p.Pair();
    Check(p.configuration.ActiveSession?.DeviceId == "device-2" && p.pairingFailureMessage == "", "a second code did not pair, or the old line stayed");
});
await Case("Disconnect while the code is on its way: no line about an interrupted pairing", async () => {
    var p = Paired(); p.configuration.PairingCode = "NEWCODE1"; Enrolls(p);
    p.Handler.Arrives = () => { p.CharacterChanged = true; p.disconnectAttempt = new(); };
    await p.Pair();
    Check(p.pairingFailureMessage == "" && p.settingsMessage == "", "a disconnect of the player's own is called an interruption");
});
foreach (var paused in new[] { true, false })
await Case($"A new pairing with links and map flags {(paused ? "paused by a refusal: they start again at once" : "running: their next poll is left alone")}", async () => {
    var p = Paired(); p.itemLinkRefusalPause = paused; p.configuration.PairingCode = "WRONG"; p.Handler.Status = HttpStatusCode.Unauthorized; p.Handler.Body = Answer("PAIRING_INVALID", "Pairing code is invalid.");
    await p.Pair();
    Check(p.itemLinkRefusalPause == paused && p.LinkWait is null, "a refused code ended the pause");
    p.configuration.PairingCode = "NEWCODE1"; Enrolls(p);
    await p.Pair();
    Check(!p.itemLinkRefusalPause && p.LinkWait == (paused ? TimeSpan.Zero : null), "the pause did not end with the new pairing");
});
Console.WriteLine($"Pairing joined tests: {passed}/{passed + failed} passed, {assertions} assertions. Synthetic, not live network evidence.");
if (failed > 0) Environment.Exit(1);
