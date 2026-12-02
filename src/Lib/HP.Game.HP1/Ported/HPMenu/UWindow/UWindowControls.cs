using System;
using System.Collections.Generic;
using HP.Game.HP1.Engine;
using HP.Sim;
using Color = HP.Game.HP1.Core.Object.Color;

namespace HP.Game.HP1.FrontEnd
{
    /// <summary>Hand port of UWindow.UWindowDialogControl: a control that notifies its dialog (Register/Notify), text, font, colour.</summary>
    public class UWindowDialogControl : UWindowWindow
    {
        public UWindowDialogClientWindow NotifyWindow;
        public string Text = "";
        public int Font;
        public Color TextColor;
        public TextAlign Align;
        public float TextX, TextY;
        public bool bHasKeyboardFocus, bNoKeyboard;
        public string HelpText = "";
        public UWindowDialogControl TabNext, TabPrev;

        public override void Created() { if (!bNoKeyboard) SetAcceptsFocus(); }
        public override void KeyFocusEnter() { base.KeyFocusEnter(); bHasKeyboardFocus = true; }
        public override void KeyFocusExit() { base.KeyFocusExit(); bHasKeyboardFocus = false; }
        public virtual void SetHelpText(string t) => HelpText = t;
        public virtual void SetText(string NewText) => Text = NewText ?? "";
        public override void BeforePaint(Canvas C, float X, float Y) { base.BeforePaint(C, X, Y); C.Font = Root.Fonts[Font]; }
        public virtual void SetFont(int NewFont) => Font = NewFont;
        public virtual void SetTextColor(Color NewColor) => TextColor = NewColor;
        public virtual void Register(UWindowDialogClientWindow W) { NotifyWindow = W; Notify(DE_Created); }
        public virtual void Notify(byte E) => NotifyWindow?.Notify(this, E);

        /// <summary>UWindow.UWindowDialogControl.KeyDown: Tab moves to the next visible control.</summary>
        public override void KeyDown(int Key, float X, float Y)
        {
            if (Key == IK.Tab && TabNext != null)
            {
                var n = TabNext;
                while (n != this && !n.bWindowVisible) n = n.TabNext;
                n.ActivateWindow(0, false);
                return;
            }
            base.KeyDown(Key, X, Y);
        }

        public override void MouseMove(float X, float Y) { base.MouseMove(X, Y); Notify(DE_MouseMove); }
        public override void MouseEnter() { base.MouseEnter(); Notify(DE_MouseEnter); }
        public override void MouseLeave() { base.MouseLeave(); Notify(DE_MouseLeave); }
    }

    /// <summary>
    /// Hand port of UWindow.UWindowButton (HP1's version: shadowed text, hover colour, click sound
    /// HPSounds.menu_sfx.menu_click). Up/Down/Over/Disabled textures drawn unscaled (or stretched / by region).
    /// </summary>
    public class UWindowButton : UWindowDialogControl
    {
        public bool bDisabled, bStretched, bUseRegion, bShadowText, bColorOver;
        public ObjRef UpTexture, DownTexture, DisabledTexture, OverTexture;
        public Region UpRegion, DownRegion, DisabledRegion, OverRegion;
        public float RegionScale = 1f, ImageX, ImageY;
        public string ToolTipString = "";
        public ObjRef OverSound, DownSound;
        public Color OverColor;
        /// <summary>Not the original: a decorative button (title, label) the gamepad navigation skips.</summary>
        public bool bNotFocusable;

        public override void Created()
        {
            base.Created();
            ImageX = ImageY = TextX = TextY = 0;
            RegionScale = 1;
            DownSound = new ObjRef("HPSounds.menu_sfx.menu_click");
        }

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            C.Font = Root.Fonts[Font];
            TextSize(C, RemoveAmpersand(Text), out float w, out float h);
            TextX = Align switch { TextAlign.TA_Right => WinWidth - w, TextAlign.TA_Center => (WinWidth - w) / 2, _ => 0 };
            TextY = (WinHeight - h) / 2;
        }

