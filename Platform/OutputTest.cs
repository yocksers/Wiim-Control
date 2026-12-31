using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WiimControl;

static class OutputTest
{
    private const int Rate = 48000;
    private const double Level = 0.05;
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(1.4);
    private static readonly TimeSpan Tail = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(6);

    internal static async Task<bool> PlayAsync(string outputId, double level = Level)
    {
        string file = LocalTempFile.Write(new MemoryStream(Sound(level)), "audio/wav");
        try
        {
#if WINDOWS
            return await PlayWindowsAsync(file, outputId);
#else
            if (OperatingSystem.IsMacOS()) return await PlayMacAsync(file, outputId);
            return OperatingSystem.IsLinux() && await PlayLinuxAsync(file, outputId);
#endif
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Test sound", ex);
            return false;
        }
        finally { LocalTempFile.Delete(file); }
    }

    internal static byte[] Sound(double level)
    {
        int frames = (int)(Rate * Length.TotalSeconds);
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + frames * 4);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(Rate);
        w.Write(Rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(frames * 4);
        for (int i = 0; i < frames; i++)
        {
            double time = (double)i / Rate, first = Note(time, 523.25), second = Note(time - 0.35, 783.99);
            short sample = (short)Math.Round((first + second) / 2 * Math.Clamp(level, 0, 1) * short.MaxValue);
            w.Write(sample);
            w.Write(sample);
        }
        return stream.ToArray();
    }

    private static double Note(double time, double frequency)
    {
        if (time <= 0) return 0;
        double fade = Math.Min(1, time / 0.02) * Math.Exp(-time * 4) * Math.Clamp((Length.TotalSeconds - 0.35 - time) / 0.1, 0, 1);
        return Math.Sin(2 * Math.PI * frequency * time) * fade;
    }

#if WINDOWS
    private static async Task<bool> PlayWindowsAsync(string file, string outputId)
    {
        const string RenderInterface = "{e6327cad-dcec-4949-ae8a-991e976a79d2}";
        var device = await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync($@"\\?\SWD#MMDEVAPI#{outputId}#{RenderInterface}");
        if (device == null) return false;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var player = new Windows.Media.Playback.MediaPlayer { AutoPlay = false, AudioDevice = device };
        player.CommandManager.IsEnabled = false;
        player.MediaEnded += (_, _) => done.TrySetResult(true);
        player.MediaFailed += (_, _) => done.TrySetResult(false);
        using var source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(file));
        player.Source = source;
        player.Play();
        bool played = await Task.WhenAny(done.Task, Task.Delay(Longest)) == done.Task && await done.Task;
        if (played) await Task.Delay(Tail);
        player.Source = null;
        return played;
    }
#else
    private static async Task<bool> PlayLinuxAsync(string file, string outputId)
    {
        var start = new ProcessStartInfo("paplay") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--device=" + outputId);
        start.ArgumentList.Add(file);
        using var process = Process.Start(start);
        if (process == null) return false;
        _ = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(Longest);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill();
            return false;
        }
        return process.ExitCode == 0;
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjC)] private static extern nint objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC)] private static extern nint sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector, nint argument);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector, nint first, byte second);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint SendText(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte SendBool(nint receiver, nint selector);

    private static nint Text(string text) => SendText(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), text);

    [SupportedOSPlatform("macos")]
    private static async Task<bool> PlayMacAsync(string file, string outputId)
    {
        nint sound = Send(Send(objc_getClass("NSSound"), sel_registerName("alloc")), sel_registerName("initWithContentsOfFile:byReference:"), Text(file), 0);
        if (sound == 0) return false;
        try
        {
            Send(sound, sel_registerName("setPlaybackDeviceIdentifier:"), Text(outputId));
            if (SendBool(sound, sel_registerName("play")) == 0) return false;
            await Task.Delay(Length + Tail);
            Send(sound, sel_registerName("stop"));
            return true;
        }
        finally { Send(sound, sel_registerName("release")); }
    }
#endif
}
