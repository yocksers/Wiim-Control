using System.Globalization;
using System.Text.Json;

namespace WiimControl;

enum ConnectionVerdict { Ready, NeedsImprovement, Weak, NoSpeakers, Failed }

sealed record WeakSpeaker(string Name, int Rssi);

sealed record ConnectionCheckResult(ConnectionVerdict Verdict, int SuggestedMs, int? NetworkType, double LossPercent, double RoundTripMs,
    double JitterMs, List<WeakSpeaker> WeakSpeakers, List<TestedDevice>? Devices = null);

sealed record TestedDevice(string Name, double LossPercent, double RoundTripMs, double JitterMs);

sealed partial class WiimController
{
    private const int ConnectionTestSeconds = 10;
    private const int WeakRssi = -70;
    private const int UnstableDelayMs = 150;
    private static readonly TimeSpan ConnectionPollEvery = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ConnectionPollLongest = TimeSpan.FromSeconds(45);
    private static readonly string[] TestRunningStates = ["running", "testing", "busy", "start", "started"];

    internal async Task<ConnectionCheckResult> RunConnectionCheckAsync(string hostIp, IReadOnlyList<(string Ip, string Name)> speakers,
        CancellationToken token = default)
    {
        string? started = await SendToDeviceAsync(hostIp, $"multiroom:NameGroupPingTest:{{\"duration\":{ConnectionTestSeconds}}}").ConfigureAwait(false);
        if (started == null) return Failed();
        if (started.Contains("no_target", StringComparison.OrdinalIgnoreCase)) return Failed(ConnectionVerdict.NoSpeakers);
        if (started.Contains("Failed", StringComparison.OrdinalIgnoreCase) || started.Contains("unknown command", StringComparison.OrdinalIgnoreCase)) return Failed();

        var startedAt = DateTime.UtcNow;
        await Task.Delay(TimeSpan.FromSeconds(ConnectionTestSeconds), token).ConfigureAwait(false);
        JsonElement? result = null;
        while (DateTime.UtcNow - startedAt < ConnectionPollLongest && !token.IsCancellationRequested)
        {
            if (ReadPingResult(await SendToDeviceAsync(hostIp, "multiroom:GetNameGroupPingTestResult").ConfigureAwait(false)) is { } done)
            {
                result = done;
                break;
            }
            await Task.Delay(ConnectionPollEvery, token).ConfigureAwait(false);
        }
        if (result is not { } r) return Failed();

        var lead = Prop(r, "leadtime_suggestion");
        int suggested = int.TryParse(Prop(lead, "ultra_low_ms").ToString(), out int ms) ? ms : -1;
        int? networkType = int.TryParse(Prop(lead, "network_type").ToString(), out int type) ? type : null;
        double Number(string name) => double.TryParse(Prop(r, name).ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

        var weak = new List<WeakSpeaker>();
        foreach (var (ip, name) in speakers)
            if (int.TryParse(JsonField(await SendToDeviceAsync(ip, "getStatusEx").ConfigureAwait(false), "RSSI"), out int rssi) && rssi < WeakRssi && rssi != 0)
                weak.Add(new WeakSpeaker(name, rssi));

        var verdict = weak.Count > 0 ? ConnectionVerdict.Weak
            : suggested < 0 || suggested >= UnstableDelayMs ? ConnectionVerdict.NeedsImprovement
            : ConnectionVerdict.Ready;
        return new ConnectionCheckResult(verdict, suggested, networkType, Number("loss_rate_percent"), Number("avg_rtt_ms"), Number("max_jitter_ms"), weak,
            TestedDevices(r, speakers));

        static ConnectionCheckResult Failed(ConnectionVerdict verdict = ConnectionVerdict.Failed) => new(verdict, -1, null, 0, 0, 0, []);
    }

    internal static List<TestedDevice> TestedDevices(JsonElement result, IReadOnlyList<(string Ip, string Name)> speakers)
    {
        var list = Prop(result, "slave_list");
        if (list.ValueKind != JsonValueKind.Array) return [];
        return list.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object).Select(s =>
        {
            double Number(string name) => double.TryParse(Prop(s, name).ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
            string ip = Prop(s, "ip").ToString();
            string name = speakers.FirstOrDefault(d => d.Ip == ip).Name ?? Prop(s, "name").ToString();
            return new TestedDevice(name, Number("loss_rate_percent"), Number("avg_rtt_ms"), Number("max_jitter_ms"));
        }).ToList();
    }

    private static JsonElement? ReadPingResult(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? string.Empty);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string state = Prop(root, "state").ToString();
            if (TestRunningStates.Contains(state, StringComparer.OrdinalIgnoreCase)) return null;
            if (Prop(root, "result_generate_time").ToString().Length == 0) return null;
            return root.Clone();
        }
        catch (JsonException) { return null; }
    }

    internal async Task<List<GroupDelay>> GetTvDelaysAsync(string hostIp) =>
        (ParseGroupDelays(await SendToDeviceAsync(hostIp, "multiroom:get_source_cache_time").ConfigureAwait(false)) ?? [])
            .Where(d => d.Input.Equals("HDMI", StringComparison.OrdinalIgnoreCase) || d.Input.Equals("optical", StringComparison.OrdinalIgnoreCase)).ToList();
}
