using System;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace HPRemake.Game
{
    /// <summary>
    /// Test tooling for O1 N1 (HP1 online host camera sways vertically; hp1final, not the original): a virtual
    /// keyboard + mouse pair is player 1, driven by a fixed 12 s pattern of keys and mouse deltas, so a host can be played
    /// "by keyboard and mouse" in an automated two-process run (the earlier runs only had virtual gamepads). Nothing here
    /// runs without the switch.
    ///   -autokbm        the pair joins as the keyboard player (only these two devices; the machine's real keyboard and
    ///                   mouse are not bound); the pattern: run + turn right, run + small look up/down jiggle, stop + look
    ///                   up, run + look down, run + strafe right, jump, aim (left mouse held 1 s) while turning left and
    ///                   cast, walk back, run + turn left. The camera log (-camlog) gets the frame's keys and mouse delta.
    /// </summary>
    public sealed partial class GameApp
    {
        readonly bool _autoKbm = Array.Exists(Environment.GetCommandLineArgs(), x => string.Equals(x, "-autokbm", StringComparison.OrdinalIgnoreCase));
        Keyboard _kbmKeyboard;
        Mouse _kbmMouse;
        float _kbmT;
        string _kbmNote = "";

        void ApplyAutoKbm(SessionOptions opt)
        {
            if (!_autoKbm) return;
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            if (_kbmKeyboard == null) _kbmKeyboard = InputSystem.AddDevice<Keyboard>("HPRemakeAutoKeyboard");
            if (_kbmMouse == null) _kbmMouse = InputSystem.AddDevice<Mouse>("HPRemakeAutoMouse");
            opt.AutoJoinKeyboard = false;
            opt.JoinKeyboardMouseDevices = new InputDevice[] { _kbmKeyboard, _kbmMouse };
            opt.DisableCutSceneSkip = true;   // Space jumps in the pattern: no skipping (GameSession.Skip)
        }

        /// <summary>-listlevels (M4.13 release pass): the HP1 level select's entries, one "map,group,name" line each.</summary>
        static void WriteLevelList(string file)
        {
            var lines = GameUi.LevelCatalog("hp1pc").Select(e => $"{e.Map},{e.Group},{e.Name}");
            System.IO.File.WriteAllLines(file, lines);
            Debug.Log($"[GameApp] -listlevels: {GameUi.LevelCatalog("hp1pc").Count} HP1 levels written to {file}");
        }

        /// <summary>One frame of the -autokbm pattern (keys held and the mouse delta queued for the next input update).</summary>
        void DriveAutoKbm()
        {
            if (!_autoKbm || _kbmKeyboard == null || _kbmMouse == null) return;
            _kbmT += Time.unscaledDeltaTime;
            float t = _kbmT % 12f;
            var keys = new System.Collections.Generic.List<Key>(3);
            float dx = 0f, dy = 0f;
            bool lmb = false;
            if (t < 2f) { keys.Add(Key.W); dx = 6f; }
            else if (t < 3f) { keys.Add(Key.W); dy = ((int)(t * 4f) & 1) == 0 ? 3f : -3f; }
            else if (t < 4f) { dy = 4f; }
            else if (t < 5f) { keys.Add(Key.W); dy = -4f; }
            else if (t < 6.5f) { keys.Add(Key.W); keys.Add(Key.D); }
            else if (t < 7f) { keys.Add(Key.W); if (t < 6.6f) keys.Add(Key.Space); }
            else if (t < 8f) { keys.Add(Key.W); lmb = true; dx = -4f; }
            else if (t < 9f) { keys.Add(Key.W); }
            else if (t < 10f) { keys.Add(Key.S); }
            else { keys.Add(Key.W); dx = -6f; dy = 2f; }
            InputSystem.QueueStateEvent(_kbmKeyboard, new KeyboardState(keys.ToArray()));
            var ms = new MouseState { delta = new Vector2(dx, dy) };
            if (lmb) ms = ms.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(_kbmMouse, ms);
            _kbmNote = string.Join("+", keys) + (lmb ? "+LMB" : "") + string.Format(CultureInfo.InvariantCulture, "|{0:0}|{1:0}", dx, dy);
        }
    }
}
