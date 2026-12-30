using System.Runtime.InteropServices;
using System.Text;

namespace WindowsTopBar;

internal enum BatteryWarning { None, Low, Critical }

internal readonly record struct BatteryStatus(int? Percentage, bool Charging, bool HasBattery,
    bool? OnBattery, string? RemainingTime)
{
    public double Progress => Percentage.GetValueOrDefault() / 100d;

    public BatteryWarning Warning(bool enabled, int low, int critical)
    {
        if (!enabled || !HasBattery || OnBattery != true || Charging || Percentage is not int value ||
            value < 0 || value > low) return BatteryWarning.None;
        return value <= critical ? BatteryWarning.Critical : BatteryWarning.Low;
    }
}

internal sealed class BatteryPin
{
    private bool _sawExternalPower;
    public bool Active { get; private set; }

    public void Update(BatteryStatus battery, bool toggle)
    {
        if (toggle)
        {
            Active = !Active && battery.Percentage.HasValue;
            _sawExternalPower = false;
        }

        // Charging can stop at the protection limit while AC is still connected.
        if (!Active) return;
        if (battery.OnBattery == false) _sawExternalPower = true;
        if (!battery.HasBattery || (_sawExternalPower && battery.OnBattery == true))
            Active = false;
    }
}

internal static class SystemStatus
{
    public static BatteryStatus ReadBattery()
    {
        if (!GetSystemPowerStatus(out var status))
        {
            return new(null, false, true, null, null);
        }

        bool? onBattery = status.AcLineStatus switch { 0 => true, 1 => false, _ => null };
        if (status.BatteryFlags == 255) return new(null, false, true, onBattery, null);
        return new(status.Percentage <= 100 ? status.Percentage : null,
            (status.BatteryFlags & 8) != 0, (status.BatteryFlags & 128) == 0, onBattery,
            FormatBatteryRemainingTime(status.AcLineStatus, status.BatteryFlags, status.BatteryLifeTime));
    }

    private static string? FormatBatteryRemainingTime(byte acLineStatus, byte batteryFlags, uint seconds)
    {
        // Only show estimates when explicitly on battery; ignore stale values on AC or unknown power state.
        if (acLineStatus != 0 || batteryFlags == 255 || (batteryFlags & (8 | 128)) != 0 || seconds == uint.MaxValue)
        {
            return null;
        }

        var hours = seconds / 3600;
        var minutes = seconds / 60 % 60;
        return (hours, minutes) switch
        {
            (0, 0) => "不足 1 分钟",
            (0, _) => $"{minutes} 分钟",
            (_, 0) => $"{hours} 小时",
            _ => $"{hours} 小时 {minutes} 分钟"
        };
    }

    public static (bool? Connected, string? Ssid) ReadWifi()
    {
        if (WlanOpenHandle(2, 0, out _, out var client) != 0)
        {
            return (null, null);
        }

        try
        {
            if (WlanEnumInterfaces(client, 0, out var list) != 0)
            {
                return (null, null);
            }

            try
            {
                var count = Marshal.ReadInt32(list);
                var size = Marshal.SizeOf<WlanInterface>();
                var connected = false;
                for (var index = 0; index < count; index++)
                {
                    var adapter = Marshal.PtrToStructure<WlanInterface>(list + 8 + index * size);
                    if (adapter.State == 1) // wlan_interface_state_connected
                    {
                        connected = true;
                        var ssid = ReadConnectedSsid(client, adapter.Id);
                        if (ssid is not null)
                        {
                            return (true, ssid);
                        }
                    }
                }

                return (connected, null);
            }
            finally
            {
                WlanFreeMemory(list);
            }
        }
        finally
        {
            WlanCloseHandle(client, 0);
        }
    }

    private static string? ReadConnectedSsid(nint client, Guid adapter)
    {
        const uint currentConnection = 7;
        if (WlanQueryInterface(client, in adapter, currentConnection, 0, out var size, out var data, 0) != 0)
        {
            return null;
        }

        try
        {
            if (data == 0 || size < Marshal.SizeOf<WlanConnectionSsid>())
            {
                return null;
            }

            var connection = Marshal.PtrToStructure<WlanConnectionSsid>(data);
            return connection.SsidLength is > 0 and <= 32
                ? Encoding.UTF8.GetString(connection.Ssid, 0, (int)connection.SsidLength)
                : null;
        }
        finally
        {
            WlanFreeMemory(data);
        }
    }

    // Prefix of WLAN_CONNECTION_ATTRIBUTES through the association's DOT11_SSID.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanConnectionSsid
    {
        public int State, ConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string ProfileName;
        public uint SsidLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Ssid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus, BatteryFlags, Percentage, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanInterface
    {
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Description;
        public int State;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanOpenHandle(uint version, nint reserved, out uint negotiatedVersion, out nint client);

    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanEnumInterfaces(nint client, nint reserved, out nint list);

    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanQueryInterface(nint client, in Guid adapter, uint operation, nint reserved,
        out uint size, out nint data, nint opcodeType);

    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern void WlanFreeMemory(nint memory);

    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanCloseHandle(nint client, nint reserved);
}
