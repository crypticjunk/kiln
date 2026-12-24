// SPDX-License-Identifier: MIT
using Box = Kiln.EquipmentLauncher.Box;
using Placement = Kiln.EquipmentLauncher.Placement;

namespace Kiln;

// Historical geometry fixture for comparison with the independent launcher.
// Play does not publish these measurements. No client code uses this model.
internal static class EquipmentStrip
{
    internal readonly record struct Reservation(float NextPromptRight, float SafeRight, float Top, float DividerY,
        float? LabelCenterY = null);

    // Use the very same rectangle for hover, the press and its release. A single
    // two-line arrangement keeps the prompt above the caption on both devices.
    internal static Placement? Layout(float width, float height, Reservation area, float scale,
        (float Width, float Height) label, (float Width, float Height) key)
    {
        if (!(float.IsFinite(width) && float.IsFinite(height) && width > 0 && height > 0 &&
              area.NextPromptRight > 0 && area.SafeRight <= width && area.SafeRight > area.NextPromptRight &&
              area.Top >= 0 && area.DividerY <= height && area.DividerY > area.Top &&
              float.IsFinite(scale) && scale > 0 && label.Width > 0 && label.Height > 0 &&
              key.Width > 0 && key.Height > 0)) return null;
        float u = MathF.Max(1, scale);
        float left = MathF.Ceiling(area.NextPromptRight + 10 * u);
        float right = MathF.Floor(area.SafeRight - 4 * u);
        float top = MathF.Ceiling(area.Top + 2 * u);
        float bottom = MathF.Floor(area.DividerY - 3 * u);
        float lw = MathF.Ceiling(label.Width), lh = MathF.Ceiling(label.Height);
        float kw = MathF.Ceiling(key.Width + 10 * u), kh = MathF.Ceiling(key.Height + 3 * u);
        float gap = MathF.Ceiling(3 * u);
        float w = MathF.Ceiling(MathF.Max(lw, kw) + 16 * u);
        float h = kh + gap + lh;
        if (!(w <= right - left && h + 2 * gap <= bottom - top)) return null;
        float x = right - w;
        float y = area.LabelCenterY is { } cy
            ? MathF.Round(cy - lh / 2 - gap - kh)
            : MathF.Round((top + bottom - h) / 2);
        if (!(y >= top + gap && y + h <= bottom - gap)) return null;
        var bounds = new Box(x, top, w, bottom - top);
        var badge = new Box(MathF.Round(x + (w - kw) / 2), y, kw, kh);
        var caption = new Box(MathF.Round(x + (w - lw) / 2), y + kh + gap, lw, lh);
        return new Placement(bounds, caption, badge, true);
    }
}
