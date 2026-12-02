using System;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §3): mouse look locks and hides
    /// the cursor inside the game window — only while the scheme is on, a level runs with a keyboard/mouse player, no
    /// menu is open and the window has focus; never in automation (owner rule: no cursor lock or focus stealing in any
    /// automated run): not in the editor (PlayMode tests), not in -batchmode, not with any automation switch. Releasing is
    /// immediate when any condition stops holding; only a lock this class made is released.
    /// </summary>
    public static class ModernCursor
    {
        /// <summary>Command-line switches of automated runs (GameApp/tour/launchers); any of them disables the lock.</summary>
        static readonly string[] AutomationArgs = {
            "-autoinput", "-autoidle", "-autocast", "-script", "-aimat", "-shotat", "-shotticks", "-screenshot", "-statuslog", "-tour", "-autoskipcuts", "-exitafter",
            "-nocursorlock", "-launcher", "-capture", "-mute", "-travelattick", "-travelafter", "-lobbystart", "-ready", "-sweep", "-browser",
        };

        static bool? _automation;
        /// <summary>True in the editor, -batchmode, or with an automation switch (computed once).</summary>
        public static bool Automated
        {
            get
            {
                if (_automation == null)
                {
                    bool a = Application.isEditor || Application.isBatchMode;
                    foreach (var arg in Environment.GetCommandLineArgs())
                        foreach (var s in AutomationArgs)
                            if (string.Equals(arg, s, StringComparison.OrdinalIgnoreCase)) a = true;
                    _automation = a;
                }
                return _automation.Value;
            }
        }

        /// <summary>The lock this class holds now.</summary>
        public static bool Locked { get; private set; }

        /// <summary>Whether the lock should be held (pure rule; tests call it with the inputs).</summary>
        public static bool ShouldLock(bool schemeOn, bool levelRunning, bool keyboardMousePlayer, bool menuOpen, bool focused, bool automated) =>
            schemeOn && levelRunning && keyboardMousePlayer && !menuOpen && focused && !automated;

        /// <summary>Applies the rule for this frame (GameSession.Update).</summary>
        public static void Update(bool schemeOn, bool levelRunning, bool keyboardMousePlayer, bool menuOpen)
        {
            bool want = ShouldLock(schemeOn, levelRunning, keyboardMousePlayer, menuOpen, Application.isFocused, Automated);
            if (want == Locked) return;
            Locked = want;
            Cursor.lockState = want ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !want;
        }

        /// <summary>Gives the cursor back (session end, quitting to the launcher).</summary>
        public static void Release()
        {
            if (!Locked) return;
            Locked = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
