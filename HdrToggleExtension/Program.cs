using Microsoft.CommandPalette.Extensions;
using Shmuelie.WinRTServer;
using Shmuelie.WinRTServer.CsWinRT;

namespace HdrToggleExtension;

public static class Program
{
    [MTAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "-RegisterProcessAsComServer", StringComparison.OrdinalIgnoreCase))
        {
            using ManualResetEvent extensionDisposedEvent = new(false);
            ComServer server = new();

            HdrToggleExtension extensionInstance = new(extensionDisposedEvent);
            server.RegisterClass<HdrToggleExtension, IExtension>(() => extensionInstance);
            server.Start();

            extensionDisposedEvent.WaitOne();
            server.Stop();
            server.UnsafeDispose();
        }
        else
        {
            Console.WriteLine("HdrToggleExtension is a PowerToys Command Palette extension and must be launched via COM activation.");
        }
    }
}
