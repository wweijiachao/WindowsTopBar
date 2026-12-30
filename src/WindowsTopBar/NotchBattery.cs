using System.Globalization;

namespace WindowsTopBar;

internal sealed class NotchBattery() : NotchComponent("battery", NotchSide.Right, 0, 56, "NotchBatteryTemplate")
{
    public override double CenterShift => 29;
    public override double EntryOffset => Content is NotchBatteryStatus { Percentage: 100 }
        ? 26 + 2 * (1 - Opacity) : base.EntryOffset;
}

internal sealed record NotchBatteryStatus(int Percentage, BatteryWarning Warning)
{
    public bool Charging { get; init; }
    public string BatteryText => Percentage.ToString(CultureInfo.InvariantCulture) + "%";
    public double BatteryFillWidth => Percentage * 0.145;
}
