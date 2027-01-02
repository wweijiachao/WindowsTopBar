using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowsTopBar;

internal static class CodexCli
{
    private const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
    private const int InsufficientBuffer = 122;

    public static string? Find()
    {
        // A sign-in task does not inherit the PATH additions made by the Codex desktop app.
        var desktop = FindDesktopCli();
        if (desktop != null) return desktop;
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory)) continue;
            var path = Path.Combine(directory, "codex.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static string? FindDesktopCli()
    {
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(Family, ref count, null, ref length, 0) != InsufficientBuffer ||
            count == 0 || length == 0) return null;
        var names = new nint[count];
        var buffer = Marshal.AllocHGlobal(checked((int)length * sizeof(char)));
        try
        {
            if (GetPackagesByPackageFamily(Family, ref count, names, ref length, buffer) != 0) return null;
            for (int i = 0; i < count; i++)
            {
                var name = Marshal.PtrToStringUni(names[i]);
                uint size = 0;
                if (name == null || GetPackagePathByFullName(name, ref size, null) != InsufficientBuffer) continue;
                var root = new StringBuilder((int)size);
                if (GetPackagePathByFullName(name, ref size, root) != 0) continue;
                var path = Path.Combine(root.ToString(), "app", "resources", "codex.exe");
                if (File.Exists(path)) return path;
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count,
        [Out] nint[]? names, ref uint length, nint buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagePathByFullName(string name, ref uint length, StringBuilder? path);
}
