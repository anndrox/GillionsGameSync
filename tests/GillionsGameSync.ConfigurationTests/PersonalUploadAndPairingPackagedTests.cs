using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Plugin.Services;

internal static class PersonalUploadAndPairingPackagedTests {
    internal static async Task Run(Assembly assembly, bool testing) {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
        Type TypeOf(string name) => assembly.GetType("GillionsGameSync." + name, true)!;
        void Check(bool condition, string failure) {
            if (!condition) throw new Exception("Packaged upload and pairing: " + failure);
        }

        var configType = TypeOf("PluginConfiguration");
        var config = Activator.CreateInstance(configType)!;
        var server = configType.GetProperty("ServerUrl")!;
        var notice = configType.GetProperty("PairingDestinationNotice")!;
        var apply = configType.GetMethod("ApplyPairingDestinationForVersion", instance)!;
        bool Install(string version, bool installedOrUpdated = false) => (bool)apply.Invoke(config, [version, testing, installedOrUpdated])!;
        server.SetValue(config, "https://test.gillions.app");
        Check(Install("1.2.3.4") != testing, "only Stable runs the install migration");
        Check((string)server.GetValue(config)! == (testing ? "https://test.gillions.app" : "https://gillions.app"),
            "Testing preserves its destination and Stable resets to the approved default");
        Check((string)notice.GetValue(config)! == (testing ? "" : "https://test.gillions.app"), "migration retains the old destination for the notice");
        notice.SetValue(config, "");
        server.SetValue(config, "https://gillions.lanlab.one");
        Check(!Install("1.2.3.4") && (string)server.GetValue(config)! == "https://gillions.lanlab.one"
            && (string)notice.GetValue(config)! == "", "same-version reload preserves a later change and produces no duplicate notice");
        Check(Install("1.2.3.5") != testing && (string)server.GetValue(config)! ==
            (testing ? "https://gillions.lanlab.one" : "https://gillions.app"), "each new Stable version applies the reset again");
        server.SetValue(config, "https://test.gillions.app");
        Check(Install("1.2.3.5", installedOrUpdated: true) != testing && (string)server.GetValue(config)! ==
            (testing ? "https://test.gillions.app" : "https://gillions.app"), "reinstalling the same Stable version applies the reset");

        var pluginType = TypeOf("Plugin");
        var plugin = RuntimeHelpers.GetUninitializedObject(pluginType);
        if (!testing) {
            var client = DispatchProxy.Create<IClientState, CollectibleServiceProxy>();
            ((CollectibleServiceProxy)client).Handler = (method, _) => method.Name == "get_IsLoggedIn";
            var chat = DispatchProxy.Create<IChatGui, CollectibleServiceProxy>();
            var notices = new List<string>();
            ((CollectibleServiceProxy)chat).Handler = (method, args) => {
                Check(method.Name == "Print", "the destination change uses a visible chat notice");
                notices.Add((string)args![0]!);
                return null;
            };
            pluginType.GetField("configuration", instance)!.SetValue(plugin, config);
            pluginType.GetField("clientState", instance)!.SetValue(plugin, client);
            pluginType.GetField("chatGui", instance)!.SetValue(plugin, chat);
            pluginType.GetField("savePolicy", instance)!.SetValue(plugin, Activator.CreateInstance(TypeOf("ObservationSavePolicy"), true));
            var show = pluginType.GetMethod("ShowPairingDestinationNotice", instance)!;
            show.Invoke(plugin, null);
            show.Invoke(plugin, null);
            Check(notices.SequenceEqual(["Pairing destination changed from https://test.gillions.app to https://gillions.app."])
                && (string)notice.GetValue(config)! == "", "the visible reset notice names both destinations and is consumed once");
        }
        var log = DispatchProxy.Create<IPluginLog, CollectibleServiceProxy>();
        var messages = new List<string>();
        ((CollectibleServiceProxy)log).Handler = (method, args) => {
            Check(method.Name == "Information" && args is ["{Line}", object[] { Length: 1 } values] && values[0] is string,
                "personal upload logs are one line at Information");
            messages.Add((string)((object[])args![1]!)[0]);
            return null;
        };
        pluginType.GetField("log", instance)!.SetValue(plugin, log);
        pluginType.GetField("refusalLines", instance)!.SetValue(plugin, Activator.CreateInstance(TypeOf("RefusalLineGate"), true));
        var read = pluginType.GetMethod("ReadPersonalUploadFailureAsync", instance)!;
        async Task<Exception?> Receive(HttpStatusCode status, string body) {
            using var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            var pending = (Task)read.Invoke(plugin, [response, CancellationToken.None])!;
            await pending;
            return (Exception?)pending.GetType().GetProperty("Result")!.GetValue(pending);
        }

        var rejected = await Receive(HttpStatusCode.BadRequest, """{"code":"INVALID_TRAVEL_CONTEXT","error":"Travel metadata is unsupported.","location":"private coordinates","token":"fixture-only secret"}""");
        // 0.0.121 item 2: the code and the Site's own short text; never any other field of the answer.
        const string Refused = "Gillions did not accept an upload: HTTP 400 ";
        Check(messages.SequenceEqual([Refused + "INVALID_TRAVEL_CONTEXT: Travel metadata is unsupported."])
            && !messages[0].Contains("private coordinates", StringComparison.Ordinal) && !messages[0].Contains("fixture-only", StringComparison.Ordinal),
            "one rejection logs one line with the code and the Site text, and excludes all other fields");
        Check(await Receive(HttpStatusCode.OK, """{"ok":true}""") is null && messages.Count == 1, "successful uploads produce no Information diagnostics");
        var other = await Receive(HttpStatusCode.BadRequest, """{"code":"INVALID_TRAVEL_CONTEXT","error":"Unknown current world."}""");
        await Receive(HttpStatusCode.BadRequest, """{"code":"raw detail with spaces","error":"private"}""");
        Check(messages.SequenceEqual([Refused + "INVALID_TRAVEL_CONTEXT: Travel metadata is unsupported.",
                Refused + "INVALID_TRAVEL_CONTEXT: Unknown current world.", Refused + "REJECTED: private"]),
            "each rejected response logs once and unstructured codes are withheld");
        await Receive(HttpStatusCode.BadRequest, """{"code":"INVALID_TRAVEL_CONTEXT","error":"Unknown current world."}""");
        Check(messages.Count == 3, "the same line within 60 s is written once");
        await Receive(HttpStatusCode.BadRequest, """{"code":"INVALID_TRAVEL_CONTEXT","error":"Character owner@example.com is \"Name Surname\"."}""");
        Check(messages.Count == 4 && messages[3] == Refused + "INVALID_TRAVEL_CONTEXT: (text withheld)",
            "Site text outside the safe shape is withheld whole: " + messages[^1]);
        await Receive(HttpStatusCode.BadGateway, "<html><body>nginx private page</body></html>");
        Check(messages.Count == 5 && messages[4].EndsWith(": (no text)", StringComparison.Ordinal) && !messages[4].Contains("nginx", StringComparison.Ordinal),
            "a non-Gillions answer logs no text: " + messages[^1]);

        // 0.0.121 item 1 (Reviewer): the version a bill must carry to upload is exactly the version the User-Agent sends,
        // which is the device version Gillions checks bills against. The stamp uses Version.ToString(), the User-Agent
        // ToString(4); in the packaged plugin they must be the same string.
        var running = (string)TypeOf("HuntBillRetentionPolicy").GetField("RunningCollectorVersion", methods)!.GetValue(null)!;
        var userAgentVersion = (string)pluginType.GetField("PluginVersion", methods)!.GetValue(null)!;
        Check(running == userAgentVersion && running == pluginType.Assembly.GetName().Version!.ToString(4)
            && TypeOf("HuntBillRetentionPolicy").Assembly == pluginType.Assembly && running.Split('.').Length == 4,
            $"the Hunt upload's running version ({running}) must equal the User-Agent version ({userAgentVersion})");

        var location = TypeOf("LocationUploadPresentation");
        var label = location.GetMethod("Label", methods)!;
        var refusal = location.GetMethod("Refusal", methods)!;
        Check((string)refusal.Invoke(null, [rejected])! == "Location: not accepted by the site (game version)"
            && (string)refusal.Invoke(null, [other])! == "Location: not accepted by the site", "only a confirmed build rejection reports a version problem");

        // #1806: the location line says why, in the plugin's own words, and only a refusal for its time passes by itself.
        var passing = location.GetMethod("Passing", methods)!;
        const string Ahead = """{"code":"INVALID_TRAVEL_CONTEXT","error":"Future/invalid travel observations are not current."}""";
        foreach (var (status, body, words, passes) in new (int, string, string, bool)[] {
            (400, Ahead, "Location: not accepted, your PC's clock is ahead", true),
            (409, """{"code":"TRAVEL_EXPIRED","error":"Travel context expired; prepare a new nonce with a fresh observation."}""", "Location: reached the site too late, trying again", true),
            (400, """{"code":"INVALID_TRAVEL_CONTEXT","error":"Travel metadata is unsupported."}""", "Location: not accepted by the site (game version)", false),
            (409, """{"code":"TRAVEL_CLIENT_UNSUPPORTED","error":"private words"}""", "Location: not accepted by the site (game version)", false),
            (400, """{"code":"INVALID_TRAVEL_CONTEXT","error":"private words"}""", "Location: not accepted by the site", false),
            (400, """{"code":"INVALID_HUNT_COVERAGE","error":"Future/invalid travel observations are not current."}""", "Location: not accepted by the site", false),
            (409, """{"code":"TRAVEL_NOT_NEWER","error":"Travel replacement must be newer."}""", "Location: not accepted by the site", false),
            (403, """{"code":"ACCOUNT_DISABLED","error":"private words"}""", "Location: not accepted by the site", false),
            (408, """{"code":"REQUEST_TIMEOUT","error":"private words"}""", "", false),
            (429, """{"code":"RATE_LIMITED","error":"private words"}""", "", false),
            (503, """{"code":"TRAVEL_CAPACITY","error":"private words"}""", "", false),
            (400, "<html><body>a proxy's page</body></html>", "", false),
        }) {
            var answer = await Receive((HttpStatusCode)status, body);
            var got = ((string)refusal.Invoke(null, [answer])!, (bool)passing.Invoke(null, [answer])!);
            Check(got == (words, passes), $"HTTP {status} {body}: the location line is {got}, expected {(words, passes)}");
        }
        var offline = new HttpRequestException("private words");
        Check((string)refusal.Invoke(null, [offline])! == "" && !(bool)passing.Invoke(null, [offline])!, "no contact is no refusal");
        Check((string)label.Invoke(null, [false, "Location: sent"])! == "Location: sharing off"
            && (string)label.Invoke(null, [true, "Location: sent"])! == "Location: sent"
            && (string)label.Invoke(null, [null, "Location: sent"])! == "", "sharing off wins over stale receipts and unknown is not labelled off");

        var error = Activator.CreateInstance(TypeOf("GillionsHttpException"), ["REJECTED", "fixture-only secret", 401, null])!;
        var pairing = TypeOf("PublicUrlConfiguration").GetMethod("PairingFailure", methods)!;
        var failure = (string)pairing.Invoke(null, [error, "https://test.gillions.app"])!;
        Check(failure.Contains("already used on test.gillions.app", StringComparison.Ordinal)
            && !failure.Contains("fixture-only secret", StringComparison.Ordinal), "pairing failure uses the attempted host and safe copy");
        Console.WriteLine("Packaged location status, failure-only diagnostics and pairing destination migration PASS.");
    }
}
