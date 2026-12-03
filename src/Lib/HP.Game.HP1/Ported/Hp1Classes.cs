using HP.Sim;
using HP.Sim.Levels;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Game.HP1
{
    /// <summary>
    /// Entry points for using the HP1 classes with HP.Sim (docs/specs/scaffold.md §4).
    /// </summary>
    public static class Hp1Classes
    {
        // PERF round 4: the generated snapshot codecs of the HP1 classes (Codecs/SnapshotCodecs.g.cs; no reflection
        // codec under IL2CPP for HP1 prediction sets and saves).
        static Hp1Classes() => Hp1SnapshotCodecs.Register();

        /// <summary>
        /// A resolver that maps every UnrealScript class name to its HP.Game.HP1 class (generated skeleton, with the
        /// hand-ported members where they exist; stand-ins for unported Engine classes) and falls back to HP.Sim's
        /// ported Engine classes. Unported functions are inert stubs (they record a call in <see cref="Unported"/>).
        /// Use it for LevelLoader.Load so the level's Harry is the ported <c>HarryPotter.Harry</c> and its camera the
        /// ported <c>HPBase.BaseCam</c> (placed as HarryPotter.PotCam).
        /// </summary>
        public static ClassResolver CreateResolver() =>
            new ClassResolver(new[] { typeof(HP.Sim.Engine.Actor).Assembly, typeof(Hp1Classes).Assembly });

        /// <summary>
        /// Loads an HP1 level with <see cref="CreateResolver"/> and attaches the HP1 content services the ported script
        /// reads at run time (dialog text, the navigation network; <see cref="Hp1Content"/>) and the game's level flow
        /// (play order, broom-level skip; <see cref="Hp1LevelFlow"/>). The world is not begun: call
        /// <see cref="World.BeginPlay"/> (or restore a snapshot into it).
        /// </summary>
        public static World LoadLevel(GameData game, ClassRegistry reg, string mapName, ClassResolver resolver = null)
        {
            var w = LevelLoader.Load(game.Packages, reg, mapName, resolver ?? CreateResolver());
            Hp1Content.AttachDialog(w, Hp1Content.DialogFor(game));
            Hp1Content.AttachNav(w, NavGraph.FromMap(Unreal.Formats.Levels.LevelMap.Load(game.Packages, mapName)));
            Hp1LevelFlow.Attach(w, Hp1LevelFlow.For(game));
            // M4.10: the Quidditch commentator's lines (nested struct defaults the scaffold does not carry).
            Hub2.QuidCommentator.LoadCommentTable(reg);
            return w;
        }
    }
}
