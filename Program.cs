using Avalonia;
using Avalonia.Media;

namespace WiimControl;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write("Fatal", e.ExceptionObject as Exception);

        if (CommandChannel.ParseCommand(args) is { } command)
        {
            bool wantsReply = CommandChannel.WantsReply(command);
            if (wantsReply || OperatingSystem.IsWindows()) UseParentConsole();
            string reply = string.Empty;
            bool sent = wantsReply ? CommandChannel.Ask(command, out reply) : CommandChannel.Send(command);
            if (!sent)
            {
                Console.Error.WriteLine("Wiim Control isn't running.");
                return 1;
            }
            if (reply.Length > 0) Console.Out.Write(reply);
            Console.Out.Flush();
            return reply.StartsWith("error", StringComparison.Ordinal) ? 1 : 0;
        }

        using var mutex = new Mutex(false, "Local\\WiimControl.SingleInstance");
        bool owned;
        try { owned = mutex.WaitOne(args.Contains("--restart") ? TimeSpan.FromSeconds(15) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned)
        {
            if (!args.Contains(AutoStart.MinimizedArgument)) CommandChannel.Send("show");
            return 0;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    private static void UseParentConsole()
    {
        if (!OperatingSystem.IsWindows() || Console.IsOutputRedirected || !AttachConsole(-1)) return;
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect();
        if (LinuxSession.NativeWayland) builder = builder.UseWayland();
        return builder
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            .With(new Avalonia.Rendering.Composition.CompositionOptions { UseRegionDirtyRectClipping = WiimController.DrewOnCpuLastTime() ? true : null })
            .LogToTrace();
    }
}
