using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Game.NativeWrapper;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;

// Forgejo #1781: the whole way of a really empty saddlebag through the built plugin, from "the page counts as empty" to the native
// read and the payload in the request. The game is memory of this test: item containers, a character and the saddlebag window. No
// game, no network. The rules have their own cases in EmptyContainerReadsTests; this shows that a requested upload is really read
// and sent, and that no item disappears when the player logs out before the next read.
// Forgejo #1847, Testing only: with automatic sync off, a Sync now during the login's quiet time is followed by the currencies once
// more when it ends, through the plugin's own permission for a request.
internal static class SaddlebagUploadPackagedTests {
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const int Slots = 35;
    private static readonly Dictionary<InventoryType, nint> Containers = [];

    [UnmanagedCallersOnly]
    private static unsafe InventoryContainer* GetContainer(InventoryManager* _, InventoryType type) =>
        Containers.TryGetValue(type, out var at) ? (InventoryContainer*)at : null;
    [UnmanagedCallersOnly]
    private static unsafe RetainerManager.Retainer* NoRetainer(RetainerManager* _) => null;

    // The library's own table of game addresses. Run puts every one back, so the tests after this one find no game.
    private static readonly List<InteropGenerator.Runtime.Address> Pointed = [];
    private static void Point(InteropGenerator.Runtime.Address address, nint at) {
        if (address.Value != 0) throw new Exception("Packaged saddlebag upload: an address of the game is already set.");
        Pointed.Add(address);
        address.Value = at;
    }

    private static unsafe T* Zeroed<T>(int count = 1) where T : unmanaged => (T*)NativeMemory.AllocZeroed((nuint)count, (nuint)sizeof(T));

    // The plugin's framework: a call from the test's own thread runs now, any other call and every RunOnTick at the next frame.
    private sealed class Frames {
        private readonly ConcurrentQueue<System.Action> due = new();
        private readonly int thread = Environment.CurrentManagedThreadId;
        internal void Run() { for (var left = due.Count; left > 0 && due.TryDequeue(out var action); left--) action(); }
        internal object? Call(MethodInfo method, object?[] args) {
            var work = (Delegate)args[0]!;
            var now = method.Name == "RunOnFrameworkThread" && Environment.CurrentManagedThreadId == thread;
            var result = method.ReturnType.IsGenericType ? method.ReturnType.GetGenericArguments()[0] : typeof(object);
            return typeof(Frames).GetMethod(nameof(Schedule), Instance)!.MakeGenericMethod(result).Invoke(this, [work, now]);
        }
        private Task<T> Schedule<T>(Delegate work, bool now) {
            var done = new TaskCompletionSource<Task<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Execute() {
                try {
                    done.SetResult(work.DynamicInvoke() switch {
                        Task<T> task => task,
                        Task task => task.ContinueWith(ended => { ended.GetAwaiter().GetResult(); return default(T)!; }, TaskScheduler.Default),
                        var value => Task.FromResult((T)value!),
                    });
                } catch (TargetInvocationException error) { done.SetException(error.InnerException!); }
            }
            if (now) Execute(); else due.Enqueue(Execute);
            return done.Task.Unwrap();
        }
    }

