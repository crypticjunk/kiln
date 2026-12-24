// SPDX-License-Identifier: MIT
// MapCustomPins (since 1.0, experimental KILNX002): custom pin kind registration, readback, mod unload cleanup,
// late calls, player place/edit/remove, per-character atomic JSON persistence with .prev recovery, mod-removed
// fallback preservation (player pins never lost), hit testing, MapMenu integration, and click-to-edit.
using System.Numerics;
using Kiln;
using Kiln.TestKit;
using Xunit;

#pragma warning disable KILNX002

namespace MapTests;

public sealed class MapCustomPinsTests : MapTestBase, IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kiln-custom-pins-").FullName;
    private readonly List<ModContext> _mods = [];
    private readonly List<MapCustomPin> _synced = [];
    private readonly List<string> _removedMarkers = [];
    private string? _charKey = "11111111222233334444555555555555";

    public MapCustomPinsTests()
    {
        MapCustomPinStore.ResetForTests();
        MapRuntime.IsClientOverride = () => true;
        MapCustomPinStore.DirectoryOverride = _dir;
        MapCustomPinStore.CharacterKeyOverride = () => _charKey;
        MapCustomPinStore.SyncMarkerOverride = p => _synced.Add(p);
        MapCustomPinStore.RemoveMarkerOverride = id => _removedMarkers.Add(id);
        MapCustomPinStore.ClearMarkersOverride = () => _synced.Clear();
    }

    public new void Dispose()
    {
        foreach (var m in _mods) m.Retire();
        MapCustomPinStore.ResetForTests();
        base.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* temp */ }
    }

    private ModContext Mod(string id, ulong owner)
    {
        var mod = HostAccess.CreateContext(new ModInfo(id, id, "1.0.0", _dir), owner, _dir);
        _mods.Add(mod);
        return mod;
    }

    private static T As<T>(ModContext? mod, Func<T> fn)
    {
        var prev = ModContext.CurrentMod;
        var prevCaller = MapMenuModel.TestCaller;
        MapMenuModel.TestCaller = null;
        ModContext.CurrentMod = mod;
        try { return fn(); }
        finally
        {
            ModContext.CurrentMod = prev;
            MapMenuModel.TestCaller = prevCaller;
        }
    }

    private static readonly MarkerIcon Chest = new(0xffe5e444u);
    private static readonly WorldPosition Spot = new(3670, 820, 1500);

    [Fact]
    public void Register_readback_place_edit_remove_and_events_work_end_to_end()
    {
        var mod = Mod("herbalist", 501);
        var events = new List<MapCustomPinChangedEvent>();
        As(mod, () => { MapCustomPins.Changed += events.Add; return 0; });

        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
        using var reg = As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("herb", "Herb Spot", Chest)
        {
            IconPng = png,
            DefaultRgba = 0x99d999ffu,
            ShowOnCompass = true,
        }));

        Assert.True(MapCustomPins.Available);
        Assert.Equal(_charKey, MapCustomPins.ActiveCharacter);
        var kind = MapCustomPins.FindKind("herbalist", "herb");
        Assert.NotNull(kind);
        Assert.Equal(("herbalist:herb", "Herb Spot", Chest, 0x99d999ffu, true, false, true),
            (kind.FullId, kind.DisplayName, kind.FallbackIcon, kind.DefaultRgba, kind.ShowOnCompass, kind.ShowInWorld, kind.HasCustomIcon));
        Assert.Single(MapCustomPins.Kinds);

        var pin = MapCustomPins.Place(kind, Spot, "Saffron patch");
        Assert.Equal("Saffron patch", pin.DisplayName);
        Assert.Equal(pin, MapCustomPins.Get(pin.Id));
        Assert.Single(MapCustomPins.Pins);
        Assert.Contains(_synced, p => p.Id == pin.Id);

        var edited = MapCustomPins.Update(pin.Id, note: "Saffron + Chamomile", rgba: 0x9a732bffu, showInWorld: true);
        Assert.NotNull(edited);
        Assert.Equal(("Saffron + Chamomile", 0x9a732bffu, true, true),
            (edited.Note, edited.Rgba, edited.ShowOnCompass, edited.ShowInWorld));
        Assert.Equal(edited, MapCustomPins.Get(pin.Id));

        Assert.True(MapCustomPins.Remove(pin.Id));
        Assert.Null(MapCustomPins.Get(pin.Id));
        Assert.Empty(MapCustomPins.Pins);
        Assert.Contains(pin.Id, _removedMarkers);
        Assert.Equal([MapCustomPinChangeKind.Loaded, MapCustomPinChangeKind.Added, MapCustomPinChangeKind.Updated, MapCustomPinChangeKind.Removed],
            events.Select(e => e.Kind));
    }

    [Fact]
    public void Pins_persist_per_character_and_never_disappear_when_mod_is_removed()
    {
        var mod = Mod("cartographer", 502);
        var reg = As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("cave", "Hidden Cave", Chest)
        {
            IconPng = [0x89, 0x50, 0x4E, 0x47],
            DefaultRgba = 0x66ccccffu,
        }));
        var kind = MapCustomPins.FindKind("cartographer", "cave")!;
        var p1 = MapCustomPins.Place(kind, Spot, "Amber vein");
        var p2 = MapCustomPins.Place(kind, new WorldPosition(4000, 810, 1600), "");
        Assert.Equal("Hidden Cave", p2.DisplayName);  // empty note falls back to KindDisplayName, never empty

        // Switch to a second character: isolated pin set!
        _charKey = "aaaaaaaabbbbccccddddeeeeeeeeeeee";
        Assert.Empty(MapCustomPins.Pins);
        var otherPin = MapCustomPins.Place(kind, new WorldPosition(1000, 500, 1000), "Alt camp");
        Assert.Single(MapCustomPins.Pins);

        // Unload/remove the mod AND simulate a fresh game session on the first character without the mod loaded!
        reg.Dispose();
        mod.Retire();
        Assert.Empty(MapCustomPins.Kinds);

        _charKey = "11111111222233334444555555555555";
        var reloaded = MapCustomPins.Pins;
        Assert.Equal(2, reloaded.Count);
        Assert.Contains(reloaded, p => p.Id == p1.Id && p.Note == "Amber vein" && p.FallbackIcon == Chest && p.KindDisplayName == "Hidden Cave");
        Assert.Contains(reloaded, p => p.Id == p2.Id && p.DisplayName == "Hidden Cave");
        // Player can STILL edit and remove pins after the defining mod is gone!
        var updated = MapCustomPins.Update(p1.Id, note: "Still editable without mod");
        Assert.NotNull(updated);
        Assert.Equal("Still editable without mod", updated.Note);
        Assert.True(MapCustomPins.Remove(p2.Id));
        Assert.Single(MapCustomPins.Pins);

        // Second character still has its own pin untouched
        _charKey = "aaaaaaaabbbbccccddddeeeeeeeeeeee";
        Assert.Equal(otherPin.Id, Assert.Single(MapCustomPins.Pins).Id);
    }

    [Fact]
    public void Corrupt_file_falls_back_to_prev_backup_without_losing_pins()
    {
        var mod = Mod("backup.mod", 503);
        using var reg = As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("ruin", "Ruin", Chest)));
        var kind = MapCustomPins.FindKind("backup.mod", "ruin")!;
        var p1 = MapCustomPins.Place(kind, Spot, "First");
        var p2 = MapCustomPins.Place(kind, Spot with { X = 3700 }, "Second");  // writes p1 into .prev, p1+p2 into main
        var path = MapCustomPinStore.PathOf(_charKey!);
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(path + ".prev"));

        // Corrupt the main file and switch characters back to force reload
        File.WriteAllText(path, "{broken json!!!");
        var origKey = _charKey;
        _charKey = null;
        _ = MapCustomPins.Pins;
        _charKey = origKey;
        var recovered = MapCustomPins.Pins;
        Assert.Contains(recovered, p => p.Id == p1.Id && p.Note == "First");
        Assert.NotEqual(p2.Id, recovered[0].Id);  // .prev held the last good commit before p2
    }

    [Fact]
    public void Menu_and_click_integration_offer_place_edit_remove_and_hit_test()
    {
        var mod = Mod("map.ui", 504);
        using var reg = As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("shrine", "Shrine", Chest)));
        var kind = MapCustomPins.FindKind("map.ui", "shrine")!;
        var view = ViewOf(Data());

        // Right-click on empty ground builds "Place custom pin" submenu with the registered kind
        var groundClick = new MapClick(MapButton.Right, KeyMods.None, new Vector2(500, 500), Spot, null, view);
        var groundMenu = MapMenuModel.Build(groundClick);
        var placeRow = Assert.Single(groundMenu, i => i.Label == "Place custom pin");
        Assert.Contains(placeRow.Children, c => c.Label == "Shrine");

        // Place a pin at Spot and hit-test at its projected screen pixel
        var pin = MapCustomPins.Place(kind, Spot, "Ancient Shrine");
        var px = view.WorldToScreen(Spot);
        Assert.Equal(pin.Id, MapCustomPinUi.HitTest(view, px)?.Id);

        // Right-click on the pin builds Edit & Remove rows
        var pinClick = new MapClick(MapButton.Right, KeyMods.None, px, Spot, null, view);
        var pinMenu = MapMenuModel.Build(pinClick);
        Assert.Contains(pinMenu, i => i.Label.StartsWith("Edit pin", StringComparison.Ordinal));
        Assert.Contains(pinMenu, i => i.Label.StartsWith("Remove pin", StringComparison.Ordinal));

        // OpenEditWindow opens editor model cleanly even without live UI overlay
        Assert.True(MapCustomPins.OpenEditWindow(pin.Id));
        Assert.True(MapCustomPinUi.IsEditorOpen);
        MapCustomPinUi.CloseWindow();
        Assert.False(MapCustomPinUi.IsEditorOpen);
    }

    [Fact]
    public void Validation_and_late_calls_are_enforced()
    {
        var mod = Mod("validate.mod", 505);
        Assert.Throws<ArgumentNullException>(() => As(mod, () => MapCustomPins.RegisterKind(null!)));
        Assert.Throws<ArgumentException>(() => As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("bad id", "Name", Chest))));
        Assert.Throws<ArgumentException>(() => As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("ok", "   ", Chest))));
        Assert.Throws<ArgumentException>(() => As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("ok", "Name", MarkerIcon.None))));
        Assert.Throws<ArgumentException>(() => As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("ok", "Name", Chest) { IconPng = [] })));
        Assert.Throws<ArgumentException>(() => As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("ok", "Name", Chest) { IconPath = "does-not-exist.png" })));

        using var reg = As(mod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("ok", "Valid", Chest)));
        var kind = MapCustomPins.FindKind("validate.mod", "ok")!;
        Assert.Throws<ArgumentException>(() => MapCustomPins.Place(kind, new WorldPosition(99999, 0, 0)));
        Assert.Throws<ArgumentException>(() => MapCustomPins.Place(kind, Spot, new string('x', MapCustomPins.MaxNoteBytes + 1)));

        // Dedicated server / no active character refuses Place cleanly
        _charKey = null;
        Assert.Throws<InvalidOperationException>(() => MapCustomPins.Place(kind, Spot));
        Assert.False(MapCustomPins.OpenCreateWindow(kind, Spot));

        // Late call registers nothing
        var lateMod = Mod("late.pin", 506);
        var prevCaller = MapMenuModel.TestCaller;
        MapMenuModel.TestCaller = null;
        try
        {
            LateCalls.LateCall(lateMod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("late", "Late", Chest)).Dispose(),
                () => $"kinds={MapCustomPins.Kinds.Count}",
                LateCallShapes.OnTick | LateCallShapes.DeadOnWorker,
                e => e is InvalidOperationException && e.Message.Contains("is unloading", StringComparison.Ordinal));
            LateCalls.LateCall(lateMod, () => MapCustomPins.RegisterKind(new MapCustomPinKindSpec("late", "Late", Chest)).Dispose(),
                () => $"kinds={MapCustomPins.Kinds.Count}",
                LateCallShapes.NullUnderFlow, static _ => false);
        }
        finally { MapMenuModel.TestCaller = prevCaller; }
        Assert.Null(MapCustomPins.FindKind("late.pin", "late"));
    }

    [Fact]
    public void HasSavedFilesOnDisk_detects_saved_pin_files_for_auto_load_without_mod()
    {
        Assert.False(MapCustomPinStore.HasSavedFilesOnDisk());
        MapMenuModel.TestCaller = ("mod.map", "Map Mod");
        using var reg = MapCustomPins.RegisterKind(new MapCustomPinKindSpec("herb", "Herb", Chest));
        MapCustomPins.Place(MapCustomPins.FindKind("mod.map", "herb")!, new WorldPosition(1, 2, 3), "Keep me");
        Assert.True(MapCustomPinStore.HasSavedFilesOnDisk());
    }
}
