namespace WiimControl;

sealed record ComputerTrack(string Key, string Title, string Artist, string Album, bool Playing, int PositionMs, int DurationMs,
    DateTime PositionAt, string ArtUrl, byte[]? Art, bool? Shuffle = null, int? Repeat = null)
{
    public bool HasLoop => Shuffle != null && Repeat != null;
}

interface IComputerPlayback : IDisposable
{
    Task<ComputerTrack?> ReadAsync(Func<string, bool>? accepts = null);

    Task<bool> ControlAsync(string action);

    Task<bool> SeekAsync(int positionMs);

    Task<bool> SetLoopAsync(bool shuffle, int repeat) => Task.FromResult(false);

    string? Problem => null;
}
