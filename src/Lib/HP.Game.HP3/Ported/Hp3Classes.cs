using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Sim.Levels;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Game.HP3
{
    /// <summary>Entry points for using the HP3 classes with HP.Sim (H3.0; docs/specs/scaffold.md §7).</summary>
    public static class Hp3Classes
    {
        /// <summary>
        /// A resolver mapping every HP3 script class name to its HP.Game.HP3 class (generated skeleton; stand-ins for the
        /// UE2 Engine classes HP.Sim does not have, e.g. Controller, Volume, StaticMeshActor, Emitter), falling back to
        /// HP.Sim's ported Engine classes. Those are the HP1 KW-UE1 Engine, not UE2: the differences are listed in
        /// docs/specs/hp3-engine-diff.md and are not ported yet.
        /// </summary>
        public static ClassResolver CreateResolver() =>
            new ClassResolver(new[] { typeof(HP.Sim.Engine.Actor).Assembly, typeof(Hp3Classes).Assembly });

        static readonly ConditionalWeakTable<GameData, PackageGameText> _text = new ConditionalWeakTable<GameData, PackageGameText>();

        /// <summary>One text/sound source per installed game (cut-scene files, HPdialog.int, ScriptTimes.int, AllDialog).</summary>
        public static IGameText TextFor(GameData game)
        {
            lock (_text) return _text.GetValue(game, g => new PackageGameText(g));
        }

        /// <summary>
        /// Loads an HP3 level with <see cref="CreateResolver"/> and attaches the game's text/sound source (H3.3: cut
        /// scenes read System\Cutscenes\*.int and the dialogue files through it). The world is not begun: call
        /// <see cref="World.BeginPlay"/>.
        /// </summary>
        public static World LoadLevel(GameData game, ClassRegistry reg, string mapName, ClassResolver resolver = null, bool cutScenes = true)
        {
            var w = LevelLoader.Load(game.Packages, reg, mapName, resolver ?? CreateResolver());
            w.GameText = TextFor(game);
            if (!cutScenes) RemoveCutFactories(w);
            return w;
        }

        /// <summary>
        /// Test/tool option (not the original): removes the level's kwGame.CutFactory before BeginPlay, so no cut scene is
        /// created or started (the player controls the hero from the first tick). Engine/controller tests and the
        /// coverage smoke use it; cut scenes hold non-actor action objects that snapshots do not carry (H3.3 open item).
        /// </summary>
        public static void RemoveCutFactories(World w)
        {
            foreach (var a in w.Actors.ToArray())
                if (a is kwGame.CutFactory f) w.DestroyActor(f);
            w.Actors.RemoveAll(a => a == null || a.bDeleteMe);
        }
    }
}
