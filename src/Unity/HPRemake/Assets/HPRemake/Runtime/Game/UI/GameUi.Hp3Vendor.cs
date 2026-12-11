using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// H3.25 (hp3content17): Fred and George's vendor page — HGame.HPPageVendor (work/hp3/src/HGame/HPPageVendor.uc), opened
    /// by VendorManager's AuthorizeTransaction / InsufficientFunds (the simulation side: Ported/HGame/Vendor.cs). Laid out at
    /// the original fractions of the screen: the page (0.18, 0.07333, 0.64, 0.85333) on HP3_Menu.A_Misc.Popup; imgItem
    /// ((400 − 64) / 800, 55 / 600, 128 / 800, 0.21333: the password's portrait, HP3_Menu.A_Menu.Portrait_&lt;name&gt; by its
    /// description tag); lblInfo0 (150 / 800, 0.32, 500 / 800, 0.04: vendor_popup_18 "Portrait Password"); lblInfo1 (170 / 800,
    /// 0.37, 460 / 800, 0.2: the password's description vendor_popup_3 … 11); lblInfo2 under it (vendor_popup_21 when the
    /// hero cannot afford it); imgCash (0.125, 0.625, 0.16, 0.21333: the currency's picture); the cost centred at (272, 508)
    /// of 800 × 600 (Vendor_OnDraw); btnYes (0.5390625, 0.765625, 0.16, 0.04: Vendor_Popup_1 "Buy", hidden when unaffordable)
    /// and btnNo (0.5390625, 0.84375: Vendor_Popup_2 "Don't Buy", or Shared_Menu_0008 "OK"). A click → Hp3Simulation.VendorClick
    /// between ticks. Only the host / offline game shows it (player 1's page).
    /// **Not the original (labelled):** text buttons and labels in HPHud.GetMenuTextColor (the GUI styles of the page's
    /// default subobjects are not read); imgScroll (0.125, 0.875, 0.16, 0.0625) is drawn with A_Misc.Scroll (**uncertain**:
    /// its image is a default subobject's); the cost is drawn without DrawShadowText's shadow. Only the portrait password's
    /// content was filled in at first; H3.27 adds the wizard cards (the card's
    /// default Skins[0], WizardName_/WizardDesc_ by its dialogId), the cakes, pasties and frogs.
    /// </summary>
    public sealed partial class GameUi
    {
        VisualElement _hp3Vendor;
        /// <summary>The vendor page is shown (tests).</summary>
        public bool Hp3VendorPageOpen => _hp3Vendor != null && _hp3Vendor.parent != null;

        static string PortraitOf(string descTag)
        {
            switch (descTag)
            {
                case "vendor_popup_3": return "HesperStarkley";
                case "vendor_popup_4": return "GloverHipworth";
                case "vendor_popup_6": return "Mopsus";
                case "vendor_popup_7": return "BertieBott";
                case "vendor_popup_8": return "DerwentShimpling";
                case "vendor_popup_9": return "TillyToke";
                case "vendor_popup_10": return "BridgetWenlock";
                case "vendor_popup_11": return "LeopoldinaSmethwyck";
            }
            return null;
        }

        void UpdateHp3VendorPage()
        {
            var sim = Session?.Hp3Sim;
            var vm = sim != null && Session.Role != NetRole.Client ? sim.VendorPage : null;
            if (vm == null) { if (_hp3Vendor != null) CloseHp3Vendor(); return; }
            if (Hp3VendorPageOpen) return;
            OpenPage("", () => Hp3VendorClick(false));
            _page.style.display = DisplayStyle.None;
            CurrentPage = "HP3 vendor";
            var root = new VisualElement { name = "hp3-vendor" };
            Frac(root, 0, 0, 1, 1);
            var box = new VisualElement { name = "hp3-vendor-box", pickingMode = PickingMode.Ignore };
            Frac(box, 0.18f, 0.0733333f, 0.64f, 0.8533333f);
            var pop = Hp3MenuTexture("HP3_Menu.A_Misc.Popup");
            if (pop != null) { box.style.backgroundImage = new StyleBackground(pop); box.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; }
            else box.style.backgroundColor = new Color(0.85f, 0.78f, 0.6f, 1f);
            root.Add(box);

            Label Lbl(string text, float l, float t, float w, float h, int size, string name)
            {
                var x = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
                Frac(x, l, t, w, h);
                x.style.fontSize = size; x.style.color = MenuText; x.style.unityTextAlign = TextAnchor.MiddleCenter; x.style.whiteSpace = WhiteSpace.Normal;
                root.Add(x);
                return x;
            }
            void Img(string tex, float l, float t, float w, float h, string name)
            {
                var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Frac(e, l, t, w, h);
                var tx = tex != null ? Hp3MenuTexture(tex) : null;
                if (tx != null) { e.style.backgroundImage = new StyleBackground(tx); e.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit; }
                root.Add(e);
            }

            var item = vm.item;
            string desc = null;
            if (item is HP.Game.HP3.HGame.VI_PortraitPassword)
            {
                var ppm = HP.Game.HP3.kwGame.Hp3Game.PortraitPasswordManagerOf(sim.World);
                desc = ppm.GetDescDlgTag(ppm.GetNextPortraitPwd());
                Lbl(Hp3Text("vendor_popup_18"), 150f / 800f, 0.32f, 500f / 800f, 0.04f, 22, "hp3-vendor-info0");
                Lbl(Hp3Text(desc ?? ""), 170f / 800f, 0.37f, 460f / 800f, 0.2f, 18, "hp3-vendor-info1");
                string portrait = PortraitOf(desc);
                Img(portrait != null ? "HP3_Menu.A_Menu.Portrait_" + portrait : null, (400f - 64f) / 800f, 55f / 600f, 128f / 800f, 0.21333f, "hp3-vendor-item");
            }
            else if (item is HP.Game.HP3.HGame.VI_WizardCard vic && vic.WizardCardClass != null)
            {
                // H3.27: VI_WizardCard / VI_FinalWizardCard / VI_StudentWizardCard — the card's picture and its name and text.
                int id = HP.Game.HP3.kwGame.Hp3Game.Defaults<HP.Game.HP3.HGame.WizardCard>(vic.WizardCardClass).dialogId;
                desc = "WizardDesc_" + id;
                Lbl(Hp3Text("WizardName_" + id), 150f / 800f, 0.32f, 500f / 800f, 0.04f, 22, "hp3-vendor-info0");
                Lbl(Hp3Text(desc), 170f / 800f, 0.37f, 460f / 800f, 0.2f, 18, "hp3-vendor-info1");
                Img(sim.DefaultSkin0(vic.WizardCardClass), (400f - 64f) / 800f, 55f / 600f, 128f / 800f, 0.21333f, "hp3-vendor-item");
            }
            else if (item is HP.Game.HP3.HGame.VI_CauldronCake || item is HP.Game.HP3.HGame.VI_PumpkinPasty || item is HP.Game.HP3.HGame.VI_ChocolateFrog)
            {
                // H3.27: the cakes (vendor_popup_16/17), the pasties (14/15), the frogs (12/13).
                int k = item is HP.Game.HP3.HGame.VI_CauldronCake ? 16 : item is HP.Game.HP3.HGame.VI_PumpkinPasty ? 14 : 12;
                desc = "vendor_popup_" + (k + 1);
                Lbl(Hp3Text("vendor_popup_" + k), 150f / 800f, 0.32f, 500f / 800f, 0.04f, 22, "hp3-vendor-info0");
                Lbl(Hp3Text(desc), 170f / 800f, 0.37f, 460f / 800f, 0.2f, 18, "hp3-vendor-info1");
                Img(k == 16 ? "HP3_Menu.A_Misc.CauldronCakes" : k == 14 ? "HP3_Menu.A_Misc.PumpkinPasties" : "HP3_Menu.A_Misc.CocoFrog", (400f - 64f) / 800f, 55f / 600f, 128f / 800f, 0.21333f, "hp3-vendor-item");
            }
            if (!vm.bIsItemSaleable) Lbl(Hp3Text("vendor_popup_21"), 170f / 800f, 0.57f, 460f / 800f, 0.04f, 18, "hp3-vendor-info2");
            string cash = item == null ? null : item.CurrencyType == HP.Game.HP3.HGame.WizardCardManager.ECurrency.Jellybeans ? "HP3_Menu.A_Misc.Beans"
                : item.CurrencyType == HP.Game.HP3.HGame.WizardCardManager.ECurrency.CauldronCakes ? "HP3_Menu.A_Misc.CauldronCakes" : "HP3_Menu.A_Misc.PumpkinPasties";
            Img(cash, 0.125f, 0.625f, 0.16f, 0.21333f, "hp3-vendor-cash");
            Img("HP3_Menu.A_Misc.Scroll", 0.125f, 0.875f, 0.16f, 0.0625f, "hp3-vendor-scroll");
            var cost = Lbl((item?.cost ?? 0).ToString(), 272f / 800f - 0.08f, 508f / 600f - 0.03f, 0.16f, 0.06f, 22, "hp3-vendor-cost");

            Button Btn(string key, float top, bool yes, string name)
            {
                var b = new Button(() => Hp3VendorClick(yes)) { text = Hp3Text(key), name = name, focusable = true };
                Frac(b, 0.5390625f, top, 0.16f, 0.04f);
                b.style.fontSize = 16; b.style.backgroundColor = BtnBg; b.style.color = Ink;
                Border(b, Line, 1, 3);
                Highlight(b, Line);
                root.Add(b);
                return b;
            }
            Button focus;
            if (vm.bIsItemSaleable)
            {
                focus = Btn("Vendor_Popup_1", 0.765625f, true, "hp3-vendor-yes");
                Btn("Vendor_Popup_2", 0.84375f, false, "hp3-vendor-no");
            }
            else focus = Btn("Shared_Menu_0008", 0.84375f, false, "hp3-vendor-no");
            _hp3Vendor = root;
            _menu.Add(root);
            focus.schedule.Execute(() => focus.Focus());
            focus.Focus();
            Debug.Log($"[HP3] vendor page: {item?.GetType().Name} {desc} cost {item?.cost} saleable {vm.bIsItemSaleable}");
        }

        /// <summary>HPPageVendor.InternalOnClick: Yes (Buy) / No (Don't Buy, or OK when unaffordable).</summary>
        public void Hp3VendorClick(bool yes)
        {
            bool ok = Session?.Hp3Sim != null && Session.Hp3Sim.VendorClick(yes);
            Debug.Log($"[HP3] vendor page: {(yes ? "Yes" : "No")} {ok}");
            if (ok) CloseHp3Vendor();
        }

        void CloseHp3Vendor()
        {
            if (_hp3Vendor != null) { _hp3Vendor.RemoveFromHierarchy(); _hp3Vendor = null; }
            if (_page != null) _page.style.display = DisplayStyle.Flex;
            if (CurrentPage == "HP3 vendor") CloseMenu();
        }
    }
}
