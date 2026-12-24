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
}
