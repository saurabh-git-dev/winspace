using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class RecordingAudioTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Clock_counts_from_start_and_skips_pauses()
    {
        var c = new RecordingClock(S(100));
        Assert.Equal(S(0), c.Now(S(99))); // before the start: zero
        Assert.Equal(S(5), c.Now(S(105)));
        c.Pause(S(105));
        Assert.True(c.IsPaused);
        Assert.Equal(S(5), c.Now(S(110))); // stands still while paused
        c.Pause(S(108)); // a second pause press changes nothing
        c.Resume(S(112));
        Assert.False(c.IsPaused);
        Assert.Equal(S(6), c.Now(S(113)));
        c.Resume(S(120)); // resume when not paused changes nothing
        Assert.Equal(S(13), c.Now(S(120)));
    }

    [Fact]
    public void Chunks_are_due_a_little_behind_real_time()
    {
        Assert.False(RecordingAudio.ChunkDue(0, TimeSpan.FromMilliseconds(70)));
        Assert.True(RecordingAudio.ChunkDue(0, TimeSpan.FromMilliseconds(80)));
        Assert.False(RecordingAudio.ChunkDue(RecordingAudio.SampleRate, S(1.07)));
        Assert.True(RecordingAudio.ChunkDue(RecordingAudio.SampleRate, S(1.09)));
        Assert.Equal(S(1), RecordingAudio.TimeOf(48_000));
    }

    [Fact]
    public void Pcm_conversion_clips_loud_mixes()
    {
        var bytes = new byte[8];
        RecordingAudio.ToPcm16(new[] { 0f, 1f, -1.7f, 0.5f }, bytes);
        short At(int i) => (short)(bytes[i * 2] | bytes[i * 2 + 1] << 8);
        Assert.Equal(0, At(0));
        Assert.Equal(32767, At(1));
        Assert.Equal(-32768, At(2));
        Assert.Equal(16384, At(3));
    }

    [Fact]
    public void Ring_mixes_sources_and_fills_gaps_with_silence()
    {
        var mic = new AudioRing();
        var speakers = new AudioRing();
        mic.Write(new[] { 0.25f, 0.25f, 0.25f, 0.25f });
        speakers.Write(new[] { 0.5f, -0.5f });
        var mix = new float[4];
        mic.MixInto(mix);
        speakers.MixInto(mix);
        Assert.Equal(new[] { 0.75f, -0.25f, 0.25f, 0.25f }, mix);
        Assert.Equal(0, mic.Count);
    }

    [Fact]
    public void Ring_drops_old_sound_when_far_behind()
    {
        var ring = new AudioRing(seconds: 2, maxLag: 0.25);
        var second = new float[RecordingAudio.SampleRate * RecordingAudio.Channels];
        Array.Fill(second, 0.1f);
        ring.Write(second); // a full second waiting
        var mix = new float[RecordingAudio.ChunkFrames * RecordingAudio.Channels];
        ring.MixInto(mix);
        // Only a quarter second may stay waiting after the read.
        Assert.Equal((int)(0.25 * RecordingAudio.SampleRate) * RecordingAudio.Channels, ring.Count);
        Assert.Equal(0.1f, mix[^1]);
    }

    [Fact]
    public void Ring_overwrites_oldest_when_full_and_clears()
    {
        var ring = new AudioRing(seconds: 0.001, maxLag: 1); // 48 frames, 96 samples
        ring.WriteSilence(90);
        ring.Write(Enumerable.Repeat(1f, 20).ToArray());
        Assert.Equal(96, ring.Count);
        ring.Clear();
        Assert.Equal(0, ring.Count);
    }
}
