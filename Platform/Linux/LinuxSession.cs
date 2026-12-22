namespace WiimControl;

static class LinuxSession
{
    private static string Variable(Func<string, string?> env, string name) => env(name)?.Trim() ?? string.Empty;

    internal static bool IsWayland(Func<string, string?> env) =>
        Variable(env, "WAYLAND_DISPLAY").Length > 0 || Variable(env, "XDG_SESSION_TYPE").Equals("wayland", StringComparison.OrdinalIgnoreCase);

    internal static bool HasXWayland(Func<string, string?> env) => Variable(env, "DISPLAY").Length > 0;

    internal static bool NeedsNativeWayland(Func<string, string?> env) =>
        Variable(env, "WAYLAND_DISPLAY").Length > 0 && !HasXWayland(env);

    internal static bool IsGnome(Func<string, string?> env) =>
        Variable(env, "XDG_CURRENT_DESKTOP").Split(':').Any(part => part.Trim().Equals("GNOME", StringComparison.OrdinalIgnoreCase));

    internal static bool NeedsOwnTitleBar(Func<string, string?> env) => NeedsNativeWayland(env) && IsGnome(env);

    internal static bool NativeWayland => OperatingSystem.IsLinux() && NeedsNativeWayland(Environment.GetEnvironmentVariable);

    internal static bool OwnTitleBar => OperatingSystem.IsLinux() && NeedsOwnTitleBar(Environment.GetEnvironmentVariable);
}
