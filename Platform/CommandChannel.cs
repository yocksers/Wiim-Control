using System.IO.Pipes;

namespace WiimControl;

static class CommandChannel
{
    private static readonly string PipeName = $"WiimControl.{Environment.UserName}";
    internal const char Separator = '\u001f';
    internal const string StatusCommand = "status";
    private static readonly TimeSpan ReplyWait = TimeSpan.FromSeconds(8);

    private static readonly Dictionary<string, string> Flags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["--volume-up"] = "vol++",
        ["--volume-down"] = "vol--",
        ["--mute"] = "mute",
        ["--play-pause"] = "playpause",
        ["--next"] = "next",
        ["--previous"] = "prev",
        ["--stop"] = "stop",
        ["--settings"] = "show",
        ["--dynamic-eq"] = "dynamic-eq",
        ["--standby"] = "standby",
        ["--wake"] = "wake",
        ["--mini-player"] = "mini-player",
        ["--big-player"] = "big-player",
        ["--status"] = StatusCommand
    };

    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        ["--device"] = "device",
        ["--volume"] = "volume",
        ["--preset"] = "preset",
        ["--input"] = "input",
        ["--sleep"] = "sleep",
        ["--eq"] = "eq"
    };

    public static string? ParseCommand(string[] args)
    {
        var parts = new List<string>();
        bool action = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            int equals = arg.IndexOf('=');
            string name = equals > 0 ? arg[..equals] : arg;
            if (Flags.TryGetValue(name, out var flag) && equals < 0)
            {
                parts.Add(flag);
                action = true;
                continue;
            }
            if (!Values.TryGetValue(name, out var key)) continue;
            string? value = equals > 0 ? arg[(equals + 1)..] : i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
            if (value == null) continue;
            parts.Add($"{key}={value.Trim().Trim('"')}");
            if (key != "device") action = true;
        }
        return action ? string.Join(Separator, parts) : null;
    }

    public static bool WantsReply(string command) => command.Split(Separator).Contains(StatusCommand);

    public static bool Send(string command) => Exchange(command, wantReply: false, out _);

    public static bool Ask(string command, out string reply) => Exchange(command, wantReply: true, out reply);

    private static bool Exchange(string command, bool wantReply, out string reply)
    {
        reply = string.Empty;
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            client.Connect(1000);
            using var writer = new StreamWriter(client, leaveOpen: true);
            writer.WriteLine(command);
            writer.Flush();
            if (!wantReply) return true;
            using var reader = new StreamReader(client);
            var read = reader.ReadToEndAsync();
            if (!read.Wait(ReplyWait)) return true;
            reply = read.Result;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void StartServer(Func<string, Task<string?>> onCommand, CancellationToken token)
    {
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, leaveOpen: true);
                    if (await reader.ReadLineAsync(token) is not { Length: > 0 } line) continue;
                    string? reply = await onCommand(line.Trim());
                    if (reply == null) continue;
                    await using var writer = new StreamWriter(server, leaveOpen: true);
                    await writer.WriteAsync(reply.AsMemory(), token);
                    await writer.FlushAsync(token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception)
                {
                    await Task.Delay(500, CancellationToken.None);
                }
            }
        }, token);
    }
}
