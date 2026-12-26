using System.Linq;

namespace GillionsGameSync;

// One exact runtime: the "ffxiv" game data version Dalamud reports, the Dalamud
// release, and the FFXIVClientStructs/Lumina assemblies that release ships.
internal sealed record NativeBuild(string GameBuild, string DalamudVersion, string DalamudRevision,
    string ClientStructsVersion, string ClientStructsRevision, string LuminaVersion, string ExcelVersion);

// Each collector family reads different native layouts and is qualified on its
// own. Each entry requires a pinned source and shipped layout review, including
// comparison to the previous qualification where one exists (evidence and the
// patch-day procedure: docs/native-compatibility.md). Anything unlisted
// fails closed before any native read; qualifying one family never admits
// another. Site authority and player consent remain separate, later gates.
internal enum NativeFamily { Hunt, Submarine, Travel, Fate, Dashboard, Beastmaster, Appearance, Desynthesis }

internal static partial class NativeCompatibility {
    internal static readonly NativeBuild September = new("2026.09.15.0000.0000", "15.0.3.6",
        "b666d821a47306fb447c60155b5d99377f91a5ee", "7.56.2.9136", "313161e448e335adddd928f8a0212b2c328b5659", "7.7.0", "7.5.1");
    internal static readonly NativeBuild October = new("2026.10.06.0000.0000", "15.0.3.7",
        "c9dacb095340ebe6513f13af6c38b13517ae70e4", "7.57.0.9378", "78975d8306c2766250ee4dca1925ef81f5dfd4f7", "7.7.0", "7.5.1");
    // 7.57 hotfix1 with the Dalamud release promoted on 2026-10-20.
    internal static readonly NativeBuild OctoberHotfix = new("2026.10.16.0000.0000", "15.0.3.9",
        "30509c3b4fd00edd9a3d65b7bbf16433d84be03b", "7.57.0.9414", "dd57986b8287e7c6ed9c27198f8c76cb04a81dfe", "7.7.0", "7.5.1");

    // Release-channel archive promoted on 2026-11-10.
    internal static readonly NativeBuild November = new("2026.11.03.0000.0000", "15.0.4.0",
        "12e318c1936e449e5883faa61214eb2ced478349", "7.57.0.9480", "80cb4a7b7e11a6702e2eb8839afd301a918c638e", "7.7.0", "7.5.1");
    // Dalamud's version-only rebuild for the same game and ClientStructs revision.
    internal static readonly NativeBuild NovemberDalamudUpdate = November with {
        DalamudVersion = "15.0.4.1", DalamudRevision = "d0e93484f99fdb7d58b3a2f22152cf108f3486ff",
    };
    // 7.58 hotfix game build with the Dalamud release promoted on 2026-12-01.
    internal static readonly NativeBuild December = new("2026.11.25.0000.0000", "15.0.4.2",
        "2a7b31cb7bd09fc1c9ac87b5052043c1539b2f41", "7.58.1.9524", "7a01d7b1af981801f11367ee0c7e939bb9d9dc1a", "7.7.0", "7.5.1");
    // Dalamud 15.0.4.3, promoted on 2026-12-12 for the same 2026.11.25 game, ships ClientStructs 7.58.1.9564.
    // Every family layout equals December's (docs/native-compatibility.md).
    internal static readonly NativeBuild DecemberDalamudUpdate = December with {
        DalamudVersion = "15.0.4.3", DalamudRevision = "ccac3bfac84ca2538148ede23ff390c1bf1197e9",
        ClientStructsVersion = "7.58.1.9564", ClientStructsRevision = "8de5337fa4288a68ff049247619d52a4c92fbaaa",
    };
    // Dalamud 15.0.5.0, promoted on 2026-12-25 for the same 2026.11.25 game, ships ClientStructs 7.58.1.9653.
    // Every family layout equals December's (docs/native-compatibility.md).
    internal static readonly NativeBuild LateDecemberDalamudUpdate = December with {
        DalamudVersion = "15.0.5.0", DalamudRevision = "c8eef8d3a1ce7a854cec9182040ca6125fdbc69f",
        ClientStructsVersion = "7.58.1.9653", ClientStructsRevision = "1f97c64bc2a89ffae4b64cb3eb19551c1b2a708e",
    };

    // October and OctoberHotfix are retired: the 2026.11.03 patch replaced both
    // game builds, so no client can run them. Their records stay as identities
    // for fail-closed tests and the recorded layout evidence; no family lists them.
    internal static NativeBuild[] Qualified(NativeFamily family) => family switch {
        NativeFamily.Hunt or NativeFamily.Fate => [September, November, NovemberDalamudUpdate, December, DecemberDalamudUpdate, LateDecemberDalamudUpdate],
        NativeFamily.Appearance => [September, November, December, DecemberDalamudUpdate, LateDecemberDalamudUpdate],
        NativeFamily.Travel => [September, November, NovemberDalamudUpdate, December, DecemberDalamudUpdate, LateDecemberDalamudUpdate],
        NativeFamily.Submarine => [September, November, December, DecemberDalamudUpdate, LateDecemberDalamudUpdate],
        NativeFamily.Beastmaster => [September, November, December, DecemberDalamudUpdate, LateDecemberDalamudUpdate],
        NativeFamily.Dashboard => [September],
        NativeFamily.Desynthesis => [November, December, DecemberDalamudUpdate, LateDecemberDalamudUpdate],
        _ => [],
    };

    internal static bool SupportsExact(NativeFamily family, NativeBuild runtime) =>
        Qualified(family).Contains(runtime);

    // Snapshot policies only: native readers must use SupportsRuntime or an
    // exact source identity check before touching game state.
    internal static bool Supports(NativeFamily family, string? game, string? clientStructs) =>
        Qualified(family).Any(build => build.GameBuild == game && build.ClientStructsVersion == clientStructs);
}
