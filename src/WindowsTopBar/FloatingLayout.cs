namespace WindowsTopBar;

// Coordinates are physical pixels. WPF supplies the natural content width in DIP.
internal readonly record struct FloatingLayout(
    int X, int Y, int Width, int Height, bool OpensLeft, int VisiblePins, bool ShowBattery)
{
    public const double HubSize = 36;
    public const double ToggleWidth = 22;
    public const double BatteryWidth = 54;
    public const double PinWidth = 33;

    public static int HubGroupWidth(uint dpi) => (int)Math.Ceiling((HubSize + ToggleWidth) * dpi / 96d);

    // The adjacent hub and toggle already round up at fractional DPI.
    public static int BatteryPixels(uint dpi) => (int)Math.Floor(BatteryWidth * dpi / 96d);

    public static int DraggedHubX(int left, int right, uint dpi, bool stripOnLeft, bool batteryVisible) =>
        stripOnLeft ? right - HubGroupWidth(dpi) : left + (batteryVisible ? BatteryPixels(dpi) : 0);

    public static FloatingLayout Calculate(FloatingPosition? saved, int left, int top, int right, int bottom,
        uint dpi, bool showToggle, bool expanded, double contentWidth, int pinCount,
        bool hasBattery = false, bool batteryWarning = false)
    {
        var scale = dpi / 96d;
        var hub = (int)Math.Round(HubSize * scale);
        var anchor = FloatingPosition.Place(saved, hub, hub, left, top, right, bottom);
        var showBattery = hasBattery && (expanded || batteryWarning);
        var batteryPixels = hasBattery ? BatteryPixels(dpi) : 0;
        var groupLeft = Math.Max(left, anchor.X - batteryPixels);
        // Predict the same direction on hover, even if the battery is still hidden.
        var fixedWidth = HubSize + ToggleWidth + contentWidth + (hasBattery ? BatteryWidth : 0);
        var desired = (fixedWidth + pinCount * PinWidth) * scale;
        var availableRight = right - groupLeft;
        var opensLeft = desired > availableRight && anchor.X + hub - left > availableRight;
        if (!expanded)
        {
            var compactWidth = Math.Min(right - left, (showToggle ? HubGroupWidth(dpi) : hub)
                + (showBattery ? batteryPixels : 0));
            var compactX = Math.Min(showBattery ? groupLeft : anchor.X, right - compactWidth);
            return new(compactX, anchor.Y, compactWidth, hub, showToggle && opensLeft, 0, showBattery);
        }

        // Keep the toggle to the right of the hub even when the strip opens left.
        var groupRight = Math.Min(right, anchor.X + HubGroupWidth(dpi));
        var available = opensLeft ? groupRight - left : availableRight;
        var visiblePins = Math.Clamp((int)Math.Floor((available / scale - fixedWidth) / PinWidth), 0, pinCount);

        // If even the fixed controls do not fit on one side, shift the strip temporarily.
        // The persisted anchor still belongs to the collapsed hub.
        var widthDip = fixedWidth + visiblePins * PinWidth;
        var width = Math.Min(right - left, (int)Math.Ceiling(widthDip * scale));
        var x = opensLeft ? groupRight - width : groupLeft;
        return new(Math.Clamp(x, left, right - width), anchor.Y, width, hub, opensLeft, visiblePins, showBattery);
    }
}
