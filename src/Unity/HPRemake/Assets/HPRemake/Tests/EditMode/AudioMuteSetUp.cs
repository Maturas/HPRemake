using HPRemake.Content;
using NUnit.Framework;

// Not the original (tooling, owner rule 2026-11-13): editor test runs make no sound. A set-up fixture outside any
// namespace runs once around every test of this assembly (HPRemake.Tests.EditMode); players get the same with -mute.
[SetUpFixture]
public sealed class HPRemakeEditModeAudioMuteSetUp
{
    bool _was;

    [OneTimeSetUp]
    public void Mute() { _was = AudioMute.Muted; AudioMute.SetMuted(true); }

    [OneTimeTearDown]
    public void Restore() => AudioMute.SetMuted(_was);
}

namespace HPRemake.Tests
{
    /// <summary>The mute switch: the settings' master volume is kept, the listener stays at 0 while muted.</summary>
    public sealed class AudioMuteTests
    {
        [Test]
        public void Muted_HoldsTheListenerAtZero_AndKeepsTheMasterVolume()
        {
            float master = AudioMute.Master;
            try
            {
                Assert.That(AudioMute.Muted, "editor test runs are muted (set-up fixture)");
                AudioMute.Master = 0.7f;
                Assert.That(UnityEngine.AudioListener.volume, Is.EqualTo(0f));
                AudioMute.SetMuted(false);
                Assert.That(UnityEngine.AudioListener.volume, Is.EqualTo(0.7f).Within(1e-6f));
                AudioMute.SetMuted(true);
                Assert.That(UnityEngine.AudioListener.volume, Is.EqualTo(0f));
            }
            finally { AudioMute.SetMuted(true); AudioMute.Master = master; }
        }
    }
}
