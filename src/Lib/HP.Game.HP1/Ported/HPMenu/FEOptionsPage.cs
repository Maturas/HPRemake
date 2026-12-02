using System;
using HP.Game.HP1.Engine;
using HP.Sim;
using Color = HP.Game.HP1.Core.Object.Color;

namespace HP.Game.HP1.FrontEnd
{
    /// <summary>Hand port of HPMenu.HPMenuOptionCombo: label right-aligned before the value box; hover/open textures.</summary>
    public class HPMenuOptionCombo : UWindowComboControl
    {
        public override void BeforePaint(Canvas C, float X, float Y)
        {
            base.BeforePaint(C, X, Y);
            WinHeight = 18;
            TextSize(C, Text, out float w, out float h);
            TextY = (WinHeight - h) / 2;
            TextX = WinWidth - w - 20 - EditBoxWidth;
            EditAreaDrawX = WinWidth - EditBoxWidth;
        }

        public override void Paint(Canvas C, float X, float Y)
        {
            if (!string.IsNullOrEmpty(Text))
            {
                C.DrawColor = TextColor;
                ClipText(C, TextX, TextY, Text);
                C.DrawColor = Rgb(255, 255, 255); // the hover/open textures are drawn untinted
            }
            if (bListVisible) DrawClippedTexture(C, WinWidth - EditBoxWidth, 1, new ObjRef("HPMenu.Icons.FEOverOptionTexture"));
            else if (MouseIsOver()) DrawClippedTexture(C, WinWidth - EditBoxWidth, 1, new ObjRef("HPMenu.Icons.FEOverOption3Texture"));
            // The edit box (HPMenuOptionEditBox) shows the value in the box: HPMenuOptionEditBox.Paint draws it at
            // Offset + 11 inside the edit box, which Combo_SetupSizes places at EditAreaDrawX + MiscBevelL[2].W (2).
            // HPMenuOptionEditBox draws with its own TextColor, which FEOptionsPage never sets (UWindowEditBox default: black).
            C.DrawColor = Rgb(0, 0, 0);
            ClipText(C, WinWidth - EditBoxWidth + 2 + 11, TextY, Value);
            C.DrawColor = Rgb(255, 255, 255);
        }
    }

    /// <summary>Hand port of HPMenu.HPMenuOptionHSlider: 134 wide, knob texture, hover track.</summary>
    public class HPMenuOptionHSlider : UWindowHSliderControl
    {
        ObjRef _over = new ObjRef("HPMenu.Icons.FEOverSliderTexture"), _knob = new ObjRef("HPMenu.Icons.FESliderKnobTexture");

        public override void Created()
        {
            base.Created();
            SliderWidth = 134;
            TrackWidth = 9;
            WinHeight = 25;
        }

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            // HPMenu.HPMenuOptionHSlider.BeforePaint does not call Super.BeforePaint and Paint sets no font: the label is
            // measured and drawn in the font the previous control left on the canvas (the original's Music/Sound Volume
            // labels come out in the Audio heading's bold font; front-end capture options_f00820).
            TextSize(C, Text, out float w, out float h);
            SliderDrawX = WinWidth - SliderWidth;
            TextX = SliderDrawX - w - 23;
            SliderDrawY = (WinHeight - 2) / 2;
            TextY = (WinHeight - h) / 2;
            TrackStart = SliderDrawX + (SliderWidth - TrackWidth) * ((Value - MinValue) / (MaxValue - MinValue));
        }

