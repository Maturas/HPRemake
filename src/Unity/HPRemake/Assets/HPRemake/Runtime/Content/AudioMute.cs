using System;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// Not the original (tooling, owner rule 2026-11-13): sound off for every automated run — the -mute switch of a
    /// player and every editor test run (Tests\*\AudioMuteSetUp.cs). All our sound (level sounds, music and voice decoded
    /// to AudioClips — NVorbis/ADPCM through AudioFactory — the book, launcher and browser) plays through Unity
    /// AudioSources, so the master volume AudioListener.volume silences all of it. The settings' master volume goes
    /// through <see cref="Master"/>, and while muted a keeper holds AudioListener.volume at 0 every frame.
    /// </summary>
    public static class AudioMute
    {
        static float _master = 1f;
        static GameObject _keeper;

        public static bool Muted { get; private set; }

        /// <summary>The master volume the settings ask for (AudioListener.volume when not muted).</summary>
        public static float Master
        {
            get => _master;
            set { _master = Mathf.Clamp01(value); Apply(); }
        }

        public static void SetMuted(bool muted)
        {
            if (muted && !Muted) Debug.Log("[Audio] muted (-mute / test run): AudioListener.volume held at 0");
            Muted = muted;
            Apply();
            if (muted && Application.isPlaying && _keeper == null)
            {
                _keeper = new GameObject("HP Remake mute") { hideFlags = HideFlags.HideInHierarchy };
                UnityEngine.Object.DontDestroyOnLoad(_keeper);
                _keeper.AddComponent<Keeper>();
            }
        }

        /// <summary>True when the command line has -mute.</summary>
        public static bool CommandLineMute() =>
            Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, "-mute", StringComparison.OrdinalIgnoreCase));

        /// <summary>Players (game, browser, tours): -mute takes effect before the first scene plays anything.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void FromCommandLine()
        {
            if (CommandLineMute() || Muted) SetMuted(true);
        }

        static void Apply() => AudioListener.volume = Muted ? 0f : _master;

        sealed class Keeper : MonoBehaviour
        {
            void LateUpdate()
            {
                if (Muted && AudioListener.volume != 0f) AudioListener.volume = 0f;
            }
        }
    }
}
