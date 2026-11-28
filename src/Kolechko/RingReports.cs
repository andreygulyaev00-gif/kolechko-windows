namespace Kolechko;

// JX-11 reports recorded in both its Consumer and touchscreen modes.
// Windows pads variable-size reports to a collection's maximum report length.
internal sealed class RingReports
{
    private string? arrow;
    private bool center, touching, roundOnly;
    private int startX, startY, lastX, lastY;
    private long started;
    private int? wheelY;
    private bool wheelColumn;
    private int lastSwipeY;

    public string? Decode(ReadOnlySpan<byte> p, long t)
    {
        if (p.Length < 3) return null;
        if (p[0] == 2)
        {
            string? a = p[1] == 0 ? p[2] switch { 0x40 => "left", 0x80 => "right", _ => null } : null;
            var previous = arrow;
            arrow = a;
            return a == previous ? null : a;
        }
        if (p[0] == 3)
        {
            bool down = p[1] == 0xea && p[2] == 0;
            bool first = down && !center;
            center = down;
            return first ? "center" : null;
        }
        if (p[0] != 1 || p.Length < 5) return null;
        int x = p[2] | ((p[3] & 15) << 8), y = (p[3] >> 4) | (p[4] << 4);
        if (p[1] == 0x0f)
        {
            touching = false;
            int? delta = y - wheelY;
            // Measured steps were +20 and -30. Ignore small jitter so repeated
            // samples cannot page twice, and rebase at discontinuities/wraps.
            if (delta is > -10 and < 10) return null;
            wheelY = y;
            if (delta is null or < -64 or > 64) return null;
            return delta > 0 ? "wheelUp" : "wheelDown";
        }
        wheelY = null;
        bool round = x == 500 && y == 400;
        if (p[1] == 7)
        {
            if (!touching)
            {
                startX = x;
                startY = y;
                started = t;
                roundOnly = true;
                wheelColumn = x == 500 && y is > 0 and < 1200;
            }
            touching = true;
            roundOnly &= round;
            lastX = x;
            lastY = y;
            // A wheel notch in touchscreen mode follows x=500 and may end
            // with a synthetic jump to 0 or 1200 just before release.
            wheelColumn &= x == 500;
            if (wheelColumn && y is > 0 and < 1200) lastSwipeY = y;
            return null;
        }
        if (!touching) return null;
        touching = false;
        if (p[1] is not (0 or 2)) return null;
        if (roundOnly && round && p[1] == 0 && t - started <= 450) return "round";
        if (t - started > 1500) return null;
        int wheelTravel = lastSwipeY - startY;
        if (wheelColumn && x == 500 && Math.Abs(wheelTravel) >= 120)
            return wheelTravel > 0 ? "wheelUp" : "wheelDown";
        int dx = lastX - startX, dy = lastY - startY;
        return Math.Abs(dx) >= 180 && Math.Abs(dx) > 2 * Math.Abs(dy) ?
            (dx < 0 ? "right" : "left") : null;
    }
}