        public override void Paint(Canvas C, float X, float Y)
        {
            if (!string.IsNullOrEmpty(Text))
            {
                C.DrawColor = TextColor;
                ClipText(C, TextX, TextY, Text);
                C.DrawColor = Rgb(255, 255, 255);
            }
            if (MouseIsOver()) DrawClippedTexture(C, SliderDrawX, 8, _over);
            DrawClippedTexture(C, TrackStart, 0, _knob);
        }
    }

    /// <summary>Hand port of HPMenu.HPMenuOptionCheckBox: tick textures, text after the box.</summary>
    public class HPMenuOptionCheckBox : UWindowCheckbox
    {
        public override void BeforePaint(Canvas C, float X, float Y)
        {
            C.Font = Root.Fonts[Font];
            TextSize(C, Text, out float tw, out float th);
            WinHeight = Math.Max(th + 1, 16);
            ImageX = 0;
            TextX = 13 + 4;
            ImageY = (WinHeight - 12) / 2;
            TextY = (WinHeight - th) / 2;
            string s = bChecked ? "Checked" : "Unchecked";
            UpTexture = new ObjRef($"HPMenu.Icons.FEOptionTick{s}Tex");
            DownTexture = OverTexture = new ObjRef($"HPMenu.Icons.FEOptionTick{s}OverTex");
            DisabledTexture = ObjRef.None;
        }

        public override void Paint(Canvas C, float X, float Y) => base.Paint(C, X, Y);
    }

    /// <summary>Hand port of HPMenu.HPMenuRaisedButton: an 18-high button with the text offset from the side.</summary>
    public class HPMenuRaisedButton : UWindowButton
    {
        public int textOffsetX = 11; // HPMenu.HPMenuRaisedButton.default.textOffsetX

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            base.BeforePaint(C, X, Y);
            WinHeight = 18;
            TextSize(C, Text, out float w, out float h);
            TextY = (WinHeight - h) / 2;
            TextX = Align switch { TextAlign.TA_Right => WinWidth - w - textOffsetX, TextAlign.TA_Center => (WinWidth - w) / 2, _ => textOffsetX };
        }
    }

    /// <summary>
    /// Hand port of HPMenu.FEOptionsPage (layout, controls, key rows, the video-change confirmation), mapped onto the
    /// remake's settings (owner 2026-11-12; ours stay the source of truth, <see cref="IFrontEndOptions"/>):
    /// Resolution → our resolution; Music/Sound volume → our music / effects+voice volumes; the six key rows → our
    /// keyboard bindings (the host captures the next key). **Not the original**: Colour depth only offers 32 bit;
    /// Texture detail, Object detail, Brightness, Mouse sensitivity, Auto jump and Invert broom have no setting in the
    /// remake and keep a page-local value; a labelled "All settings (remake)" button opens our settings pages.
    /// </summary>
    public class FEOptionsPage : baseFEPage
    {
        public bool bInitialized;
        bool _slidersSet;
        public string OldSettings = "";
        public UWindowButton OptionsLabel;
        public UWindowLabelControl VideoLabel, AudioLabel, ControlLabel, MouseHiLabel, MouseLoLabel;
        public HPMenuOptionCombo ResolutionCombo, ColorDepthCombo, TextureDetailCombo, ObjectDetailCombo;
        public HPMenuOptionHSlider BrightnessSlider, SensitivitySlider, MusicVolumeSlider, SoundVolumeSlider;
        public readonly UWindowLabelControl[] KeyNames = new UWindowLabelControl[8];
        public readonly HPMenuRaisedButton[] KeyButtons = new HPMenuRaisedButton[8];
        public HPMenuOptionCheckBox AutoJumpCheck, InvertBroomCheck;
        public HPMessageBox ConfirmSettings;
        public UWindowSmallButton RemakeSettingsButton;
        public int Selection = -1;
        public bool bPolling;
        public ObjRef buttonClickSound;
        Color PurpleColour, BlueColour;
        readonly int[] vertSpacing = new int[8];
        readonly HP.Game.HP1.HPMenu.FEOptionsPage _d = new HP.Game.HP1.HPMenu.FEOptionsPage();

        string Text(string id, string fallback)
        {
            string s = GetLocalizedString(id);
            return string.IsNullOrEmpty(s) || s.StartsWith("<", StringComparison.Ordinal) ? fallback : s;
        }

        string Pickup(string key, string fallback)
        {
            string s = Localize("all", key, "Pickup");
            return string.IsNullOrEmpty(s) || s.StartsWith("<", StringComparison.Ordinal) ? fallback : s;
        }

        IFrontEndOptions Opt => Console.Host?.Options;

        public override void Created()
        {
            PurpleColour = _d.PurpleColour;
            BlueColour = _d.BlueColour;
            Array.Copy(_d.vertSpacing, vertSpacing, 8);
            string[] detail = { Text("options_06", _d.DetailLevel[0]), Text("options_07", _d.DetailLevel[1]), Text("options_08", _d.DetailLevel[2]), Text("options_10", _d.DetailLevel[3]), Text("options_11", _d.DetailLevel[4]) };
            string[] labels = { Text("options_21", _d.LabelList[0]), Text("options_22", _d.LabelList[1]), Text("options_23", _d.LabelList[2]), Text("options_24", _d.LabelList[3]),
                                Text("options_25", _d.LabelList[4]), Text("options_26", _d.LabelList[5]), Text("flying_02", _d.LabelList[6]), Text("flying_03", _d.LabelList[7]) };

            OptionsLabel = CreateControl<UWindowButton>(264 - 140, 17, 280, 25);
            OptionsLabel.SetText(Text("options_01", _d.optionsText));
            OptionsLabel.Align = TextAlign.TA_Center;
            OptionsLabel.SetFont(F_HPMenuLarge);
            OptionsLabel.TextColor = PurpleColour;
            OptionsLabel.bNotFocusable = true;

            const int offsetX = 46, offsetY = 11;
            int ctlX = 160 - offsetX, labelX = 0, ctlY = 60 - offsetY, ctlW = 134, ctlH = 17, labelWidth = ctlX - labelX, I = 0;
            VideoLabel = Label(ctlX + 53, ctlY, ctlW, Pickup("videoText", _d.videoText), F_Bold, BlueColour);
            ctlY = 87 - offsetY;
            ResolutionCombo = Combo(labelX, ctlY, ctlX + ctlW - labelX, Text("options_02", _d.ResolutionText), ctlW); ctlY += vertSpacing[I++];
            ColorDepthCombo = Combo(labelX, ctlY, ctlX + ctlW - labelX, Text("options_03", _d.ColorDepthText), ctlW); ctlY += vertSpacing[I++];
            TextureDetailCombo = Combo(labelX, ctlY, ctlX + ctlW - labelX, Text("options_05", _d.TextureDetailText), ctlW); ctlY += vertSpacing[I++];
            TextureDetailCombo.AddItem(detail[1], "High"); TextureDetailCombo.AddItem(detail[2], "Medium"); TextureDetailCombo.AddItem(detail[3], "Low");
            ObjectDetailCombo = Combo(labelX, ctlY, ctlX + ctlW - labelX, Text("options_12", _d.ObjectDetailText), ctlW); ctlY += vertSpacing[I++];
            foreach (var s in detail) ObjectDetailCombo.AddItem(s);
            ctlY -= 1;
            BrightnessSlider = Slider(labelX, ctlY, ctlX + ctlW - labelX + 4, Text("options_04", _d.BrightnessText), 2, 10, 1); BrightnessSlider.bNoSlidingNotify = true; ctlY += 33;
            SensitivitySlider = Slider(labelX, ctlY, ctlX + ctlW - labelX + 4, Text("options_17", "Mouse Speed"), 0.2f, 10, 0.2f); SensitivitySlider.bNoSlidingNotify = true; ctlY += 27;
            MouseHiLabel = Label(ctlX + 115, ctlY, ctlW, Text("options_07", _d.mouseHiText), F_Normal, PurpleColour);
            MouseLoLabel = Label(ctlX, ctlY, ctlW, Text("options_10", _d.mouseLoText), F_Normal, PurpleColour);
            ctlY += 28;
            AudioLabel = Label(ctlX + 53, ctlY, ctlW, Text("options_13", _d.audioText), F_Bold, BlueColour);
            ctlY += 26;
            MusicVolumeSlider = Slider(labelX, ctlY, ctlX + ctlW - labelX + 4, Text("options_14", _d.MusicVolumeText), 0, 255, 32); ctlY += 37;
            SoundVolumeSlider = Slider(labelX, ctlY, ctlX + ctlW - labelX + 4, Text("options_15", _d.SoundVolumeText), 0, 255, 32);
            if (Opt != null) { MusicVolumeSlider.SetValue(Opt.MusicVolume, true); SoundVolumeSlider.SetValue(Opt.SoundVolume, true); }

            // right-hand page
            ctlY = 60 - offsetY; ctlX = 330 - offsetX; labelX = 485 - offsetX;
            ControlLabel = Label(labelX - 100, ctlY, ctlW, Text("options_16", _d.controlText), F_Bold, BlueColour);
            ctlY = 88 - offsetY;
            for (I = 0; I < 8; I++)
            {
                KeyNames[I] = Label(labelX, ctlY, labelWidth, labels[I], F_Normal, PurpleColour);
                var b = CreateControl<HPMenuRaisedButton>(ctlX, ctlY, ctlW, ctlH);
                b.DownTexture = b.DisabledTexture = new ObjRef("HPMenu.Icons.FEOverOptionTexture");
                b.OverTexture = new ObjRef("HPMenu.Icons.FEOverOption3Texture");
                b.SetFont(F_Normal);
                b.bAcceptsFocus = false;
                b.bIgnoreLDoubleClick = b.bIgnoreMDoubleClick = b.bIgnoreRDoubleClick = true;
                // The key buttons keep UWindowButton's default TextColor (black): FEOptionsPage sets it only on the labels.
                buttonClickSound = b.DownSound;
                b.DownSound = ObjRef.None;
                KeyButtons[I] = b;
                ctlY += vertSpacing[I];
            }
            AutoJumpCheck = Check(ctlX, ctlY, Pickup("AutoJumpText", _d.AutoJumpText)); ctlY += 20;
            InvertBroomCheck = Check(ctlX, ctlY, Text("flying_04", _d.InvertBroomText));

            // Not the original: our settings pages (all display, graphics, audio, controller and co-op settings).
            RemakeSettingsButton = CreateControl<UWindowSmallButton>(20, 408, 220, 16);
            RemakeSettingsButton.SetFont(F_Bold);
            RemakeSettingsButton.TextColor = BlueColour;
            RemakeSettingsButton.bColorOver = true;
            RemakeSettingsButton.OverColor = Rgb(250, 5, 5);
            RemakeSettingsButton.SetText("All settings (remake)...");
            LoadAvailableSettings();
        }

        UWindowLabelControl Label(float x, float y, float w, string text, int font, Color c)
        {
            var l = CreateControl<UWindowLabelControl>(x, y, w, 1);
            l.SetText(text); l.SetFont(font); l.TextColor = c;
            return l;
        }

        HPMenuOptionCombo Combo(float x, float y, float w, string text, float boxW)
        {
            var c = CreateControl<HPMenuOptionCombo>(x, y, w, 1);
            c.SetText(text); c.SetFont(F_Normal); c.SetEditable(false); c.EditBoxWidth = boxW; c.TextColor = PurpleColour;
            return c;
        }

        HPMenuOptionHSlider Slider(float x, float y, float w, string text, float min, float max, float step)
        {
            var s = CreateControl<HPMenuOptionHSlider>(x, y, w, 1);
            s.SetRange(min, max, step); s.SetText(text); s.SetFont(F_Normal); s.TextColor = PurpleColour;
            return s;
        }

        HPMenuOptionCheckBox Check(float x, float y, string text)
        {
            var c = CreateControl<HPMenuOptionCheckBox>(x, y, 160, 1);
            c.SetText(text); c.SetFont(F_Normal); c.TextColor = PurpleColour;
            return c;
        }

        /// <summary>HPMenu.FEOptionsPage.BeforePaint: the key rows show their bound keys.</summary>
        public override void BeforePaint(Canvas C, float X, float Y)
        {
            for (int i = 0; i < 8; i++) KeyButtons[i].SetText(bPolling && Selection == i ? "" : Opt?.KeyLabel(i) ?? "");
            if (bPolling && Opt != null && !Opt.KeyCaptureActive) { bPolling = false; if (Selection >= 0) KeyButtons[Selection].bDisabled = false; }
        }

        public override void PreSwitchPage() => LoadAvailableSettings();

        /// <summary>HPMenu.FEOptionsPage.LoadAvailableSettings: the current values into the controls.</summary>
        public void LoadAvailableSettings()
        {
            bInitialized = false;
            ResolutionCombo.Clear();
            if (Opt != null) foreach (var r in Opt.Resolutions()) ResolutionCombo.AddItem(r);
            ResolutionCombo.SetValue(Opt?.CurrentResolution() ?? "640x480");
            ColorDepthCombo.Clear();
            ColorDepthCombo.AddItem("32 " + Pickup("BitsText", _d.BitsText), "32");
            ColorDepthCombo.SetValue("32 " + Pickup("BitsText", _d.BitsText), "32");
            if (TextureDetailCombo.Value.Length == 0) TextureDetailCombo.SetSelectedIndex(0);
            if (ObjectDetailCombo.Value.Length == 0) ObjectDetailCombo.SetSelectedIndex(0);
            // Page-local defaults (no remake setting): the original reads ViewportManager Brightness × 10 (0.5 → 5) and
            // PlayerPawn.MouseSensitivity (3). SetRange already clamped the sliders' 0 to their minimum (2 / 0.2), so the old
            // "Value == 0" test never fired and both knobs sat at the far left (M4.11, frontend_compare_08).
            if (!_slidersSet) { BrightnessSlider.SetValue(5, true); SensitivitySlider.SetValue(3, true); _slidersSet = true; }
            if (Opt != null) { MusicVolumeSlider.SetValue(Opt.MusicVolume, true); SoundVolumeSlider.SetValue(Opt.SoundVolume, true); }
            bInitialized = true;
        }

        /// <summary>HPMenu.FEOptionsPage.SettingsChanged: apply the resolution and ask (20 s) whether to keep it.</summary>
        void SettingsChanged()
        {
            if (!bInitialized || Opt == null) return;
            OldSettings = Opt.CurrentResolution();
            string n = ResolutionCombo.GetValue();
            if (n == OldSettings) return;
            Opt.SetResolution(n);
            LoadAvailableSettings();
            ConfirmSettings = doHPMessageBox(Pickup("ConfirmSettingsText", _d.ConfirmSettingsText), GetLocalizedString("main_menu_09"), GetLocalizedString("main_menu_10"), 20);
        }

        public override void WindowDone(UWindowWindow W)
        {
            if (W != ConfirmSettings) return;
            if (ConfirmSettings.Result.Length == 0 || ConfirmSettings.Result == GetLocalizedString("main_menu_10"))
            {
                Opt?.SetResolution(OldSettings);
                LoadAvailableSettings();
                doHPMessageBox(Pickup("ConfirmSettingsCancelText", _d.ConfirmSettingsCancelText), "Okay");
            }
            ConfirmSettings = null;
        }

        public void PlayClick() { if (!buttonClickSound.IsNone) Console.PlaySound(buttonClickSound, HPConsole.SLOT_Interact); }

        /// <summary>HPMenu.FEOptionsPage.KeyEvent: while a key row is polling, the host captures the key (our bindings).</summary>
        public override bool KeyEvent(byte KeyNo, byte Action, float Delta)
        {
            if (bPolling && Action == IST.Press && KeyNo >= 5) return true; // the host's rebind takes the key
            return base.KeyEvent(KeyNo, Action, Delta);
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            base.Notify(C, E);
            if (E == DE_Change && bInitialized && Opt != null)
            {
                if (C == ResolutionCombo || C == ColorDepthCombo) SettingsChanged();
                else if (C == MusicVolumeSlider) Opt.MusicVolume = (int)MusicVolumeSlider.Value;
                else if (C == SoundVolumeSlider) Opt.SoundVolume = (int)SoundVolumeSlider.Value;
                // Texture/Object detail, Brightness, Sensitivity, Auto jump, Invert broom: page-local (no remake setting).
            }
            if (E != DE_Click) return;
            if (C == RemakeSettingsButton) { Opt?.ShowRemakeSettings(); return; }
            for (int i = 0; i < 8; i++)
            {
                if (C != KeyButtons[i]) continue;
                PlayClick();
                if (i >= 6 || Opt == null) return; // broom rows: no keyboard action in the remake yet
                Selection = i;
                bPolling = true;
                KeyButtons[i].bDisabled = true;
                int row = i;
                Opt.BeginKeyCapture(row, () => { bPolling = false; KeyButtons[row].bDisabled = false; });
                return;
            }
        }
    }
}
