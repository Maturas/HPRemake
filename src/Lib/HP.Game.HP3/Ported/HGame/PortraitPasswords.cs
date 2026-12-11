using System;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

// H3.25 (hp3content17): the portrait passwords.
// * HGame.PortraitPasswordManager (work/hp3/src/HGame/PortraitPasswordManager.uc): the 22 portraits of HGame.EPortraitPassword
//   — 0..7 the eight passwords sold by Fred and George's shop (VI_PortraitPassword, cauldron cakes 10 … 30), 8..21 the
//   portrait shortcuts (HPAction_GivePortShortcuts → EnablePortraitShortcuts; 18, the Pink Lady, owned from the start).
// * HGame.PortraitPasswordTrigger (PortraitPasswordTrigger.uc): Activate passes on (Engine.Trigger.Activate: the portrait
//   opens) only when the password is owned; the main player hears Harry say it (InformValidPassword) or Ron / Hermione
//   say he has not got it (InformNoPassword).
// * HGame.HPAction_GivePortShortcuts (HPAction_GivePortShortcuts.uc).
// **Not the original (labelled):** the dialogue choices (GetPasswordNotOwnedDlgTag's Rand(1) and Rand(Length), the
// talk/listen animation numbers of InformNoPassword) draw from FxRandom, not the game's random stream: these are
// presentation-only choices and the HP3 routes played by input are built on the current gameplay sequence (H3.CHK's
// FxRandom rule). The persistent store (Save/RestorePersistentData "pp_<n>") is the travel data's "pp" value
// (Hp3Simulation.CaptureTravel / ApplyTravel) and the world snapshot, as for the shields and cards.
namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>HGame(Level.Game).PortraitPasswordManager: the level's manager (spawned on first use, as the other
        /// HGame managers here).</summary>
        public static HGame.PortraitPasswordManager PortraitPasswordManagerOf(World world)
        {
            if (world?.Level == null) return null;
            foreach (var actor in world.Actors)
                if (actor is HGame.PortraitPasswordManager m && !m.bDeleteMe) return m;
            return world.Level.Spawn<HGame.PortraitPasswordManager>();
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class PortraitPasswordManager
    {
        public virtual void AddPassword(int Pwd) { var d = PortraitPasswords[Pwd]; d.Owned = 1; PortraitPasswords[Pwd] = d; }

        public virtual int GetNextPortraitPwd()
        {
            for (int i = 0; i < 8; i++) if (PortraitPasswords[i].Owned == 0) return i;
            return -1;
        }

        public virtual int GetCost(int Pwd) => PortraitPasswords[Pwd].cost;
        public virtual int GetCurrency(int Pwd) => (int)PortraitPasswords[Pwd].Currency;

        public virtual int GetOwnedPortraitPasswordCount()
        {
            int count = 0;
            for (int i = 0; i < 8; i++) if (PortraitPasswords[i].Owned == 1) count++;
            return count;
        }

        public virtual int NumAvailable() => 8 - GetOwnedPortraitPasswordCount();
        public virtual bool OwnsPortraitPassword(int Pwd) => Pwd >= 0 && Pwd < PortraitPasswords.Count && PortraitPasswords[Pwd].Owned == 1;

        /// <summary>GetPasswordNotOwnedDlgTag: Hermione's lines (Rand(1) is always 0 — Ron's are never chosen, as in the
        /// script) — a shortcut's (Password ≥ 8) or a password's; the choice from FxRandom (see the file note).</summary>
        public virtual string GetPasswordNotOwnedDlgTag(int Password)
        {
            var fx = new FxRandom(this, 31 + Password);
            if (fx.Rand(1) == 0)
                return Password >= 8 ? HermioneNoShortcutDlgTags[fx.Rand(HermioneNoShortcutDlgTags.Count)] : HermioneNoPwdDlgTags[fx.Rand(HermioneNoPwdDlgTags.Count)];
            return Password >= 8 ? RonNoShortcutDlgTags[fx.Rand(RonNoShortcutDlgTags.Count)] : RonNoPwdDlgTags[fx.Rand(RonNoPwdDlgTags.Count)];
        }

        public virtual string GetPasswordDlgTag(int Password) => PortraitPasswords[Password].PasswordDlgTag;
        public virtual string GetDescDlgTag(int Password) => Password >= 0 && Password < PortraitPasswords.Count ? PortraitPasswords[Password].DescDlgTag : "";

        public virtual void FindAllPP()
        {
            for (int i = 0; i < PortraitPasswords.Count; i++) { var d = PortraitPasswords[i]; d.Owned = 1; PortraitPasswords[i] = d; }
        }

        public virtual void EnablePortraitShortcuts()
        {
            for (int i = 8; i < PortraitPasswords.Count; i++) { var d = PortraitPasswords[i]; d.Owned = 1; PortraitPasswords[i] = d; }
        }

        public virtual void AddVendor() => VendorCount++;
        public virtual void RemoveVendor() => VendorCount--;
        public virtual int GetVendorCount() => VendorCount;

        /// <summary>SavePersistentData's values ("pp_&lt;n&gt;" = Owned) as one string: the owned indices.</summary>
        public string SaveOwned() => string.Join(",", Enumerable.Range(0, PortraitPasswords.Count).Where(i => PortraitPasswords[i].Owned == 1));

        /// <summary>RestorePersistentData: the owned flags carried over (every flag set from the string, as RestoreInt
        /// overwrites each of them).</summary>
        public void RestoreOwned(string owned)
        {
            if (owned == null) return;
            var set = owned.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out int v) ? v : -1).ToHashSet();
            for (int i = 0; i < PortraitPasswords.Count; i++) { var d = PortraitPasswords[i]; d.Owned = set.Contains(i) ? 1 : 0; PortraitPasswords[i] = d; }
        }
    }

    public partial class PortraitPasswordTrigger
    {
        public override void Activate(Actor Other, Pawn Instigator)
        {
            bool bSpeak = Other is KWPawn kp && kp.bIsMainPlayer;
            var ppm = Hp3Game.PortraitPasswordManagerOf(XLevel);
            CutLog.Add(XLevel, $"{ObjectName} Activate {Password} owned {ppm?.OwnsPortraitPassword((int)Password)} by {Other?.ObjectName}");
            if (ppm != null && ppm.OwnsPortraitPassword((int)Password))
            {
                base.Activate(Other, Instigator);
                if (bSpeak) InformValidPassword();
            }
            else if (bSpeak) InformNoPassword();
        }

        public virtual void InformValidPassword()
        {
            var speaker = XLevel.Level.PlayerHeroActor as HPHeroPawn;
            string tag = Hp3Game.PortraitPasswordManagerOf(XLevel).GetPasswordDlgTag((int)Password);
            speaker?.DeliverLocalizedDialog(tag, true, 0f, "HPDialog", null, true);
        }

        public virtual void InformNoPassword()
        {
            string tag = Hp3Game.PortraitPasswordManagerOf(XLevel).GetPasswordNotOwnedDlgTag((int)Password);
            Name speakerName = tag.ToUpperInvariant().Contains("_HER_") ? new Name("Hermione") : new Name("Ron");
            HPHeroPawn speaker = null;
            foreach (var hp in AllActors<HPHeroPawn>(speakerName)) { speaker = hp; break; }
            var fx = new FxRandom(this, 41);   // see the file note
            AnimName = new Name("ConversationTalk0" + (fx.Rand(4) + 1));
            speaker?.PlayAnim(AnimName);
            AnimName = new Name("ConversationListen0" + (fx.Rand(3) + 1));
            (XLevel.Level.PlayerHeroActor as KWPawn)?.PlayAnim(AnimName);
            speaker?.DeliverLocalizedDialog(tag, true, 0f, "HPDialog", null, true);
        }
    }

    public partial class HPAction_GivePortShortcuts
    {
        public override bool InitActionFor(KWCutController C)
        {
            Hp3Game.PortraitPasswordManagerOf(C.XLevel)?.EnablePortraitShortcuts();
            CutLog.Add(C.XLevel, "GivePortShortcuts");
            return false;
        }

        public override string GetActionString() => ActionString;
    }
}
