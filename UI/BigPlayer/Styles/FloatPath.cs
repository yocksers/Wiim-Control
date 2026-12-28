namespace WiimControl;

internal readonly record struct FloatPath(double From, double To, double ChangedAt)
{
    internal const double Period = 7;
    internal const double LaneDelay = 0.9;
    internal const double RiseSeconds = 2.5;
    internal const double SettleSeconds = 1.8;

    internal static readonly FloatPath Resting = new(0, 0, double.NegativeInfinity);

    internal double Seconds => To > From ? RiseSeconds : SettleSeconds;

    internal double EndsAt => ChangedAt + Seconds;

    internal double Level(double time)
    {
        double part = Math.Clamp((time - ChangedAt) / Seconds, 0, 1);
        return From + (To - From) * part * part * (3 - 2 * part);
    }

    internal double Height(double time, int lane) => Level(time) * Math.Sin(2 * Math.PI * (time - lane * LaneDelay) / Period);

    internal FloatPath Toward(double level, double time) => new(Level(time), level, time);
}
