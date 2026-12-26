namespace GillionsGameSync;

// PublicGameSyncUi names these two for the Hunt overlay's title and closing. Neither has a part in where a window opens, and
// the real ones bring in much of the plugin.
internal sealed class HuntProgressState {
    internal sealed record Shown(string Area);
    internal Shown Display { get; } = new("");
    internal bool Visible => false;
    internal long InteractionRevision => 0;
}

internal sealed class HuntProgressWindowGate {
    internal bool Prepare(bool visible, long revision) => visible;
    internal bool Observe(bool requested, bool open, long revision) => false;
}
