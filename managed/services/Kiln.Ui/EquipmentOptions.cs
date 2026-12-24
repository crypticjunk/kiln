// SPDX-License-Identifier: MIT


namespace Kiln;

// Use the same startup snapshot for both services.
internal static class EquipmentOptions
{
    internal static readonly bool Enabled = PlayerLook.Read(PlayerLook.KilnJson).EquipmentManager;

    internal sealed record Settings(bool Enabled = true, float OffsetX = 0, float OffsetY = 0,
        float Scale = 1, bool ShowBinding = true, bool Compact = false);
    internal static readonly Settings Overlay = new();
    internal static bool OverlayEnabled => Enabled;
}
