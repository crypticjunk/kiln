// SPDX-License-Identifier: MIT
using Kiln.FakeUi;
using Xunit;

#pragma warning disable KILNX033

namespace Kiln.EquipmentStripTests;

[Collection(UiSerial.Name)]
public sealed class StripTests
{
    [Fact]
    public void AConfirmedCharacterVisitLosesItsWindowAndInputWhenTheManagerTakesOver()
    {
        var backend = Backend.Current;
        var reader = EquipmentPanel.CharacterTab;
        var support = EquipmentPanel.ManagerSupport;
        var changed = PlayerStorageMirror.SheetChanged;
        try
        {
            FakeUiTable.Install();
            Backend.Current = new HudReflectionBackend(new FakeUiTable.Backend(), FakeHudTypes.Default);
            UiNative.ResetForTests();
            PlayerStorageMirror.ResetForTests();
            PlayerStorageMirror.SheetChanged = EquipmentPanel.SheetChanged;
            EquipmentPanel.ManagerSupport = true;
            EquipmentPanel.CharacterTab = () => (7, 42);
            var screen = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.Character, Frame = 42 };
            var sheet = new EquipmentSheet(2, 1,
                [new("test:light", "Lantern", "Accessories", new(11), default, 0, 0)], [], ItemsStatus.Done);
            PlayerStorageMirror.ReceiveSheet(sheet);
            EquipmentPanel.Tick(screen);
            var visit = Assert.IsType<EquipmentPanel.Visit>(EquipmentPanel.Current);
            visit.Input(PadButtons.None, false);
            visit.Input(PadButtons.RightStick, false);
            Assert.Equal(1u, EquipmentPanel.Capture);
            using (var manager = new EquipmentManager(() => 0, _ => { }))
            {
                manager.Install();
                Assert.Equal(0u, EquipmentPanel.Capture);
                Assert.Equal(0u, EquipmentPanel.Demand);
                Assert.False(EquipmentPanel.TryPick(visit, sheet, 0, -1, screen, true));
                var ui = new UiDraw { Frame = new UiNative.Frame { Width = 1920, Height = 1080, DpiScale = 1 } };
                FakeUiTable.Texts.Clear();
                // All seven opening HUDs can lead to Character without changing their HUD enum.
                foreach (var hud in new[] { HudScreen.Backpack, HudScreen.Character, HudScreen.PlayerCrafting,
                    HudScreen.Map, HudScreen.Journal, HudScreen.SkillTree, HudScreen.Social,
                    HudScreen.InGameMenu, HudScreen.InGame })
                {
                    EquipmentPanel.Tick(screen with { Hud = hud });
                    EquipmentPanel.Draw(ui);
                    Assert.Null(EquipmentPanel.Current);
                    Assert.Equal(0u, EquipmentPanel.Demand);
                    Assert.Equal(0u, EquipmentPanel.Capture);
                }
                EquipmentOverlay.Draw(ui); // No Play host or reservation is installed.
                Assert.Empty(FakeUiTable.Texts);
                Assert.Same(sheet, PlayerStorageMirror.Sheet);
                EquipmentPanel.ManagerSupport = false;
                EquipmentPanel.Tick(screen);
                var fallback = Assert.IsType<EquipmentPanel.Visit>(EquipmentPanel.Current);
                Assert.NotSame(visit, fallback);
                Assert.False(fallback.Focused);
                Assert.Equal(1u, EquipmentPanel.Demand);
                EquipmentPanel.ManagerSupport = true;
                EquipmentPanel.Tick(screen);
                Assert.Null(EquipmentPanel.Current);
            }
            EquipmentPanel.Tick(screen);
            Assert.Equal(1u, EquipmentPanel.Demand);
        }
        finally
        {
            EquipmentPanel.Tick(GameScreen.None);
            EquipmentPanel.CharacterTab = reader;
            EquipmentPanel.ManagerSupport = support;
            PlayerStorageMirror.ResetForTests();
            PlayerStorageMirror.SheetChanged = changed;
            UiNative.ResetForTests();
            Backend.Current = backend;
            FakeUiTable.Free();
        }
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1200)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    [InlineData(3840, 2160)]
    [InlineData(5120, 1440)]
    public void SuppliedClearanceContainsBothRowsAndTheFullHoverTarget(int width, int height)
    {
        foreach (float dpi in new[] { 1f, 1.5f, 2f })
        foreach (float scale in new[] { .8f, 1f, 1.25f })
        foreach (bool pad in new[] { false, true })
        foreach (bool longer in new[] { false, true })
        foreach (bool inset in new[] { false, true })
        {
            // Simulated measurements only. No client header proportions are assumed.
            float s = dpi * scale, text = s * (longer ? 1.35f : 1);
            float right = width - (inset ? 43 : 8), top = inset ? 8 : 0;
            var room = new EquipmentStrip.Reservation(right - 410 * s, right, top, top + 104 * s);
            var label = ((longer ? 235 : 120) * text, 24 * text);
            var hint = ((pad ? 68 : 82) * text, (pad ? 26 : 16) * text);
            var p = Assert.IsType<EquipmentLauncher.Placement>(EquipmentStrip.Layout(width, height, room, s, label, hint));
            var b = p.Bounds;
            Assert.True(b.X > room.NextPromptRight && b.Right < right && b.Y > top && b.Bottom < room.DividerY);
            Assert.True(p.Stacked && p.Key.Bottom < p.Caption.Y);
            Assert.True(p.Caption.W >= label.Item1 && p.Caption.H >= label.Item2);
            Assert.True(p.Key.W >= hint.Item1 && p.Key.H >= hint.Item2);
            foreach (var part in new[] { p.Key, p.Caption })
                Assert.True(part.X > b.X && part.Y > b.Y && part.Right < b.Right && part.Bottom < b.Bottom);
            Assert.False(b.Contains(b.Right, b.Y));
            Assert.False(b.Contains(b.X, b.Bottom));
        }
    }

    [Fact]
    public void RespectLabelAlignmentAndWithdrawWhenAnotherControlTakesTheSpace()
    {
        static EquipmentLauncher.Placement? Resolve(EquipmentStrip.Reservation area) =>
            EquipmentStrip.Layout(1920, 1080, area, 1, (120, 22), (72, 16));
        var room = new EquipmentStrip.Reservation(1560, 1850, 0, 84, 56);
        var p = Assert.IsType<EquipmentLauncher.Placement>(Resolve(room));
        Assert.Equal(56f, p.Caption.Y + p.Caption.H / 2);
        Assert.Null(Resolve(room with { NextPromptRight = 1730 }));
        Assert.Null(Resolve(room with { LabelCenterY = 14 }));
        Assert.Null(Resolve(room with { LabelCenterY = float.NaN }));
        Assert.Null(Resolve(room with { SafeRight = 1950 }));
        Assert.Null(Resolve(room with { DividerY = 24 }));
        Assert.Null(Resolve(default));
    }
}
