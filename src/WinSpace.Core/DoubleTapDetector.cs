namespace WinSpace.Core;

/// <summary>
/// Spots a double tap of one modifier (e.g. Ctrl, Ctrl) from raw key events.
/// A tap is a press and release of the key with nothing else in between, held briefly.
/// Any other key resets it, so Ctrl+C, Ctrl+V and similar never count.
/// </summary>
public sealed class DoubleTapDetector
{
    public const int DefaultMaxHoldMs = 300;
    public const int DefaultMaxGapMs = 350;

    private readonly HashSet<uint> _keys;
    private readonly int _maxHoldMs;
    private readonly int _maxGapMs;

    private bool _down;
    private long _downAt;
    private long? _firstTapUpAt;

    public DoubleTapDetector(IEnumerable<uint> keys, int maxHoldMs = DefaultMaxHoldMs, int maxGapMs = DefaultMaxGapMs)
    {
        _keys = new HashSet<uint>(keys);
        _maxHoldMs = maxHoldMs;
        _maxGapMs = maxGapMs;
    }

    /// <summary>Virtual-key codes the low-level keyboard hook reports for each setting value.</summary>
    public static uint[] KeysFor(string? setting) => (setting ?? "").Trim().ToLowerInvariant() switch
    {
        "ctrl" or "control" => new uint[] { 0xA2, 0xA3 }, // left and right Ctrl
        "leftctrl" => new uint[] { 0xA2 },
        "leftalt" or "alt" => new uint[] { 0xA4 },       // left Alt only (right Alt is AltGr on some layouts)
        "shift" => new uint[] { 0xA0, 0xA1 },
        _ => Array.Empty<uint>(),                        // "Off"
    };

    public static bool IsValidSetting(string? setting) =>
        KeysFor(setting).Length > 0 || string.Equals(setting?.Trim(), "Off", StringComparison.OrdinalIgnoreCase);

    /// <summary>Feeds one key event. Returns true when it completes a double tap.</summary>
    public bool OnKey(uint vk, bool isDown, long timeMs)
    {
        if (!_keys.Contains(vk))
        {
            if (isDown) Reset(); // any other key cancels
            return false;
        }

        if (isDown)
        {
            if (_down) return false; // auto-repeat while held
            _down = true;
            _downAt = timeMs;
            if (_firstTapUpAt is { } firstUp && timeMs - firstUp > _maxGapMs) _firstTapUpAt = null;
            return false;
        }

        if (!_down) return false; // release without a press we saw
        _down = false;

        if (timeMs - _downAt > _maxHoldMs)
        {
            _firstTapUpAt = null; // held too long: not a tap
            return false;
        }

        if (_firstTapUpAt is null)
        {
            _firstTapUpAt = timeMs;
            return false;
        }

        _firstTapUpAt = null;
        return true;
    }

    public void Reset()
    {
        _down = false;
        _firstTapUpAt = null;
    }
}
