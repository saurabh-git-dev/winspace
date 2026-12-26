namespace WinSpace.Core;

/// <summary>
/// The recording's own clock: time since recording started, not counting pauses.
/// Times are whatever the caller measures with (the recorder uses the same clock as screen frames).
/// </summary>
public sealed class RecordingClock
{
    private TimeSpan _start;
    private TimeSpan _pausedTotal;
    private TimeSpan? _pausedAt;

    public RecordingClock(TimeSpan start) => _start = start;

    public bool IsPaused => _pausedAt is not null;

    /// <summary>Recording time at <paramref name="now"/>; stands still while paused.</summary>
    public TimeSpan Now(TimeSpan now)
    {
        var t = (_pausedAt ?? now) - _start - _pausedTotal;
        return t < TimeSpan.Zero ? TimeSpan.Zero : t;
    }

    public void Pause(TimeSpan now) => _pausedAt ??= now;

    public void Resume(TimeSpan now)
    {
        if (_pausedAt is not { } at) return;
        _pausedTotal += now - at;
        _pausedAt = null;
    }
}

/// <summary>Numbers for the recording's sound: 48 kHz stereo, sent to the encoder in 20 ms pieces.</summary>
public static class RecordingAudio
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;
    public const int ChunkFrames = SampleRate / 50; // 20 ms

    /// <summary>Sound is sent a little behind real time so both sources have delivered it.</summary>
    public static readonly TimeSpan Latency = TimeSpan.FromMilliseconds(60);

    public static TimeSpan TimeOf(long frames) => TimeSpan.FromTicks(frames * TimeSpan.TicksPerSecond / SampleRate);

    /// <summary>Whether the next 20 ms piece is due, given how much sound has been sent and the recording time.</summary>
    public static bool ChunkDue(long framesSent, TimeSpan recordingTime) =>
        TimeOf(framesSent + ChunkFrames) <= recordingTime - Latency;

    /// <summary>Float samples (-1…1, mixed sources may go past) to 16-bit PCM, clipped.</summary>
    public static void ToPcm16(ReadOnlySpan<float> samples, Span<byte> output)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            var v = (short)Math.Clamp((int)MathF.Round(samples[i] * 32767f), short.MinValue, short.MaxValue);
            output[i * 2] = (byte)v;
            output[i * 2 + 1] = (byte)(v >> 8);
        }
    }
}

/// <summary>
/// Sound waiting to be mixed: one per source (microphone, speakers). The capture thread writes, the mixer reads.
/// If the mixer falls behind, the oldest sound is dropped so the source stays in step with the video.
/// </summary>
public sealed class AudioRing
{
    private readonly float[] _buffer;
    private readonly int _maxLagSamples;
    private readonly object _lock = new();
    private int _read;
    private int _count;

    /// <param name="seconds">How much sound it can hold.</param>
    /// <param name="maxLag">More than this waiting is dropped down to it.</param>
    public AudioRing(double seconds = 2, double maxLag = 0.25)
    {
        _buffer = new float[(int)(seconds * RecordingAudio.SampleRate) * RecordingAudio.Channels];
        _maxLagSamples = (int)(maxLag * RecordingAudio.SampleRate) * RecordingAudio.Channels;
    }

    public int Count { get { lock (_lock) return _count; } }

    public void Write(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            foreach (var s in samples)
            {
                var write = (_read + _count) % _buffer.Length;
                _buffer[write] = s;
                if (_count < _buffer.Length) _count++;
                else _read = (_read + 1) % _buffer.Length; // full: overwrite the oldest
            }
        }
    }

    /// <summary>Writes this many samples of silence (a source said "nothing playing").</summary>
    public void WriteSilence(int samples)
    {
        Span<float> zeros = stackalloc float[256];
        while (samples > 0)
        {
            var n = Math.Min(samples, zeros.Length);
            Write(zeros[..n]);
            samples -= n;
        }
    }

    /// <summary>Adds up to <paramref name="mix"/>.Length samples into <paramref name="mix"/>; missing sound counts as silence.</summary>
    public void MixInto(Span<float> mix)
    {
        lock (_lock)
        {
            // Behind by too much: skip ahead so sound doesn't drift from the picture.
            var excess = _count - mix.Length - _maxLagSamples;
            if (excess > 0)
            {
                excess -= excess % RecordingAudio.Channels;
                _read = (_read + excess) % _buffer.Length;
                _count -= excess;
            }
            var n = Math.Min(mix.Length, _count);
            for (var i = 0; i < n; i++)
                mix[i] += _buffer[(_read + i) % _buffer.Length];
            _read = (_read + n) % _buffer.Length;
            _count -= n;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _read = 0;
            _count = 0;
        }
    }
}
