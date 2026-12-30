using System.Globalization;
using System.Windows.Media;

namespace WindowsTopBar;

internal sealed class NotchBattery() : NotchComponent("battery", NotchSide.Right, 0, 56, "NotchBatteryTemplate")
{
    public override double CenterShift => 29;
    public override double EntryOffset => Content is NotchBatteryStatus { Percentage: 100 }
        ? 26 + 2 * (1 - Opacity) : base.EntryOffset;
}

internal sealed record NotchBatteryStatus(int Percentage, BatteryWarning Warning)
{
    private static readonly Brush Low = WarningBrush(255, 180, 84);
    private static readonly Brush Critical = WarningBrush(255, 122, 122);
    private static readonly Brush Normal = WarningBrush(212, 212, 212);
    private static readonly Brush ChargingColor = WarningBrush(100, 215, 143);
    public bool Charging { get; init; }
    public string BatteryText => Percentage.ToString(CultureInfo.InvariantCulture) + "%";
    public double BatteryFillWidth => Percentage * 0.145;
    public Brush BatteryBrush => Warning switch
    {
        BatteryWarning.Critical => Critical,
        BatteryWarning.Low => Low,
        _ => Charging ? ChargingColor : Normal
    };

    private static Brush WarningBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