    private sealed class Site : HttpMessageHandler {
        internal readonly ConcurrentQueue<JsonElement> Inventories = new(), Currencies = new();
        internal volatile int RefuseCurrencies, Refused;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            var text = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
            using var body = JsonDocument.Parse(text);
            if (body.RootElement.TryGetProperty("resourceType", out var type) && type.GetString() == "inventory")
                Inventories.Enqueue(body.RootElement.GetProperty("payload").Clone());
            if (body.RootElement.TryGetProperty("resourceType", out type) && type.GetString() == "currencies") {
                if (Refused < RefuseCurrencies) {
                    Refused++;
                    return new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{\"error\":\"busy\",\"code\":\"SERVICE_UNAVAILABLE\"}") };
                }
                Currencies.Enqueue(body.RootElement.GetProperty("payload").Clone());
            }
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true,\"unchanged\":false,\"snapshotId\":1,\"receivedAt\":\"2026-12-01T00:00:00Z\"}") };
        }
    }

    // One World row whose every text is the given name, without the game's files.
    private static RowRef<World> HomeWorld(string name) {
        const uint row = 21, text = 512;
        var data = new byte[1024];
        for (var at = 0; at < text; at += 4) System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(at), text);
        System.Text.Encoding.UTF8.GetBytes(name, data.AsSpan((int)text));
        var raw = (RawExcelSheet)RuntimeHelpers.GetUninitializedObject(typeof(RawExcelSheet));
        void Raw(string field, object value) => typeof(RawExcelSheet).GetField(field, Instance)!.SetValue(raw, value);
        var lookup = typeof(RawExcelSheet).GetNestedType("RowOffsetLookup", BindingFlags.NonPublic | BindingFlags.Public)!;
        var rows = Array.CreateInstance(lookup, 1);
        rows.SetValue(Activator.CreateInstance(lookup, Instance, null, [row, 0u, (ushort)0, (ushort)1], null), 0);
        Raw("_pages", new[] { (ExcelPage)Activator.CreateInstance(typeof(ExcelPage), Instance, null, [raw, data, (ushort)0], null)! });
        Raw("_rowOffsetLookupTable", rows);
        Raw("_rowIndexLookupArray", new[] { 0 });
        Raw("_rowIndexLookupArrayOffset", row);
        Raw("_rowIndexLookupDict", System.Collections.Frozen.FrozenDictionary<int, int>.Empty);
        object reference = new RowRef<World>((ExcelModule)RuntimeHelpers.GetUninitializedObject(typeof(ExcelModule)), row, null);
        typeof(RowRef<World>).GetField("_sheet", Instance)!.SetValue(reference, Activator.CreateInstance(typeof(ExcelSheet<World>), Instance, null, [raw], null));
        return (RowRef<World>)reference;
    }

    internal static void Run(Assembly assembly) {
        try { Follow(assembly); }
        finally { foreach (var address in Pointed) address.Value = 0; Pointed.Clear(); }
    }

    private static unsafe void Follow(Assembly assembly) {
        const ulong character = 123;
        Type TypeOf(string name) => assembly.GetType("GillionsGameSync." + name, true)!;
        void Require(bool pass, string why) { if (!pass) throw new Exception("Packaged saddlebag upload: " + why); }
        static object Mock(Type type, Func<MethodInfo, object?[]?, object?> handler) {
            var mock = DispatchProxy.Create(type, typeof(CollectibleServiceProxy));
            ((CollectibleServiceProxy)mock).Handler = handler;
            return mock;
        }
        static object? Default(MethodInfo method) => method.ReturnType == typeof(void) || !method.ReturnType.IsValueType
            ? null : Activator.CreateInstance(method.ReturnType);

        // The game's memory.
        Point(InventoryManager.Addresses.Instance, (nint)Zeroed<InventoryManager>());
        Point(InventoryManager.Addresses.GetInventoryContainer, (nint)(delegate* unmanaged<InventoryManager*, InventoryType, InventoryContainer*>)&GetContainer);
        Point(RetainerManager.Addresses.Instance, (nint)Zeroed<RetainerManager>());
        Point(RetainerManager.Addresses.GetActiveRetainer, (nint)(delegate* unmanaged<RetainerManager*, RetainerManager.Retainer*>)&NoRetainer);
        var player = Zeroed<PlayerState>();
        Point(PlayerState.Addresses.Instance, (nint)player);
        player->IsLoaded = true;
        player->ContentId = character;
        // A cell without a framework in it: no interface modules, so no display order.
        Point(FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Addresses.Instance, (nint)Zeroed<nint>());
        foreach (var type in Enum.GetValues<InventoryType>().Distinct()) {
            var container = Zeroed<InventoryContainer>();
            container->Type = type;
            container->Items = Zeroed<InventoryItem>(Slots);
            container->Size = Slots;
            container->IsLoaded = true;
            Containers[type] = (nint)container;
        }
        InventoryContainer* Container(InventoryType type) => (InventoryContainer*)Containers[type];
        void Item(InventoryType type, uint item) { Container(type)->Items[0].ItemId = item; Container(type)->Items[0].Quantity = item == 0 ? 0 : 1; }
        InventoryType[] saddlebags = [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];
        void Saddlebags(bool loaded) { foreach (var type in saddlebags) Container(type)->IsLoaded = loaded; }
        Item(InventoryType.EquippedItems, 1601);
        var window = Zeroed<AtkUnitBase>();
        void Window(bool shown) => window->Flags198 = shown ? uint.MaxValue : 0;

        var frames = new Frames();
        var loggedIn = false;
        Delegate? update = null, login = null, logout = null;
        var warnings = new List<string>();
        var config = Activator.CreateInstance(TypeOf("PluginConfiguration"))!;
        void Config(string property, object? value) => config.GetType().GetProperty(property)!.SetValue(config, value);
        Config("AutomaticSync", false);
        var gameData = (GameData)RuntimeHelpers.GetUninitializedObject(typeof(GameData));
        var repositories = new Dictionary<string, Repository>();
        typeof(GameData).GetField("<Repositories>k__BackingField", Instance)!.SetValue(gameData, repositories);
        var framework = (IFramework)Mock(typeof(IFramework), (method, args) => {
            if (method.Name == "add_Update" && args![0] is Delegate callback && callback.Method.Name == "OnFrameworkUpdate") update = callback;
            if (method.Name == "get_IsInFrameworkUpdateThread") return true;
            return method.Name is "RunOnFrameworkThread" or "RunOnTick" ? frames.Call(method, args!) : Default(method);
        });
        var world = HomeWorld("Testworld");
        Require(world.Value.Name.ToString() == "Testworld", "the made-up World row reads back");
        object? localPlayer = null;
        object? Service(ParameterInfo parameter) {
            var type = parameter.ParameterType;
            if (type == typeof(IFramework)) return framework;
            if (type == typeof(IDataManager)) return new UnavailableCollectibleData(gameData);
            return Mock(type, (method, args) => {
                if (method.Name == "GetPluginConfig") return config;
                if (method.Name == "get_UiBuilder") return Mock(method.ReturnType, (inner, _) => Default(inner));
                if (method.Name == "get_IsLoggedIn") return loggedIn;
                if (type == typeof(IClientState) && method.Name == "add_Login") login = Delegate.Combine(login, (Delegate)args![0]!);
                if (type == typeof(IClientState) && method.Name == "add_Logout") logout = Delegate.Combine(logout, (Delegate)args![0]!);
                if (type == typeof(IPlayerState) && method.Name == "get_ContentId") return character;
                if (type == typeof(IPlayerState) && method.Name == "get_IsLoaded") return loggedIn;
                if (type == typeof(IGameGui) && method.Name == "GetAddonByName")
                    return new AtkUnitBasePtr(args![0] is "InventoryBuddy" ? (nint)window : 0);
                if (type == typeof(IObjectTable) && method.Name == "get_LocalPlayer")
                    return loggedIn ? localPlayer ??= Mock(method.ReturnType, (inner, _) => inner.Name switch {
                        "get_Name" => new SeString(new TextPayload("Test Player")), "get_HomeWorld" => world, _ => Default(inner) }) : null;
                if (type == typeof(IPluginLog) && method.Name is "Warning" or "Error")
                    warnings.Add(string.Join(" ", args!.SelectMany(arg => arg is object?[] list ? list : [arg])));
                return Default(method);
            });
        }
        var pluginType = TypeOf("Plugin");
        var constructor = pluginType.GetConstructors().Single();
        var plugin = constructor.Invoke(constructor.GetParameters().Select(Service).ToArray());
        object? Get(string field) => pluginType.GetField(field, Instance)!.GetValue(plugin);
        void Set(string field, object? value) => pluginType.GetField(field, Instance)!.SetValue(plugin, value);
        Require(((Task)Get("preJit")!).Wait(TimeSpan.FromSeconds(60)), "the warm-up worker finished");

        var appearance = Enum.Parse(TypeOf("NativeFamily"), "Appearance");
        var supports = TypeOf("NativeCompatibility").GetMethod("SupportsRuntime", Static)!;
        // The checked game version that goes with the installed libraries, as DutyPausePackagedTests finds it.
        var game = ((Array)TypeOf("NativeCompatibility").GetMethod("Qualified", Static)!.Invoke(null, [appearance])!).Cast<object>()
            .Select(build => (string)build.GetType().GetProperty("GameBuild")!.GetValue(build)!).Distinct().Single(build => (bool)supports.Invoke(null, [appearance, build])!);

        // From here on a checked game version, a linked device and the test's own Site.
        var repository = (Repository)RuntimeHelpers.GetUninitializedObject(typeof(Repository));
        typeof(Repository).GetField("<Version>k__BackingField", Instance)!.SetValue(repository, game);
        repositories["ffxiv"] = repository;
        var site = new Site();
        using var http = new HttpClient(site);
        foreach (var field in new[] { "http", "personalHttp", "partyFinderHttp", "marketHttp" }) { ((HttpClient)Get(field)!).Dispose(); Set(field, http); }
        var origin = pluginType.Assembly.GetName().Name == "GillionsGameSyncTest" ? "https://test.gillions.app" : "https://gillions.app";
        const string device = "00000000-0000-4000-8000-000000000001", token = "fixture-saddlebag-no-network";
        var session = TypeOf("PairedSession").GetMethod("Create")!.Invoke(null, [origin, device, token])!;
        Config("ActiveSession", session); Config("DeviceId", device); Config("DeviceToken", token); Config("AutomaticSync", true);
        var owned = TypeOf("SyncOwnershipPolicy").GetMethod("GetCharacter")!.Invoke(null, [config.GetType().GetProperty("OwnedCharacters")!.GetValue(config), session, character])!;
        var kept = (IDictionary)owned.GetType().GetProperty("InventoryContainers")!.GetValue(owned)!;
        void KeepOneItem() {
            var item = Activator.CreateInstance(TypeOf("InventoryContainerItem"))!;
            item.GetType().GetProperty("ItemId")!.SetValue(item, 5u); item.GetType().GetProperty("Quantity")!.SetValue(item, 1);
            var copy = Activator.CreateInstance(TypeOf("InventoryContainerObservation"))!;
            ((IList)copy.GetType().GetProperty("Items")!.GetValue(copy)!).Add(item);
            copy.GetType().GetProperty("ObservedAtUtc")!.SetValue(copy, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
            kept["SaddleBag1"] = copy;
        }
        int Kept() => kept["SaddleBag1"] is { } copy ? ((IList)copy.GetType().GetProperty("Items")!.GetValue(copy)!).Count : -1;

        // Only an asked-for upload may read: the inventory's turn in the rotation and the other senders stay away.
        void Frame() {
            foreach (var turn in new[] { "nextAutomaticSyncUtc", "nextRetainerPresenceUtc", "nextRetainerUploadUtc", "nextTransientMaintenanceUtc", "nextHuntFocusPresenceUtc" }) Set(turn, DateTime.MaxValue);
            Set("presenceInFlight", true); // The contact probe of a login has its own tests.
            frames.Run();
            update!.DynamicInvoke(framework);
        }
        // Frames until something is true; the limit only ends a run that would never get there.
        void Until(Func<bool> reached, string why) {
            for (var end = Environment.TickCount64 + 20_000; !reached(); Thread.Sleep(5)) {
                Require(Environment.TickCount64 < end, why + (warnings.Count == 0 ? "" : "; warnings: " + string.Join(" | ", warnings.Take(6))));
                Frame();
            }
        }
        // What the Site has: the payload sent last. The plugin sends nothing when the contents are the same.
        JsonElement shown = default;
        JsonElement Next(string why) {
            Until(() => site.Inventories.TryDequeue(out shown), why);
            var uploads = Get("inventoryUploads")!;
            Until(() => !(bool)Get("syncInFlight")! && (DateTime)uploads.GetType().GetProperty("Due")!.GetValue(uploads)! == DateTime.MaxValue, why + ", and nothing else is asked for");
            return shown;
        }
        void Login() {
            Window(false); Saddlebags(true); foreach (var type in saddlebags) Item(type, 0);
            loggedIn = true; login?.DynamicInvoke();
            Frame();
            var uploads = Get("inventoryUploads")!;
            uploads.GetType().GetMethod("Changed")!.Invoke(uploads, [DateTime.UtcNow, TimeSpan.Zero]);
        }
        JsonElement AfterLogin(string why) {
            Login();
            Until(() => (long)Get("inventoryCaptureRevision")! == (long)Get("inventoryRevision")! && !(bool)Get("syncInFlight")!, why + ": the inventory is read");
            while (site.Inventories.TryDequeue(out var payload)) shown = payload;
            return shown;
        }
        // Loaded and empty since the login; the answer comes some frames after the window.
        void OpenEmptyBag() { Window(true); Saddlebags(false); Frame(); Frame(); Saddlebags(true); }
        static bool Lists(JsonElement payload, string list, string location) => payload.GetProperty(list).EnumerateArray().Any(entry => entry.GetString() == location);
        static int Rows(JsonElement payload, string location) => payload.GetProperty("items").EnumerateArray().Count(row => row.GetProperty("location").GetString() == location);

        KeepOneItem();
        Login();
        var sent = Next("the upload after the login");
        Require(Lists(sent, "carriedLocations", "SaddleBag1") && Rows(sent, "SaddleBag1") == 1 && Rows(sent, "EquippedItems") == 1 && Lists(sent, "unobservedLocations", "SaddleBag2"),
            "after the login the kept copy is sent, a page without one is never read");
        Require((long)Get("inventoryCaptureRevision")! == (long)Get("inventoryRevision")! && (DateTime)Get("nextInventoryAuditUtc")! > DateTime.UtcNow.AddMinutes(3),
            "the inventory was just read: without a change it isn't due again for minutes");

        OpenEmptyBag();
        sent = Next("the bag is open and really empty: the page is read and sent");
        Require(saddlebags.All(type => Lists(sent, "observedLocations", type.ToString()) && Rows(sent, type.ToString()) == 0) && Rows(sent, "EquippedItems") == 1,
            "the sent pages are read now and empty");
        Require(Kept() == 0, "and the kept copy is empty");

        // The bag with one item, then a logout before the next read: put back or moved, the item doesn't disappear.
        void Logout() { loggedIn = false; logout?.DynamicInvoke(0, 0); Frame(); Frame(); }
        void Changed() { pluginType.GetMethod("OnInventoryChangedRaw", Instance)!.Invoke(plugin, [Array.Empty<InventoryEventArgs>()]); Frame(); }
        int Bag(JsonElement payload) => saddlebags.Sum(type => Rows(payload, type.ToString()));
        foreach (var moved in new[] { false, true }) {
            Logout();
            AfterLogin("a login");
            OpenEmptyBag();
            Item(InventoryType.SaddleBag1, 5); Changed();
            sent = Next("one item in the bag");
            Require(Rows(sent, "SaddleBag1") == 1 && Kept() == 1, "the item is sent and kept");
            Item(InventoryType.SaddleBag1, 0); Item(InventoryType.SaddleBag2, moved ? 5u : 0u); Changed(); Frame();
            if (!moved) { Item(InventoryType.SaddleBag1, 5); Changed(); }
            Require(site.Inventories.IsEmpty, "nothing was read before the logout");
            Logout();
            Require(Bag(AfterLogin("the login after it")) == 1, moved ? "moved to another page: the item is still there" : "taken out and put back: the item is still there");
        }

        // Opened really empty, but logged out before the upload: the old copy until the next opening, which puts it right.
        OpenEmptyBag();
        var revision = (long)Get("inventoryRevision")!;
        Until(() => (long)Get("inventoryRevision")! > revision, "the page counts as empty");
        Require(site.Inventories.IsEmpty && !(bool)Get("syncInFlight")!, "nothing was sent before the logout");
        Logout();
        Require(Bag(AfterLogin("the login after it")) == 1, "the old item until the next opening");
        Require(Kept() == 1, "the kept copy is still the old one");
        OpenEmptyBag();
        sent = Next("the next opening");
        Require(Lists(sent, "observedLocations", "SaddleBag1") && Bag(sent) == 0 && Kept() == 0, "the next opening sends the empty page");

        // Automatic sync off. The quiet time's 15 seconds are cut short here; its length has its own cases in UnlockSendTests.
        var followed = "";
        if (assembly.GetName().Name == "GillionsGameSyncTest") {
            var sends = Get("eventSends")!;
            bool Quiet() => (bool)sends.GetType().GetMethod("Quiet", Instance)!.Invoke(sends, [DateTime.UtcNow])!;
            void EndQuiet() { Require(Quiet(), "the login's quiet time runs"); sends.GetType().GetField("quietUntil", Instance)!.SetValue(sends, DateTime.UtcNow); }
            void Gil(int amount) { Item(InventoryType.Currency, 1); Container(InventoryType.Currency)->Items[0].Quantity = amount; }
            void For(double seconds) { for (var end = Environment.TickCount64 + (long)(seconds * 1000); Environment.TickCount64 < end; Thread.Sleep(5)) Frame(); }
            Logout();
            Config("AutomaticSync", false); Gil(1000);
            Login(); Frame(); site.Currencies.Clear();
            EndQuiet(); For(3);
            Require(site.Currencies.IsEmpty, "automatic sync off and no Sync now: no currencies are sent");
            Logout(); Login(); Frame();
            var sync = pluginType.GetMethod("SyncAsync", Instance)!;
            // As the Sync now button calls it, for the currencies only.
            var press = (Task)sync.Invoke(plugin, sync.GetParameters().Select(parameter => parameter.Name == "scopes" ? new[] { "currencies" }
                : parameter.ParameterType.IsEnum ? Enum.ToObject(parameter.ParameterType, parameter.DefaultValue!) : parameter.DefaultValue).ToArray())!;
            Until(() => press.IsCompleted && !(bool)Get("syncInFlight")!, "Sync now ends");
            Require(site.Currencies.Count == 1 && Quiet(), "Sync now sends the currencies during the quiet time");
            site.Currencies.Clear();
            Gil(2222); site.RefuseCurrencies = 1; // another amount, or nothing would be sent; the first try is refused
            EndQuiet();
            Until(() => !site.Currencies.IsEmpty, "automatic sync off: the currencies follow the Sync now, and are tried again after a refusal");
            For(3);
            Require(site.Refused == 1 && site.Currencies.Count == 1 && site.Currencies.TryPeek(out var follow) && follow.GetProperty("items").GetRawText().Contains("2222"),
                "they go out once, as they are now");
            Require(!(bool)config.GetType().GetProperty("AutomaticSync")!.GetValue(config)!, "automatic sync stays off");
            followed = "; automatic sync off: the currencies follow a Sync now once";
        }
        ((IDisposable)plugin).Dispose();
        Console.WriteLine($"Packaged saddlebag upload PASS: login, opened empty, read and sent, item put back and moved, logout before the upload{followed}; {assembly.GetName().Name}; synthetic game memory, no network.");
    }
}
