using System;
using System.Collections.Generic;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace HPRemake.Tests
{
    /// <summary>M2: fixed-tick accounting, game speed, hitch clamp and render interpolation of the SimRunner.</summary>
    public sealed class SimRunnerTests
    {
        static int RunFrames(TickClock c, double fps, double seconds)
        {
            int frames = (int)Math.Round(fps * seconds), ticks = 0;
            for (int i = 0; i < frames; i++) ticks += c.Advance(1.0 / fps);
            return ticks;
        }

        [TestCase(37.0)]
        [TestCase(144.0)]
        [TestCase(30.0)]
        [TestCase(59.94)]
        [TestCase(60.0)]
        [TestCase(240.0)]
        [TestCase(1000.0)]
        public void OneSecondOfFrames_IsExactly60Ticks(double fps)
        {
            var c = new TickClock();
            Assert.That(RunFrames(c, fps, 1.0), Is.EqualTo(60), $"{fps} fps");
            Assert.That(c.Accumulator, Is.LessThan(SimClock.TickSeconds));
        }

        [Test]
        public void TenSecondsOfJitteryFrames_Is600Ticks()
        {
            var rng = new System.Random(7);
            var c = new TickClock();
            double total = 0;
            int ticks = 0;
            while (total < 10.0 - 1e-12)
            {
                double dt = Math.Min(10.0 - total, 0.002 + rng.NextDouble() * 0.04);
                total += dt;
                ticks += c.Advance(dt);
            }
            Assert.That(ticks, Is.EqualTo(600));
        }

        [TestCase(0.5, 30)]
        [TestCase(2.0, 120)]
        [TestCase(1.0, 60)]
        public void GameSpeed_ScalesTicks(double speed, int expected)
        {
            var c = new TickClock { Speed = speed };
            Assert.That(RunFrames(c, 37.0, 1.0), Is.EqualTo(expected));
        }

        [Test]
        public void LongHitch_IsClampedAndCounted()
        {
            var c = new TickClock { MaxTicksPerAdvance = 12 };
            Assert.That(c.Advance(1.0), Is.EqualTo(12));
            Assert.That(c.DroppedTicks, Is.EqualTo(48));
            Assert.That(c.Advance(-1), Is.EqualTo(0));
            Assert.That(c.Advance(double.NaN), Is.EqualTo(0));
        }

        [Test]
        public void Alpha_IsLeftoverFractionOfATick()
        {
            var c = new TickClock();
            Assert.That(c.Advance(1.0 / 120), Is.EqualTo(0));
            Assert.That(c.Alpha, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(c.Advance(1.0 / 120), Is.EqualTo(1));
            Assert.That(c.Alpha, Is.EqualTo(0f).Within(1e-4f));
        }

        static (SimRunner runner, StubSimulation sim, GameObject go) MakeRunner()
        {
            var go = new GameObject("runner");
            var r = go.AddComponent<SimRunner>();
            r.AutoRun = false;
            var sim = new StubSimulation(new StubSimulation.Config { StartX = 0, StartY = 0, StartZ = 42, StartYaw = 0 });
            sim.AddPlayer(0);
            r.Begin(sim);
            return (r, sim, go);
        }

        [TestCase(37.0)]
        [TestCase(144.0)]
        public void SimRunner_OneSecond_Steps60Ticks(double fps)
        {
            var (r, sim, go) = MakeRunner();
            try
            {
                for (int i = 0; i < (int)fps; i++) r.Advance(1.0 / fps);
                Assert.That(sim.Tick, Is.EqualTo(60));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void SimRunner_InterpolatesBetweenTicks()
        {
            var (r, sim, go) = MakeRunner();
            try
            {
                var forward = new PlayerInputFrame { aForward = 1 }.Quantized();
                r.InputProvider = t => new[] { forward, default, default };
                r.Advance(1.0 / 60 * 10); // 10 ticks
                Assert.That(r.TryGetCurrent(1, out var cur));
                // Half a tick later the pose is halfway between this tick and the next.
                r.Advance(1.0 / 120);
                Assert.That(r.TryGetPose(1, out var half));
                r.Advance(1.0 / 120);
                Assert.That(r.TryGetCurrent(1, out var next));
                Assert.That(next.X, Is.GreaterThan(cur.X));
                Assert.That(half.X, Is.LessThan(cur.X));
                float step = next.X - cur.X; // 200 UU/s / 60
                Assert.That(step, Is.EqualTo(200f / 60f).Within(1e-3f));
                Assert.That(cur.X - half.X, Is.EqualTo(step * 0.5f).Within(1e-3f));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }

    public sealed class InterpolationTests
    {
        [Test]
        public void Lerp_PositionAndShortestRotation()
        {
            var a = new SimActorState { Id = 1, X = 0, Y = 10, Z = 0, Yaw = 65000, ViewPitch = -100 };
            var b = new SimActorState { Id = 1, X = 100, Y = 30, Z = 50, Yaw = 500, ViewPitch = 100 };
            var m = SimPose.Lerp(a, b, 0.5f);
            Assert.That(m.X, Is.EqualTo(50f));
            Assert.That(m.Y, Is.EqualTo(20f));
            Assert.That(m.Z, Is.EqualTo(25f));
            Assert.That(m.Yaw & 0xFFFF, Is.EqualTo((65000 + (1036 / 2)) & 0xFFFF), "wraps through 0, not the long way round");
            Assert.That(m.ViewPitch, Is.EqualTo(0));
        }

        [Test]
        public void Lerp_SnapsOnTeleport()
        {
            var a = new SimActorState { X = 0, TeleportCount = 0 };
            var b = new SimActorState { X = 10, TeleportCount = 1 };
            Assert.That(SimPose.Lerp(a, b, 0.5f).X, Is.EqualTo(10f));
            var far = new SimActorState { X = 5000 };
            Assert.That(SimPose.Lerp(a, far, 0.5f).X, Is.EqualTo(5000f), "beyond SnapDistance");
        }

        [Test]
        public void Buffer_SamplesBetweenSnapshots_HoldsAtEnds_AcceptsOutOfOrder()
        {
            var buf = new InterpolationBuffer();
            buf.Add(10, new[] { new SimActorState { Id = 1, X = 0 } });
            buf.Add(14, new[] { new SimActorState { Id = 1, X = 40 }, new SimActorState { Id = 2, X = 7 } });
            buf.Add(12, new[] { new SimActorState { Id = 1, X = 20 } }); // late arrival
            buf.Add(12, new[] { new SimActorState { Id = 1, X = 999 } }); // duplicate ignored
            Assert.That(buf.Count, Is.EqualTo(3));
            var d = new Dictionary<int, SimActorState>();
            Assert.That(buf.Sample(11, d));
            Assert.That(d[1].X, Is.EqualTo(10f));
            Assert.That(d.ContainsKey(2), Is.False, "actor 2 appears only when its snapshot is reached");
            buf.Sample(13, d);
            Assert.That(d[1].X, Is.EqualTo(30f));
            buf.Sample(20, d);
            Assert.That(d[1].X, Is.EqualTo(40f), "no extrapolation past the newest");
            Assert.That(d[2].X, Is.EqualTo(7f));
            buf.Sample(5, d);
            Assert.That(d[1].X, Is.EqualTo(0f));
        }

        [Test]
        public void Buffer_ClockTracksNewestMinusDelay()
        {
            var buf = new InterpolationBuffer { DelayTicks = 4 };
            for (int t = 0; t < 20; t++) buf.Add(t, new[] { new SimActorState { Id = 1, X = t } });
            buf.AdvanceClock(0);
            Assert.That(buf.RenderTick, Is.EqualTo(15.0));
            for (int t = 20; t < 80; t++)
            {
                buf.Add(t, new[] { new SimActorState { Id = 1, X = t } });
                buf.AdvanceClock(1.0 / 60);
            }
            Assert.That(buf.RenderTick, Is.EqualTo(79 - 4).Within(1.0));
        }
    }

    public sealed class LayoutTests
    {
        [Test]
        public void Layouts_1_2_3()
        {
            Assert.That(SplitscreenLayout.Rects(1), Is.EqualTo(new[] { new Rect(0, 0, 1, 1) }));
            Assert.That(SplitscreenLayout.Rects(2, SplitLayout.Vertical), Is.EqualTo(new[] { new Rect(0, 0, 0.5f, 1), new Rect(0.5f, 0, 0.5f, 1) }));
            Assert.That(SplitscreenLayout.Rects(2, SplitLayout.Horizontal), Is.EqualTo(new[] { new Rect(0, 0.5f, 1, 0.5f), new Rect(0, 0, 1, 0.5f) }));
            var three = SplitscreenLayout.Rects(3, SplitLayout.Horizontal);
            Assert.That(three, Is.EqualTo(new[] { new Rect(0, 0.5f, 1, 0.5f), new Rect(0, 0, 0.5f, 0.5f), new Rect(0.5f, 0, 0.5f, 0.5f) }));
            Assert.That(SplitscreenLayout.Rects(3, SplitLayout.Vertical), Is.EqualTo(three), "3 players ignore the 2-player option");
            // Every layout tiles the screen exactly (with the empty cells drawn black).
            for (int n = 1; n <= 3; n++)
                foreach (SplitLayout l in Enum.GetValues(typeof(SplitLayout)))
                    foreach (SplitLayout3 l3 in Enum.GetValues(typeof(SplitLayout3)))
                    {
                        float area = 0;
                        foreach (var r in SplitscreenLayout.Rects(n, l, l3)) area += r.width * r.height;
                        foreach (var r in SplitscreenLayout.Empty(n, l3)) area += r.width * r.height;
                        Assert.That(area, Is.EqualTo(1f).Within(1e-5f), $"{n} {l} {l3}");
                        var all = new System.Collections.Generic.List<Rect>(SplitscreenLayout.Rects(n, l, l3));
                        all.AddRange(SplitscreenLayout.Empty(n, l3));
                        for (int i = 0; i < all.Count; i++)
                            for (int j = i + 1; j < all.Count; j++)
                                Assert.That(all[i].Overlaps(all[j]), Is.False, $"{n} {l} {l3}: {all[i]} / {all[j]} overlap");
                    }
        }

        /// <summary>Not the original (owner 2026-11-13, feedback 3): the three-player layouts.</summary>
        [Test]
        public void Layouts_ThreePlayers()
        {
            float t = 1f / 3f;
            Assert.That(SplitscreenLayout.Rects(3, SplitLayout.Vertical, SplitLayout3.OneBig), Is.EqualTo(SplitscreenLayout.Rects(3)), "default: one big, as before");
            var v = SplitscreenLayout.Rects(3, SplitLayout.Vertical, SplitLayout3.Vertical);
            Assert.That(v[0].x, Is.EqualTo(0f)); Assert.That(v[1].x, Is.EqualTo(t).Within(1e-6f)); Assert.That(v[2].x, Is.EqualTo(2 * t).Within(1e-6f));
            Assert.That(v[0].height, Is.EqualTo(1f));
            var h = SplitscreenLayout.Rects(3, SplitLayout.Vertical, SplitLayout3.Horizontal);
            Assert.That(h[0].y, Is.GreaterThan(h[1].y), "player 1 on top (viewport y grows upwards)");
            Assert.That(h[1].y, Is.GreaterThan(h[2].y));
            Assert.That(h[0].width, Is.EqualTo(1f));
            var g = SplitscreenLayout.Rects(3, SplitLayout.Vertical, SplitLayout3.Grid);
            Assert.That(g, Is.EqualTo(new[] { new Rect(0, 0.5f, 0.5f, 0.5f), new Rect(0.5f, 0.5f, 0.5f, 0.5f), new Rect(0, 0, 0.5f, 0.5f) }));
            Assert.That(SplitscreenLayout.Empty(3, SplitLayout3.Grid), Is.EqualTo(new[] { new Rect(0.5f, 0, 0.5f, 0.5f) }), "bottom right empty");
            Assert.That(SplitscreenLayout.Empty(2, SplitLayout3.Grid), Is.Empty, "two players fill the screen");
            Assert.That(GameSettings.Defaults().SplitLayout3, Is.EqualTo(SplitLayout3.OneBig));
            var s = JsonUtility.FromJson<GameSettings>("{\"SplitLayout\":1}");
            Assert.That(s.SplitLayout3, Is.EqualTo(SplitLayout3.OneBig), "older settings files keep the old layout");
        }

        [Test]
        public void UiPercent_IsTopLeftOrigin()
        {
            var r = SplitscreenLayout.ToUiPercent(new Rect(0.5f, 0, 0.5f, 0.5f)); // bottom right
            Assert.That(r, Is.EqualTo(new Rect(50, 50, 50, 50)));
            Assert.That(SplitscreenLayout.ToUiPercent(new Rect(0, 0.5f, 1, 0.5f)), Is.EqualTo(new Rect(0, 0, 100, 50)));
        }

        [Test]
        public void Fov_OriginalAndHorPlus()
        {
            // 4:3: both rules give UE1's 90° horizontal → 73.74° vertical.
            Assert.That(ViewFov.Vertical(90, 4f / 3f, AspectMode.Original), Is.EqualTo(73.7398f).Within(1e-3f));
            Assert.That(ViewFov.Vertical(90, 4f / 3f, AspectMode.HorPlus), Is.EqualTo(73.7398f).Within(1e-3f));
            // 16:9: Hor+ keeps the vertical angle, Original (Vert−) keeps 90° horizontal.
            Assert.That(ViewFov.Vertical(90, 16f / 9f, AspectMode.HorPlus), Is.EqualTo(73.7398f).Within(1e-3f));
            Assert.That(ViewFov.Vertical(90, 16f / 9f, AspectMode.Original), Is.EqualTo(58.7155f).Within(1e-3f));
            // A vertical-split half (8:9) is narrower than 4:3: Hor+ falls back to keeping the horizontal angle.
            Assert.That(ViewFov.Vertical(90, 8f / 9f, AspectMode.HorPlus), Is.EqualTo(ViewFov.Vertical(90, 8f / 9f, AspectMode.Original)));
        }
    }
}
