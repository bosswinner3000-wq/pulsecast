using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio.Tests;

/// <summary>Shared setup for the tests carried over from the retired WinForms app.</summary>
internal static class Ported
{
    public static void Run(Action<Rig> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        test(rig);
    });

    // Client area of an 880x640 window.
    public static void Layout(MainWindow w, double width = 864, double height = 600)
    {
        for (var i = 0; i < 2; i++)
        {
            Rig.Pump();
            w.Root.Measure(new Size(width, height));
            w.Root.Arrange(new Rect(0, 0, width, height));
            w.Root.UpdateLayout();
        }
    }

    public static Rect Bounds(MainWindow w, FrameworkElement e) =>
        e.TransformToAncestor(w.Root).TransformBounds(new Rect(e.RenderSize));

    public static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    public static CheckBox Check(MainWindow w, string label) =>
        Descendants(w.Root).OfType<CheckBox>().Single(c => Equals(c.Content, label));

    public static void Close(ShellViewModel vm, MainWindow w)
    {
        w.Close();
        Rig.Wait(vm.ShutdownAsync());
        Rig.Pump();
    }

    public static StreamService WithCameras(CameraDeviceHub hub) =>
        new(_ => throw new InvalidOperationException("This test must not launch FFmpeg."), hub);

    public static void Refresh(CameraDeviceHub hub)
    {
        Rig.Wait(Task.Run(hub.Refresh));
        Rig.Pump();
    }

    public static int UseRemote(Rig rig)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        rig.Advanced = new AdvancedHost { RemoteBindAddress = "127.0.0.1", RemotePort = port, Copy = _ => true, LoadLicenses = () => null };
        return port;
    }
}
