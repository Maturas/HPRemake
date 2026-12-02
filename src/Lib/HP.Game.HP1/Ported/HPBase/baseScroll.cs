using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseScroll (work/hp1/src/HPBase/baseScroll.uc), the letter Hedwig drops (M4.1, Lev_Tut3b):
    /// it spins (50000 yaw units/s) with its particle system until Harry touches it (subclasses); then the letter popup
    /// shows, Harry stands idle in cut-scene mode, and the scroll lives as long as the popup (LifeSpan) unless the skip
    /// key ends it early; when it expires Harry is released.
    /// </summary>
    public partial class baseScroll
    {
        /// <summary>HPBase.baseScroll.Expired: cut-scene mode off, Harry released, Super.</summary>
        public override void Global_Expired()
        {
            if (PlayerHarry != null)
            {
                if (PlayerHarry.myHUD is baseHud hud) hud.bCutSceneMode = false;
                PlayerHarry.CutRelease();
            }
            base.Global_Expired();
        }

        /// <summary>auto state HPBase.baseScroll.wait.</summary>
        public partial class Wait
        {
            /// <summary>HPBase.baseScroll.wait.Tick: spin; the particle system follows.</summary>
            public override void Tick(Actor a, float delta)
            {
                var self = (baseScroll)a;
                self.NewRot = self.Rotation;
                self.NewRot.Yaw = UScript.Int(self.NewRot.Yaw + (50000f * delta));
                self.SetRotation(self.NewRot);
                if (self.scrollparticle != null && !self.scrollparticle.bDeleteMe) self.scrollparticle.SetLocation(self.Location);
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.baseScroll.wait code: sleep 1 s forever.</summary>
            public override int Code(Actor a, int pc)
            {
                a.Sleep(1f);
                return 0;
            }
        }

        /// <summary>state HPBase.baseScroll.popstate: the letter is shown.</summary>
        public partial class popstate
        {
            static readonly string[] _labels = { "begin", "poploop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.baseScroll.popstate code: cut-scene mode, Harry idle (CutDoIdle), LifeSpan = the popup's; after
            /// 0.5 s poll the skip key every 0.03 s: release Harry, destroy the popup and the scroll.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseScroll)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        if (h?.myHUD is baseHud hud) hud.bCutSceneMode = true;
                        h?.CutDoIdle();
                        self.LifeSpan = self.popup != null ? self.popup.LifeSpan : 0f;
                        self.Sleep(0.5f);
                        return 1;
                    case 1:
                        if (h != null && h.bSkipKeyPressed)
                        {
                            if (h.myHUD is baseHud hud2) hud2.bCutSceneMode = false;
                            h.CutRelease();
                            if (self.popup != null && !self.popup.bDeleteMe) self.popup.Destroy();
                            self.Destroy();
                            return Stop;
                        }
                        self.Sleep(0.03f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>The common PreBeginPlay of the scroll subclasses: the scrollfx particle system pitched −16000, then baseProps'.</summary>
        protected void ScrollPreBeginPlay()
        {
            scrollparticle = Spawn(typeof(HP.Game.HP1.HPParticle.ScrollFX));
            scrollparticle?.SetRotation(new Rotator(-16000, 0, 0));
            base.Global_PreBeginPlay();
        }

        /// <summary>The common Touch of the scroll subclasses: show the popup, remember it, popstate.</summary>
        protected void ShowLetter(System.Type popupClass)
        {
            if (PlayerHarry?.myHUD is baseHud hud)
            {
                hud.ShowPopup(popupClass);
                popup = hud.curPopup;
            }
            GotoState("popstate");
        }
    }
}

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.HedwigsScroll (work/hp1/src/HarryPotter/HedwigsScroll.uc): Hedwig's letter (HagLetter1,
    /// "hermione_letter_1"); falls where Hedwig drops it and stops at the first wall/floor it hits.
    /// </summary>
    public partial class HedwigsScroll
    {
        /// <summary>HarryPotter.HedwigsScroll.PreBeginPlay: the particle system, Super, rolled 12000.</summary>
        public override void Global_PreBeginPlay()
        {
            ScrollPreBeginPlay();
            SetRotation(new Rotator(0, 0, 12000));
        }

        /// <summary>
        /// HarryPotter.HedwigsScroll.Touch: the player Harry reads it: letter popup, popstate, the page sound, particles
        /// gone. Player 1 only as in the original (baseProps.PlayerHarry): the letter captures him like a cut scene.
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other == PlayerHarry && Other != null)
            {
                ShowLetter(typeof(HagLetter1));
                PlaySound("HPSounds.magic_sfx.pickups.pickup_page");
                scrollparticle?.Destroy();
            }
        }

        /// <summary>HarryPotter.HedwigsScroll.HitWall: stop and stay.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            Velocity = Vector.Zero;
            SetPhysics(EPhysics.PHYS_None);
        }
    }

    /// <summary>Hand port of HarryPotter.demoscroll (work/hp1/src/HarryPotter/demoscroll.uc): the demo's letter (hagletter2).</summary>
    public partial class demoscroll
    {
        /// <summary>HarryPotter.demoscroll.PreBeginPlay.</summary>
        public override void Global_PreBeginPlay() => ScrollPreBeginPlay();

        /// <summary>HarryPotter.demoscroll.Touch: the page sound, the letter popup, popstate, particles gone.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other == PlayerHarry && Other != null)
            {
                PlaySound("HPSounds.magic_sfx.pickups.pickup_page");
                PlayerHarry.ClientMessage("demo scroll touch");
                ShowLetter(typeof(HagLetter2));
                scrollparticle?.Destroy();
            }
        }
    }
}

