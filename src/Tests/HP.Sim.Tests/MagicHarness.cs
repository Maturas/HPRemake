using HP.Game.HP1;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>Set-up helpers for the magic agent's tests (spells, pickups, HUD, spell lesson; docs/specs/hp1-magic.md).</summary>
public static class MagicHarness
{
    public const float Dt = 1f / 60f;

    /// <summary>Lev_Tut1 with the HP1 classes, the gesture templates loaded, Harry possessed by player 0 in PlayerWalking.</summary>
    public static World LoadTut1(out Harry h)
    {
        GestureLibrary.Load(Tut1.Registry());
        var w = Tut1.Load(Hp1Classes.CreateResolver());
        h = (Harry)w.FindActor("harry0");
        h.PlayerIndex = 0;
        StoryEngine.StopCutScenes(w);   // the intro cut scene (CutScene4, bLevelLoadStarts) would capture Harry (story agent)
        w.SetInput(0, InputFrame.Empty);
        w.Tick(Dt);
        if (!h.IsInState("PlayerWalking")) h.CutRelease();
        return w;
    }

    /// <summary>Puts Harry at <paramref name="loc"/> facing <paramref name="yaw"/>, walking, still.</summary>
    public static void Place(World w, Harry h, Vector loc, int yaw)
    {
        w.FarMoveActor(h, loc, false, true);
        h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
        h.Velocity = h.Acceleration = Vector.Zero;
        if (!h.IsInState("PlayerWalking")) h.GotoState("PlayerWalking");
        h.SetPhysics(EPhysics.PHYS_Walking);
    }

    public static void Run(World w, int ticks, InputFrame input = default)
    {
        for (int i = 0; i < ticks; i++) { w.SetInput(0, input); w.Tick(Dt); }
    }

    /// <summary>Yaw (UE1 units) from a to b.</summary>
    public static int YawTo(Vector a, Vector b) => (b - a).Rotation().Yaw;
}

/// <summary>A canvas back end that records what the HUD draws (no rendering), with fixed glyph metrics.</summary>
public sealed class RecordingCanvas : ICanvasBackend
{
    public readonly List<(string Tex, float X, float Y, float XL, float YL)> Tiles = new();
    public readonly List<(string Font, string Text, float X, float Y)> Texts = new();
    public readonly List<string> Sounds = new();
    public string Language { get; set; } = "INT";

    public bool GetTextureSize(ObjRef texture, out int uSize, out int vSize) { uSize = 64; vSize = 64; return true; }
    public bool GetGlyphSize(ObjRef font, char c, out int width, out int height) { width = 8; height = 14; return c != '\u0001'; }
    public void DrawTile(ObjRef texture, float x, float y, float xl, float yl, float u, float v, float ul, float vl, in CanvasDrawState state)
        => Tiles.Add((texture.Path, x, y, xl, yl));
    public void DrawText(ObjRef font, string text, float x, float y, float spaceX, in CanvasDrawState state)
        => Texts.Add((font.Path, text, x, y));
    public string Localize(string section, string key, string package) => "<" + key + ">";
    public void PlayHudSound(ObjRef sound, float volume) => Sounds.Add(sound.Path);
}
