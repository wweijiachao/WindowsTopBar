namespace WindowsTopBar;

// Coordinates are physical pixels. WPF supplies the natural content width in DIP.
internal readonly record struct FloatingLayout(
    int X, int Y, int Width, int Height, bool OpensLeft, int VisiblePins)
{
    public const double HubSize = 36;
    public const double ToggleWidth = 22;
    public const double PinWidth = 33;

    public static int HubGroupWidth(uint dpi) => (int)Math.Ceiling((HubSize + ToggleWidth) * dpi / 96d);

    public static FloatingLayout Calculate(FloatingPosition? saved, int left, int top, int right, int bottom,
        uint dpi, bool showToggle, bool expanded, double contentWidth, int pinCount)
    {
        var scale = dpi / 96d;
        var hub = (int)Math.Round(HubSize * scale);
        var anchor = FloatingPosition.Place(saved, hub, hub, left, top, right, bottom);
        if (!showToggle && !expanded)
            return new(anchor.X, anchor.Y, hub, hub, false, 0);

        var availableRight = right - anchor.X;
        var availableLeft = anchor.X + hub - left;
        var fixedWidth = HubSize + ToggleWidth + contentWidth;
        var desired = (fixedWidth + pinCount * PinWidth) * scale;
        var opensLeft = desired > availableRight && availableLeft > availableRight;
        // Keep the toggle to the right of the hub even when the strip opens left.
        var groupRight = Math.Min(right, anchor.X + HubGroupWidth(dpi));
        var available = opensLeft ? groupRight - left : availableRight;
        var visiblePins = expanded
            ? Math.Clamp((int)Math.Floor((available / scale - fixedWidth) / PinWidth), 0, pinCount)
            : 0;

        // If even the fixed controls do not fit on one side, shift the strip temporarily.
        // The persisted anchor still belongs to the collapsed hub.
        var widthDip = expanded ? fixedWidth + visiblePins * PinWidth : HubSize + ToggleWidth;
        var width = Math.Min(right - left, (int)Math.Ceiling(widthDip * scale));
        var x = opensLeft ? groupRight - width : anchor.X;
        return new(Math.Clamp(x, left, right - width), anchor.Y, width, hub, opensLeft, visiblePins);
    }
}
