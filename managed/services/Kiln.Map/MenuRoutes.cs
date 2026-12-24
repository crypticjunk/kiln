// SPDX-License-Identifier: MIT
// Gameplay can open the stock menu. The expanded overlay may only switch
// tabs in its existing session and generation.
namespace Kiln;

internal static class MenuRoutes
{
    private static EquipmentManager? _manager;

    internal static unsafe void Start()
    {
        try
        {
            if (_manager != null || !Client.Available || !Client.IsClient || !EquipmentOptions.Enabled) return;
            using var scope = MapRuntime.AsKiln();
            if (RunningGame.BuildName != "game build 27410447" || !Ui.Available || !UiNative.HasGameUi ||
                !EquipmentManager.WheelSupported || MapNative.T2 == null)
            {
                MapCalls.Log(LogLevel.Warn, "Equipment manager unavailable on this client. Using Character.");
                return;
            }
            var manager = new EquipmentManager(() => HudFrame(Client.ClientWorldSession),
                (page, world) => _ = Request(page, world));
            manager.Install();
            _manager = manager;
            var context = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(MenuRoutes).Assembly);
            if (context != null) context.Unloading += static _ => Shutdown();
            if (EquipmentOptions.OverlayEnabled)
            {
                EquipmentOverlayHost.Install(MapRuntime.OverlayMenu, route: OverlayRoute);
                MapCalls.Log(LogLevel.Info, "Equipment header registered for the native menu.");
            }
            MapCalls.Log(LogLevel.Info, "Integrated Equipment registered for gameplay entry.");
        }
        catch (Exception e) { MapCalls.Log(LogLevel.Warn, $"Equipment manager unavailable: {e.Message}"); }
    }

    // A hosted world can stop while the same game and runtime remain alive.
    // Only release the process-lifetime registration with the owning assembly.
    internal static void Shutdown()
    {
        try
        {
            try { EquipmentOverlayHost.Shutdown(); }
            finally { Interlocked.Exchange(ref _manager, null)?.Dispose(); }
        }
        catch (Exception e) { MapCalls.Log(LogLevel.Warn, $"Equipment teardown: {e.Message}"); }
    }

    // This method is called on the game thread. The completion only logs.
    internal static async Task Request(NavigationPage page, uint world)
    {
        var target = Target(page);
        if (target == MapMenuTab.None) return;
        try
        {
            // OpenMenu's public convenience overload uses session zero (whatever world is
            // live when Kiln acts). Bind this one-shot handoff to the validated HUD instead.
            if (PlayableHud(world) is not { } hud) return;
            var result = await MapControl.Run(MapOperation.OpenMenu, new MapScreen(hud.Session, 0),
                MapScreenKind.MenuTab, target);
            MapCalls.Log(result.Ok ? LogLevel.Info : LogLevel.Warn, $"Equipment handoff {target}: {result}");
        }
        catch (Exception e) { MapCalls.Log(LogLevel.Warn, $"Equipment handoff failed: {e.Message}"); }
    }

    internal static MapMenuTab Target(NavigationPage page) => page switch
    {
        NavigationPage.World => MapMenuTab.Map,
        NavigationPage.Journal => MapMenuTab.Journal,
        NavigationPage.Crafting => MapMenuTab.Crafting,
        NavigationPage.Backpack => MapMenuTab.Inventory,
        NavigationPage.Character => MapMenuTab.Character,
        NavigationPage.Skills => MapMenuTab.Skills,
        _ => MapMenuTab.None
    };

    // A query is draw-safe. For a dispatch the caller has revalidated focus,
    // capture, the HUD, popup and world on the client thread. Match the exact
    // selected tab and publication once more before handing off to kiln.map.
    internal static bool OverlayRoute(NavigationPage page, EquipmentOverlayHost.Menu expected, bool dispatch)
    {
        var target = Target(page);
        if (target == MapMenuTab.None || expected.World == 0 || expected.Generation == 0 || expected.Frame == 0 ||
            EquipmentOverlayHost.IsOrigin(page, expected.Tab) ||
            MapNative.ReadState(out _) is not { } state || !state.Has(MapNative.OpSwitchTab) ||
            MapRuntime.OverlayMenuFrom(state) != expected) return false;
        if (!dispatch) return true;
        using var scope = MapRuntime.AsKiln();
        var result = Map.SwitchTab(target, new MapScreen(expected.World, expected.Generation));
        _ = ObserveSwitch(target, result);
        // Synchronous refusal (unsupported, wrong thread, full queue) must
        // not masquerade as an accepted request. Never wait on a UI thread.
        return !result.IsCompleted || (result.IsCompletedSuccessfully && result.GetAwaiter().GetResult().Ok);
    }

    private static async Task ObserveSwitch(MapMenuTab target, Task<MapControlResult> request)
    {
        try
        {
            var result = await request;
            MapCalls.Log(result.Ok ? LogLevel.Info : LogLevel.Warn, $"Equipment tab {target}: {result}");
        }
        catch (Exception e) { MapCalls.Log(LogLevel.Warn, $"Equipment tab {target} ended: {e.GetType().Name}"); }
    }

    internal static ulong HudFrame(uint world) => PlayableHud(world)?.Frame ?? 0;

    private static MapStateData? PlayableHud(uint world) =>
        MapNative.ReadState(out _) is { Menu: false, Open: false, Closing: false, KilnClosing: false,
            Screen: MapNative.ScreenNone, Tab: 0, Frame: > 0, Session: > 0, Pending: 0 } state &&
        state.Session == world && (state.Flags & MapNative.StateInGame) != 0 && state.Has(MapNative.OpOpenMenu) ? state : null;
}