        void DrawImage(Canvas C, ObjRef tex, Region r)
        {
            if (tex.IsNone) return;
            if (bUseRegion) DrawStretchedTextureSegment(C, ImageX, ImageY, r.W * RegionScale, r.H * RegionScale, r.X, r.Y, r.W, r.H, tex);
            else if (bStretched) DrawStretchedTexture(C, ImageX, ImageY, WinWidth, WinHeight, tex);
            else DrawClippedTexture(C, ImageX, ImageY, tex);
        }

        /// <summary>UWindow.UWindowButton.Paint.</summary>
        public override void Paint(Canvas C, float X, float Y)
        {
            C.Font = Root.Fonts[Font];
            if (bDisabled) DrawImage(C, DisabledTexture, DisabledRegion);
            else if (bMouseDown) DrawImage(C, DownTexture, DownRegion);
            else if (MouseIsOver()) DrawImage(C, OverTexture, OverRegion);
            else DrawImage(C, UpTexture, UpRegion);
            if (!string.IsNullOrEmpty(Text))
            {
                if (bShadowText)
                {
                    C.DrawColor = Rgb(0, 0, 0);
                    ClipText(C, TextX + 1, TextY + 1, Text, true);
                }
                C.DrawColor = MouseIsOver() && bColorOver ? OverColor : TextColor;
                ClipText(C, TextX, TextY, Text, true);
                C.DrawColor = Rgb(255, 255, 255);
            }
        }

        public override void MouseLeave() { base.MouseLeave(); if (!string.IsNullOrEmpty(ToolTipString)) ToolTip(""); }

        public override void MouseEnter()
        {
            base.MouseEnter();
            if (!string.IsNullOrEmpty(ToolTipString)) ToolTip(ToolTipString);
            if (!bDisabled && !OverSound.IsNone) Console?.PlaySound(OverSound, HPConsole.SLOT_Interface);
        }

        /// <summary>UWindow.UWindowButton.Click: notifies DE_Click, then the down sound (also notifies a disabled button, as the original).</summary>
        public override void Click(float X, float Y)
        {
            Notify(DE_Click);
            if (!bDisabled && !DownSound.IsNone) Console?.PlaySound(DownSound, HPConsole.SLOT_None);
        }

        public override void DoubleClick(float X, float Y) => Notify(DE_DoubleClick);
        public override void RClick(float X, float Y) => Notify(DE_RClick);
        public override void MClick(float X, float Y) => Notify(DE_MClick);

