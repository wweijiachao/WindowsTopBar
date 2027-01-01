using System.Windows;

namespace WindowsTopBar;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // The hook runs in a short-lived process, before WPF creates any application or window.
        if (args is ["--codex-hook"])
            CodexHook.Forward();
        else
            App.Main();
    }
}

public partial class App : Application
{
}
