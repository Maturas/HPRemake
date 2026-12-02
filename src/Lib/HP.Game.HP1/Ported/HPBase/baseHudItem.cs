using HP.Sim;
using HP.Game.HP1.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseHudItem (work/hp1/src/HPBase/baseHudItem.uc): a counter that slides down from above the
    /// screen for 5 s when its value changes (Show), then back up. The slide runs on the item's tick (simulation, 1/5
    /// of the remaining distance per tick); Paint draws it.
    /// </summary>
    public partial class baseHudItem
    {
        /// <summary>HPBase.baseHudItem.Tick.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (duration > 0f)
            {
                duration -= DeltaTime;
                if (yOffset < yFinalOffset) yOffset += (yFinalOffset - yOffset) / 5f;
            }
            else if (yOffset > -128f) yOffset += (-128f - yOffset) / 5f;
        }

        /// <summary>HPBase.baseHudItem.Paint: icon at (SizeX - xOffset, yOffset), the value in black on it.</summary>
        public virtual void Paint(Canvas Canvas)
        {
            if (yOffset <= -128f) return;
            float x = Canvas.SizeX - xOffset;
            Canvas.SetPos(x, yOffset);
            Canvas.DrawIcon(Image, 1f);
            int u = Canvas.USize(Image), v = Canvas.VSize(Image);
            if (GetValue() < 10) Canvas.SetPos(x + (u / 2) - 5, yOffset + (v / 2) + 5);
            else Canvas.SetPos(x + (u / 2) - 10, yOffset + (v / 2) + 5);
            var OldColor = Canvas.DrawColor;
            Canvas.DrawColor.R = 0; Canvas.DrawColor.G = 0; Canvas.DrawColor.B = 0;
            Canvas.DrawText(GetValue().ToString(), false);
            Canvas.DrawColor = OldColor;
        }

        /// <summary>HPBase.baseHudItem.GetValue: 0.</summary>
        public virtual int GetValue() => 0;

        /// <summary>HPBase.baseHudItem.Show: visible for 5 s.</summary>
        public virtual void Show() { duration = 5.0f; }
    }
}

namespace HP.Game.HP1.HPMenu
{
    using HP.Game.HP1.HPBase;

    /// <summary>HPMenu.BeansHudItem: bean count; up to four bean-pile overlays (one per 3 beans above 3, capped at 15).</summary>
    public partial class BeansHudItem
    {
        /// <summary>HPMenu.BeansHudItem.GetValue.</summary>
        public override int GetValue() => PlayerHarry?.PartyInventoryOwner.numBeans ?? 0;

        /// <summary>HPMenu.BeansHudItem.Paint.</summary>
        public override void Paint(Canvas canvas)
        {
            if (yOffset <= -128f) return;
            base.Paint(canvas);
            int iNumber = GetValue();
            if (iNumber > 15) iNumber = 15;
            iNumber -= 3;
            int iCount = 0;
            while (iNumber > 0)
            {
                float x = canvas.SizeX - xOffset;
                canvas.SetPos(x, yOffset);
                canvas.DrawIcon(BeanTexture[iCount], 1f);
                canvas.SetPos(x + (canvas.USize(BeanTexture[iCount]) / 2), yOffset + (canvas.VSize(BeanTexture[iCount]) / 2));
                iCount++;
                iNumber -= 3;
            }
        }
    }

    /// <summary>HPMenu.PointHudItem: Harry's house points.</summary>
    public partial class PointHudItem
    {
        /// <summary>HPMenu.PointHudItem.GetValue.</summary>
        public override int GetValue() => PlayerHarry != null ? PlayerHarry.getNumHousePointsHarry() : 0;
    }

    /// <summary>HPMenu.StarHudItem: stars, centred (xOffset = SizeX/2).</summary>
    public partial class StarHudItem
    {
        /// <summary>HPMenu.StarHudItem.GetValue.</summary>
        public override int GetValue() => PlayerHarry?.PartyInventoryOwner.numStars ?? 0;

        /// <summary>
        /// HPMenu.StarHudItem.Paint: xOffset = SizeX/2, then the base paint. Not the original: xOffset is not written
        /// back to the simulated item (drawing passes it locally; the original stores it every frame).
        /// </summary>
        public override void Paint(Canvas canvas) => PaintAt(canvas, canvas.SizeX / 2);

        void PaintAt(Canvas canvas, float x)
        {
            float save = xOffset;
            xOffset = x;
            try { base.Paint(canvas); } finally { xOffset = save; }
        }
    }

    /// <summary>HPMenu.SeedHudItem: fire seeds, at three quarters (xOffset = SizeX·3/4).</summary>
    public partial class SeedHudItem
    {
        /// <summary>HPMenu.SeedHudItem.GetValue.</summary>
        public override int GetValue() => PlayerHarry != null ? PlayerHarry.iFireSeedCount : 0;

        /// <summary>HPMenu.SeedHudItem.Paint: xOffset = SizeX·3/4 (int arithmetic), then the base paint (see StarHudItem).</summary>
        public override void Paint(Canvas canvas)
        {
            float save = xOffset;
            xOffset = canvas.SizeX * 3 / 4;
            try { base.Paint(canvas); } finally { xOffset = save; }
        }
    }
}