        /// <summary>HP1's UWindowButton.KeyDown: Space does nothing (the press/release was removed), other keys go up.</summary>
        public override void KeyDown(int Key, float X, float Y)
        {
            if (Key == IK.Space) return;
            base.KeyDown(Key, X, Y);
        }
    }

    /// <summary>Hand port of UWindow.UWindowSmallButton: no keyboard focus, 16 high, text pressed in by 1 pixel.</summary>
    public class UWindowSmallButton : UWindowButton
    {
        public override void Created()
        {
            bNoKeyboard = true;
            base.Created();
            ToolTipString = "";
            SetText("");
            SetFont(F_Normal);
            WinHeight = 16;
        }

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            C.Font = Root.Fonts[Font];
            TextSize(C, RemoveAmpersand(Text), out float w, out float h);
            TextX = Align switch { TextAlign.TA_Right => WinWidth - w, TextAlign.TA_Center => (WinWidth - w) / 2, _ => 0 };
            TextY = (WinHeight - h) / 2;
            if (bMouseDown) { TextX += 1; TextY += 1; }
        }

        public override void Paint(Canvas C, float X, float Y)
        {
            LookAndFeel?.Button_DrawSmallButton(this, C);
            base.Paint(C, X, Y);
        }
    }

    /// <summary>Hand port of UWindow.UWindowLabelControl: text only; height follows the font.</summary>
    public class UWindowLabelControl : UWindowDialogControl
    {
        public bool bShadowText;

        public override void Created() { TextX = 0; TextY = 0; }

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            base.BeforePaint(C, X, Y);
            TextSize(C, Text, out float w, out float h);
            WinHeight = h + 1;
            TextY = (WinHeight - h) / 2;
            if (Align == TextAlign.TA_Center) TextX = (WinWidth - w) / 2;
            else if (Align == TextAlign.TA_Right) TextX = WinWidth - w;
        }

        public override void Paint(Canvas C, float X, float Y)
        {
            if (string.IsNullOrEmpty(Text)) return;
            C.Font = Root.Fonts[Font];
            if (bShadowText) { C.DrawColor = Rgb(0, 0, 0); ClipText(C, TextX + 1, TextY + 1, Text); }
            C.DrawColor = TextColor;
            ClipText(C, TextX, TextY, Text);
            C.DrawColor = Rgb(255, 255, 255);
        }
    }

    /// <summary>Hand port of UWindow.UWindowCheckbox: toggles on release, notifies DE_Change.</summary>
    public class UWindowCheckbox : UWindowButton
    {
        public bool bChecked;

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            LookAndFeel?.Checkbox_SetupSizes(this, C);
            base.BeforePaint(C, X, Y);
        }

        public override void Paint(Canvas C, float X, float Y)
        {
            LookAndFeel?.Checkbox_Draw(this, C);
            base.Paint(C, X, Y);
        }

        public override void LMouseUp(float X, float Y)
        {
            if (!bDisabled && bMouseDown) { bChecked = !bChecked; Notify(DE_Change); }
            base.LMouseUp(X, Y);
        }
    }

    /// <summary>Hand port of UWindow.UWindowHSliderControl (value range/step, click steps, drag, Left/Right keys).</summary>
    public class UWindowHSliderControl : UWindowDialogControl
    {
        public float MinValue, MaxValue, Value, SliderWidth, SliderDrawX, SliderDrawY, TrackStart, TrackWidth;
        public float Step;
        public bool bSliding, bNoSlidingNotify;

        public override void Created() { base.Created(); SliderWidth = WinWidth / 2; TrackWidth = 4; }

        public void SetRange(float Min, float Max, float NewStep) { MinValue = Min; MaxValue = Max; Step = NewStep; Value = CheckValue(Value); }
        public float GetValue() => Value;

        public void SetValue(float NewValue, bool bNoNotify = false)
        {
            float old = Value;
            Value = CheckValue(NewValue);
            if (Value != old && !bNoNotify) Notify(DE_Change);
        }

        /// <summary>UWindow.UWindowHSliderControl.CheckValue: snaps to Step (Step is an int in the original: SetRange(0.2, 10, 0.2) gives 0 = continuous).</summary>
        public float CheckValue(float Test)
        {
            float v = Test;
            int step = (int)Step;
            if (step != 0) v = (int)(v / step + 0.5f) * step;
            if (v < MinValue) v = MinValue;
            if (v > MaxValue) v = MaxValue;
            return v;
        }

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            base.BeforePaint(C, X, Y);
            TextSize(C, Text, out float w, out float h);
            WinHeight = h + 1;
            switch (Align)
            {
                case TextAlign.TA_Left: SliderDrawX = WinWidth - SliderWidth; TextX = 0; break;
                case TextAlign.TA_Right: SliderDrawX = 0; TextX = WinWidth - w; break;
                default: SliderDrawX = (WinWidth - SliderWidth) / 2; TextX = (WinWidth - w) / 2; break;
            }
            SliderDrawY = (WinHeight - 2) / 2;
            TextY = (WinHeight - h) / 2;
            TrackStart = SliderDrawX + (SliderWidth - TrackWidth) * ((Value - MinValue) / (MaxValue - MinValue));
        }

        public override void LMouseUp(float X, float Y)
        {
            base.LMouseUp(X, Y);
            if (bNoSlidingNotify) Notify(DE_Change);
        }

        public override void LMouseDown(float X, float Y)
        {
            base.LMouseDown(X, Y);
            if (X >= TrackStart && X <= TrackStart + TrackWidth) { bSliding = true; Root.CaptureMouse(); }
            int step = (int)Step;
            if (X < TrackStart && X > SliderDrawX) SetValue(Value - (step != 0 ? step : 1));
            if (X > TrackStart + TrackWidth && X < SliderDrawX + SliderWidth) SetValue(Value + (step != 0 ? step : 1));
        }

        public override void MouseMove(float X, float Y)
        {
            base.MouseMove(X, Y);
            if (bSliding && bMouseDown) SetValue((X - SliderDrawX) / (SliderWidth - TrackWidth) * (MaxValue - MinValue) + MinValue, bNoSlidingNotify);
            else bSliding = false;
        }

        public override void KeyDown(int Key, float X, float Y)
        {
            int step = (int)Step;
            switch (Key)
            {
                case IK.Left: SetValue(Value - (step != 0 ? step : 1)); break;
                case IK.Right: SetValue(Value + (step != 0 ? step : 1)); break;
                case IK.Home: SetValue(MinValue); break;
                case IK.End: SetValue(MaxValue); break;
                default: base.KeyDown(Key, X, Y); break;
            }
        }
    }

    /// <summary>Hand port of UWindow.UWindowTextAreaControl (ring buffer of lines; no scroll bar: the book never sets one).</summary>
    public class UWindowTextAreaControl : UWindowDialogControl
    {
        public readonly string[] TextArea = new string[750];
        public string Prompt = "";
        /// <summary>UWindow.UWindowTextAreaControl.default.TextColor = white: the book's status line, the story-book text and
        /// the folio description draw white (front-end captures), only the message box sets its own colour.</summary>
        public UWindowTextAreaControl() { TextColor = UWindowWindow.Rgb(255, 255, 255); }
        public new int Font;
        public int BufSize = 750, Head, Tail, Lines, VisibleRows;

        public void AddText(string NewLine)
        {
            TextArea[Head] = NewLine ?? "";
            Head = (Head + 1) % BufSize;
            if (Head == Tail) Tail = (Tail + 1) % BufSize;
            Lines = Head - Tail;
            if (Lines < 0) Lines += BufSize;
        }

        public void SetPrompt(string p) => Prompt = p ?? "";
        public void Clear() { TextArea[0] = ""; Head = 0; Tail = 0; }
    }

    /// <summary>
    /// Hand port of UWindow.UWindowWrappedTextArea (KW's version): draws the last line added, word-wrapped;
    /// DontDrawIfMoreLines suppresses a draw that would need more lines.
    /// </summary>
    public class UWindowWrappedTextArea : UWindowTextAreaControl
    {
        public int NumLinesInLastDraw, DontDrawIfMoreLines;

        public override void Paint(Canvas C, float X, float Y)
        {
            C.Font = Root.Fonts[Font];
            C.DrawColor = TextColor;
            TextSize(C, "TEST", out _, out float yl);
            if (yl <= 0) return;
            VisibleRows = (int)(WinHeight / yl);
            int tempTail = Tail, line = Head;
            TextArea[line] = Prompt;
            string Prev(int l) => TextArea[(l - 1 + BufSize) % BufSize] ?? "";
            if (DontDrawIfMoreLines > 0)
            {
                int max = DontDrawIfMoreLines;
                DontDrawIfMoreLines = 0;
                NumLinesInLastDraw = WrapClipText(C, 2, 0, Prev(line), false, 0, 0, true);
                if (NumLinesInLastDraw > max) return;
            }
            for (int i = 0; i < VisibleRows; i++)
            {
                NumLinesInLastDraw = WrapClipText(C, 2, yl * i, Prev(line));
                line--;
                if (tempTail == line) break;
                if (line < 0) line = BufSize - 1;
            }
        }
    }

    /// <summary>
    /// The combo box of the options page (UWindow.UWindowComboControl + UWindowComboList, HP1 look in
    /// HPMenuOptionCombo/HPMenuOptionComboList): a label, the current value, and a drop-down list of items opened by a
    /// click (a click outside the open list closes it: HPConsole). **Not the original (simplification)**: the
    /// edit box, combo button and list are drawn by this control and its list window instead of separate UWindow
    /// controls; layout and textures follow HPMenuOptionCombo/HPMenuOptionComboList.
    /// </summary>
    public class UWindowComboControl : UWindowDialogControl
    {
        public float EditBoxWidth, EditAreaDrawX;
        public bool bListVisible, bCanEdit;
        public readonly List<(string Value, string Value2)> Items = new List<(string, string)>();
        public string Value = "", Value2 = "";
        public HPMenuOptionComboList List;

        public override void Created()
        {
            base.Created();
            EditBoxWidth = WinWidth;
            List = Root.CreateWindow<HPMenuOptionComboList>(0, 0, 150, 58);
            List.Owner = this;
            List.bAlwaysOnTop = true;
            List.bTransient = true;
            List.HideWindow();
        }

        public void SetEditable(bool b) => bCanEdit = b;
        public void AddItem(string S, string S2 = "") => Items.Add((S ?? "", S2 ?? ""));
        public void Clear() => Items.Clear();
        public string GetValue() => Value;
        public string GetValue2() => Value2;
        public void SetValue(string v, string v2 = "") { Value = v ?? ""; Value2 = v2 ?? ""; Notify(DE_Change); }
        public int GetSelectedIndex() => Items.FindIndex(i => string.Equals(i.Value, Value, StringComparison.OrdinalIgnoreCase));
        public void SetSelectedIndex(int i) { if (i >= 0 && i < Items.Count) SetValue(Items[i].Value, Items[i].Value2); }

        public override void LMouseDown(float X, float Y)
        {
            base.LMouseDown(X, Y);
            if (!bListVisible) DropDown(); else CloseUp();
        }

        public void DropDown()
        {
            if (Items.Count == 0) return;
            bListVisible = true;
            List.ShowWindow();
            List.BringToFront();
            Root.OpenCombo = this;
        }

        public void CloseUp()
        {
            bListVisible = false;
            List.HideWindow();
            if (Root.OpenCombo == this) Root.OpenCombo = null;
        }

        public override void Close(bool bByParent = false)
        {
            if (bByParent && bListVisible) CloseUp();
            base.Close(bByParent);
        }

        public override void HideWindow()
        {
            if (bListVisible) CloseUp();
            base.HideWindow();
        }
    }

    /// <summary>The drop-down of <see cref="UWindowComboControl"/> with HPMenu.HPMenuOptionComboList's look.</summary>
    public class HPMenuOptionComboList : UWindowWindow
    {
        public UWindowComboControl Owner;
        public float ItemHeight;
        public int Selected = -1;
        ObjRef _bg;

        /// <summary>HPMenu.HPMenuOptionComboList.BeforePaint: size (89 high with more than 3 items, else 54) and position under the value.</summary>
        public override void BeforePaint(Canvas C, float X, float Y)
        {
            C.Font = Root.Fonts[F_Normal];
            int count = Math.Max(1, Owner.Items.Count);
            if (count > 3) { WinHeight = 89; _bg = new ObjRef("HPMenu.Icons.FEComboListLarge"); }
            else { WinHeight = 54; _bg = new ObjRef("HPMenu.Icons.FEComboListSmall"); }
            ItemHeight = (WinHeight - 7) / count;
            float maxW = 147;
            foreach (var it in Owner.Items)
            {
                TextSize(C, RemoveAmpersand(it.Value), out float w, out _);
                if (w + 6 > maxW) maxW = w + 6;
            }
            WinWidth = maxW;
            Owner.WindowToGlobal(Owner.EditAreaDrawX, 18, out WinLeft, out WinTop);
        }

        public override void Paint(Canvas C, float X, float Y)
        {
            DrawClippedTexture(C, 0, 0, _bg);
            C.Font = Root.Fonts[F_Normal];
            Selected = Y >= 3 && X >= 0 && X <= WinWidth ? (int)((Y - 3) / Math.Max(1, ItemHeight)) : -1;
            for (int i = 0; i < Owner.Items.Count; i++)
            {
                float y = 3 + i * ItemHeight;
                if (i == Selected) DrawStretchedTexture(C, 3, y, WinWidth - 6, ItemHeight, new ObjRef("HPMenu.Icons.FEComboListBox"));
                C.DrawColor = Rgb(0, 0, 0);
                ClipText(C, 3 + 2 + 2, y + 3, Owner.Items[i].Value);
            }
            C.DrawColor = Rgb(255, 255, 255);
        }

        /// <summary>A press on the list picks the item under the mouse and closes the list.</summary>
        public override void LMouseDown(float X, float Y)
        {
            int i = (int)((Y - 3) / Math.Max(1, ItemHeight));
            if (i >= 0 && i < Owner.Items.Count) Owner.SetSelectedIndex(i);
            Console?.PlaySound(new ObjRef("HPSounds.menu_sfx.menu_click"), HPConsole.SLOT_None);
            Owner.CloseUp();
        }

        public override void LMouseUp(float X, float Y) { }
    }
}
