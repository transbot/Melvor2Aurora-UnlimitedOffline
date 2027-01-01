using Aurora.Features;
using Godot;

namespace AuroraUnlimitedOffline.Core;

public static class Entry
{
    public static void OnStandaloneLoad()
    {
        Callable.From(Runtime.Start).CallDeferred();
        PanelHost.Start("UnlimitedOffline",Key.F6);
    }
}
