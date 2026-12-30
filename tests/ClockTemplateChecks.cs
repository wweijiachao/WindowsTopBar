#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;

internal static class ClockTemplateChecks
{
    // Measure only the isolated template in memory. No Window, HWND or power queries.
    [STAThread]
    public static void Main(string[] args)
    {
        var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var floating = assembly.GetType("WindowsTopBar.FloatingWindow", true)!;
        var faceType = floating.GetNestedType("ClockFace", BindingFlags.NonPublic)!;
        var warningType = assembly.GetType("WindowsTopBar.BatteryWarning", true)!;
        object Face(int? percent, string warning) =>
            Activator.CreateInstance(faceType, "14:06", percent, Enum.Parse(warningType, warning))!;

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var xml = XDocument.Load("src/WindowsTopBar/MainWindow.xaml").Descendants()
            .Single(element => (string?)element.Attribute(x + "Key") == "TopClockTemplate");
        xml.Attribute(x + "Key")!.Remove();
        xml.SetAttributeValue(XNamespace.Xmlns + "x", x.NamespaceName);
        var template = (DataTemplate)XamlReader.Parse(xml.ToString());
        var create = floating.GetMethod("CreateClockPresenter", BindingFlags.Static | BindingFlags.NonPublic)!;
        var presenter = (ContentPresenter)create.Invoke(null, [template, Face(null, "None")])!;

        Check(null);
        presenter.Content = Face(17, "Low");
        Check(17);
        presenter.Content = Face(5, "Critical");
        Check(5);
        presenter.Content = Face(null, "None");
        Check(null);
        Console.WriteLine("Clock battery visibility and percentage checks passed.");

        void Check(int? percent)
        {
            var size = new Size(percent.HasValue ? 144 : 88, 24);
            presenter.Measure(size);
            presenter.Arrange(new Rect(size));
            var panel = (StackPanel)template.FindName("NotchBattery", presenter);
            var label = panel.Children.OfType<TextBlock>().Single();
            if (panel.Visibility != (percent.HasValue ? Visibility.Visible : Visibility.Collapsed) ||
                (percent.HasValue && (label.Text != $"{percent}%" || label.ActualWidth <= 0 ||
                    panel.Children.OfType<Canvas>().Single().ActualWidth <= 0)))
                throw new InvalidOperationException($"Unexpected battery display at {percent}%.");
        }
    }
}
