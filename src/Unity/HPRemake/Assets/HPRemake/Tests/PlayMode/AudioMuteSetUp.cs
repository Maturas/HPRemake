using HPRemake.Content;
using NUnit.Framework;

// Not the original (tooling, owner rule 2026-11-13): editor test runs make no sound. A set-up fixture outside any
// namespace runs once around every test of this assembly (HPRemake.Tests.PlayMode); players get the same with -mute.
[SetUpFixture]
public sealed class HPRemakePlayModeAudioMuteSetUp
{
    bool _was;

    [OneTimeSetUp]
    public void Mute() { _was = AudioMute.Muted; AudioMute.SetMuted(true); }

    [OneTimeTearDown]
    public void Restore() => AudioMute.SetMuted(_was);
}
