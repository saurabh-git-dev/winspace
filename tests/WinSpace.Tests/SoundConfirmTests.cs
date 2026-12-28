using System.Text.Json;
using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class SoundConfirmTests
{
    [Fact]
    public void Asking_before_sound_is_on_by_default()
    {
        Assert.True(new RecordingConfig().ConfirmSound);
    }

    [Fact]
    public void Old_settings_without_it_ask()
    {
        var back = JsonSerializer.Deserialize<AppConfig>("""{ "recording": { "microphone": false } }""", ConfigStore.Options)!;
        Assert.True(back.Recording.ConfirmSound);
    }

    [Fact]
    public void Turning_it_off_is_saved()
    {
        var c = new AppConfig();
        c.Recording.ConfirmSound = false;
        var back = JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(c, ConfigStore.Options), ConfigStore.Options)!;
        Assert.False(back.Recording.ConfirmSound);
    }
}
