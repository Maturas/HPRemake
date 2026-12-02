using HP.Sim;
using HP.Sim.Levels;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Game.HP2
{
    /// <summary>Entry points for using the HP2 classes with HP.Sim (H2.0; docs/specs/scaffold.md §6).</summary>
    public static class Hp2Classes
    {
        /// <summary>
        /// A resolver mapping every HP2 script class name to its HP.Game.HP2 class (generated skeleton, stand-ins for
        /// Engine classes HP.Sim does not port), falling back to HP.Sim's ported Engine classes (which are the HP1
        /// KW-UE1 Engine; the HP2 differences are listed in docs/specs/hp2-engine-diff.md, not ported yet).
        /// </summary>
        public static ClassResolver CreateResolver() =>
            new ClassResolver(new[] { typeof(HP.Sim.Engine.Actor).Assembly, typeof(Hp2Classes).Assembly });

        /// <summary>
        /// Loads an HP2 level with <see cref="CreateResolver"/> and attaches the HP2 content services the ported script reads
        /// (text and sounds: <see cref="World.GameText"/>; spline following: <see cref="World.KwSplines"/>; H2.2). The world is
        /// not begun: call <see cref="World.BeginPlay"/> (or use <see cref="Hp2LevelFlow.LoadWithTravel"/>).
        /// </summary>
        public static World LoadLevel(GameData game, ClassRegistry reg, string mapName, ClassResolver resolver = null)
        {
            var w = LevelLoader.Load(game.Packages, reg, mapName, resolver ?? CreateResolver());
            w.GameText = Hp2Content.TextFor(game);
            w.KwSplines = Engine.Hp2Splines.Instance;
            return w;
        }
    }
}