namespace HP.Game.HP1.HPMenu
{
    /// <summary>
    /// Hand port of HPMenu.hedLetter (work/hp1/src/HPMenu/hedLetter.uc): the letter popup — two 256-wide parchment
    /// halves centred on the screen and the localized text (Localize("all", textName, "Pickup")) in black inside it.
    /// </summary>
    public partial class hedLetter
    {
        /// <summary>HPMenu.hedLetter.DrawShadowedText: the text in black one pixel down-right, then in the current colour.</summary>
        public virtual void DrawShadowedText(Canvas Canvas, string txt)
        {
            var saveColor = Canvas.DrawColor;
            Canvas.DrawColor.R = 0; Canvas.DrawColor.G = 0; Canvas.DrawColor.B = 0;
            int sx = UScript.Int(Canvas.CurX), sy = UScript.Int(Canvas.CurY);
            Canvas.SetPos(sx + 1, sy + 1);
            Canvas.DrawText(txt, false);
            Canvas.DrawColor = saveColor;
            Canvas.SetPos(sx, sy);
            Canvas.DrawText(txt, false);
        }

        /// <summary>HPMenu.hedLetter.Draw (see the class summary; fx = fy = 1 as written).</summary>
        public override void Draw(Canvas Canvas)
        {
            ObjRef tex = "HPMenu.hedLetter1";
            float w = Canvas.USize(tex), h = Canvas.VSize(tex);
            float bx = (Canvas.SizeX / 2) - w;
            float by = (Canvas.SizeY / 2) - (h / 2f);
            Canvas.SetPos(bx, by);
            Canvas.DrawIcon(tex, 1.0f);
            float tx = bx, ty = by;
            tex = "HPMenu.hedLetter2";
            Canvas.SetPos(bx + 256f, by);
            Canvas.DrawIcon(tex, 1.0f);
            if (string.IsNullOrEmpty(Text)) Text = Canvas.Backend?.Localize("all", textName, "Pickup") ?? "";
            if (!string.IsNullOrEmpty(Text))
            {
                float sox = Canvas.OrgX, soy = Canvas.OrgY, scx = Canvas.ClipX, scy = Canvas.ClipY;
                var save = Canvas.DrawColor;
                Canvas.DrawColor.R = 0; Canvas.DrawColor.G = 0; Canvas.DrawColor.B = 0;
                Canvas.OrgX = tx + 80f;
                Canvas.OrgY = ty + 100f;
                Canvas.ClipX = 354f;
                Canvas.ClipY = 136f;
                Canvas.SetPos(0f, 0f);
                Canvas.DrawText(Text, false);
                Canvas.OrgX = sox; Canvas.OrgY = soy; Canvas.ClipX = scx; Canvas.ClipY = scy;
                Canvas.DrawColor = save;
            }
        }
    }
}
