using System;
using HP.Game.HP1.Engine;
using HP.Sim;
using Color = HP.Game.HP1.Core.Object.Color;

// Front end (M4 chunk 4.6, docs/specs/front-end.md): hand port of the part of UWindow (work/hp1/src/UWindow/) that
// HP1's book menu uses. It lives in its own namespace instead of the generated UWindow partials so that it needs no
// scaffold regeneration (decision and alternative in the spec, §2). Engine-free; draws through the Engine.Canvas port.
namespace HP.Game.HP1.FrontEnd
{
    /// <summary>UWindow.UWindowWindow.WinMessage.</summary>
    public enum WinMessage : byte { WM_LMouseDown, WM_LMouseUp, WM_MMouseDown, WM_MMouseUp, WM_RMouseDown, WM_RMouseUp, WM_KeyUp, WM_KeyDown, WM_KeyType, WM_Paint }

    /// <summary>UWindow.UWindowBase.TextAlign.</summary>
    public enum TextAlign : byte { TA_Left, TA_Right, TA_Center }

    /// <summary>UWindow.UWindowBase.Region.</summary>
    public struct Region { public int X, Y, W, H; public Region(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; } }

    /// <summary>Engine.Interactions EInputKey codes the menus use (Windows virtual-key numbering, as UE1).</summary>
    public static class IK
    {
        public const int LeftMouse = 0x01, RightMouse = 0x02, MiddleMouse = 0x04, Backspace = 0x08, Tab = 0x09, Enter = 0x0D, Shift = 0x10,
                         Escape = 0x1B, Space = 0x20, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, End = 0x23,
                         F = 0x46, F7 = 0x76;
    }

    /// <summary>Engine EInputAction.</summary>
    public static class IST { public const int None = 0, Press = 1, Hold = 2, Release = 3, Axis = 4; }

    /// <summary>UWindow.UWindowBase: font indices and colour helper.</summary>
    public class UWindowBase
    {
        public const int F_Normal = 0, F_Bold = 1, F_Large = 2, F_LargeBold = 3, F_HPMenuLarge = 4;

        // UWindow.UWindowWindow dialog messages.
        public const byte DE_Created = 0, DE_Change = 1, DE_Click = 2, DE_Enter = 3, DE_Exit = 4, DE_MClick = 5, DE_RClick = 6,
                          DE_EnterPressed = 7, DE_MouseMove = 8, DE_MouseLeave = 9, DE_LMouseDown = 10, DE_DoubleClick = 11,
                          DE_MouseEnter = 12, DE_HelpChanged = 13, DE_WheelUpPressed = 14, DE_WheelDownPressed = 15;

        public static Color Rgb(byte r, byte g, byte b) => new Color { R = r, G = g, B = b, A = 0 };
    }

    /// <summary>
    /// Hand port of UWindow.UWindowWindow (work/hp1/src/UWindow/UWindowWindow.uc): the window tree (child list in z
    /// order, bottom first), event dispatch (paint, mouse, keys), clipping and the drawing helpers. Coordinates are in
    /// GUI units; the canvas is in pixels (× Root.GUIScale).
    /// </summary>
    public class UWindowWindow : UWindowBase
    {
        public float WinLeft, WinTop, WinWidth, WinHeight;
        public UWindowWindow ParentWindow, FirstChildWindow, LastChildWindow, NextSiblingWindow, PrevSiblingWindow, ActiveWindow, OwnerWindow, ModalWindow;
        public UWindowRootWindow Root;
        public bool bWindowVisible, bNoClip, bMouseDown, bRMouseDown, bMMouseDown, bAlwaysBehind, bAcceptsFocus, bAlwaysOnTop,
                    bLeaveOnscreen, bUWindowActive, bTransient, bAcceptsHotKeys, bIgnoreLDoubleClick, bIgnoreMDoubleClick, bIgnoreRDoubleClick;
        public float ClickTime, MClickTime, RClickTime, ClickX, ClickY, MClickX, MClickY, RClickX, RClickY;
        public UWindowLookAndFeel LookAndFeel;
        public Region ClippingRegion;

        /// <summary>UWindow.UWindowWindow.WindowEvent.</summary>
        public virtual void WindowEvent(WinMessage Msg, Canvas C, float X, float Y, int Key)
        {
            switch (Msg)
            {
                case WinMessage.WM_Paint: Paint(C, X, Y); PaintClients(C, X, Y); break;
                case WinMessage.WM_LMouseDown: if (!Root.CheckCaptureMouseDown()) { if (!MessageClients(Msg, C, X, Y, Key)) LMouseDown(X, Y); } break;
                case WinMessage.WM_LMouseUp: if (!Root.CheckCaptureMouseUp()) { if (!MessageClients(Msg, C, X, Y, Key)) LMouseUp(X, Y); } break;
                case WinMessage.WM_RMouseDown: if (!MessageClients(Msg, C, X, Y, Key)) RMouseDown(X, Y); break;
                case WinMessage.WM_RMouseUp: if (!MessageClients(Msg, C, X, Y, Key)) RMouseUp(X, Y); break;
                case WinMessage.WM_MMouseDown: if (!MessageClients(Msg, C, X, Y, Key)) MMouseDown(X, Y); break;
                case WinMessage.WM_MMouseUp: if (!MessageClients(Msg, C, X, Y, Key)) MMouseUp(X, Y); break;
                case WinMessage.WM_KeyDown: if (!PropagateKey(Msg, C, X, Y, Key)) KeyDown(Key, X, Y); break;
                case WinMessage.WM_KeyUp: if (!PropagateKey(Msg, C, X, Y, Key)) KeyUp(Key, X, Y); break;
                case WinMessage.WM_KeyType: if (!PropagateKey(Msg, C, X, Y, Key)) KeyType(Key, X, Y); break;
            }
        }

        /// <summary>UWindow.UWindowWindow.GetPlayerOwner / GetLevel: the console's host (time, sounds, player state).</summary>
        public HPConsole Console => Root?.Console;
        /// <summary>GetLevel().TimeSeconds (the front end's own clock: Root.Console.TimeSeconds).</summary>
        public float TimeSeconds => Root?.Console != null ? Root.Console.TimeSeconds : 0f;

        public virtual void Resized() { }
        public virtual void BeforePaint(Canvas C, float X, float Y) { }
        public virtual void AfterPaint(Canvas C, float X, float Y) { }
        public virtual void Paint(Canvas C, float X, float Y) { }
        public virtual void Click(float X, float Y) { }
        public virtual void MClick(float X, float Y) { }
        public virtual void RClick(float X, float Y) { }
        public virtual void DoubleClick(float X, float Y) { }
        public virtual void MDoubleClick(float X, float Y) { }
        public virtual void RDoubleClick(float X, float Y) { }
        public virtual void BeginPlay() { }
        public virtual void BeforeCreate() { }
        public virtual void Created() { }
        public virtual void AfterCreate() { }
        public virtual void MouseEnter() { }
        public virtual void Activated() { }
        public virtual void Deactivated() { }

        /// <summary>UWindow.UWindowWindow.MouseLeave.</summary>
        public virtual void MouseLeave() { bMouseDown = false; bMMouseDown = false; bRMouseDown = false; }
        public virtual void MouseMove(float X, float Y) { }
        public virtual void KeyUp(int Key, float X, float Y) { }
        public virtual void KeyDown(int Key, float X, float Y) { }
        public virtual bool HotKeyDown(int Key, float X, float Y) => false;
        public virtual bool HotKeyUp(int Key, float X, float Y) => false;
        public virtual void KeyType(int Key, float X, float Y) { }
        public virtual void KeyFocusEnter() { }
        public virtual void KeyFocusExit() { }

        public virtual void RMouseDown(float X, float Y) { ActivateWindow(0, false); bRMouseDown = true; }

        /// <summary>UWindow.UWindowWindow.RMouseUp.</summary>
        public virtual void RMouseUp(float X, float Y)
        {
            if (bRMouseDown)
            {
                if (!bIgnoreRDoubleClick && Math.Abs(X - RClickX) <= 1 && Math.Abs(Y - RClickY) <= 1 && TimeSeconds < RClickTime + 0.600f)
                { RDoubleClick(X, Y); RClickTime = 0; }
                else { RClickTime = TimeSeconds; RClickX = X; RClickY = Y; RClick(X, Y); }
            }
            bRMouseDown = false;
        }

        public virtual void MMouseDown(float X, float Y) { ActivateWindow(0, false); bMMouseDown = true; }

        /// <summary>UWindow.UWindowWindow.MMouseUp.</summary>
        public virtual void MMouseUp(float X, float Y)
        {
            if (bMMouseDown)
            {
                if (!bIgnoreMDoubleClick && Math.Abs(X - MClickX) <= 1 && (Y - MClickY) <= 1 && TimeSeconds < MClickTime + 0.600f)
                { MDoubleClick(X, Y); MClickTime = 0; }
                else { MClickTime = TimeSeconds; MClickX = X; MClickY = Y; MClick(X, Y); }
            }
            bMMouseDown = false;
        }

        /// <summary>UWindow.UWindowWindow.LMouseDown.</summary>
        public virtual void LMouseDown(float X, float Y) { ActivateWindow(0, false); bMouseDown = true; }

        /// <summary>UWindow.UWindowWindow.LMouseUp: a release after a press in this window is a click (two within 0.6 s
        /// at the same spot a double click; the original's one-sided Y test kept).</summary>
        public virtual void LMouseUp(float X, float Y)
        {
            if (bMouseDown)
            {
                if (!bIgnoreLDoubleClick && Math.Abs(X - ClickX) <= 1 && (Y - ClickY) <= 1 && TimeSeconds < ClickTime + 0.600f)
                { DoubleClick(X, Y); ClickTime = 0; }
                else { ClickTime = TimeSeconds; ClickX = X; ClickY = Y; Click(X, Y); }
            }
            bMouseDown = false;
        }

        /// <summary>UWindow.UWindowWindow.FocusWindow.</summary>
        public virtual void FocusWindow()
        {
            if (Root.FocusedWindow != null && Root.FocusedWindow != this) Root.FocusedWindow.FocusOtherWindow(this);
            Root.FocusedWindow = this;
        }

        public virtual void FocusOtherWindow(UWindowWindow W) { }
        public virtual void EscClose() => Close();

        /// <summary>UWindow.UWindowWindow.Close: closes the children (top first), then hides itself unless closed by its parent.</summary>
        public virtual void Close(bool bByParent = false)
        {
            UWindowWindow prev;
            for (var child = LastChildWindow; child != null; child = prev)
            {
                prev = child.PrevSiblingWindow;
                child.Close(true);
            }
            if (!bByParent) HideWindow();
        }

        public void SetSize(float W, float H)
        {
            if (WinWidth != W || WinHeight != H) { WinWidth = W; WinHeight = H; Resized(); }
        }

        public virtual void Tick(float Delta) { }

        /// <summary>UWindow.UWindowWindow.DoTick: own Tick, then the children's (all while UWindow is active, else the leave-on-screen ones).</summary>
        public void DoTick(float Delta)
        {
            Tick(Delta);
            var child = FirstChildWindow;
            while (child != null)
            {
                var next = child.NextSiblingWindow;
                child.bUWindowActive = bUWindowActive;
                if (bLeaveOnscreen) child.bLeaveOnscreen = true;
                if (bUWindowActive || child.bLeaveOnscreen) child.DoTick(Delta);
                child = next;
            }
        }

        /// <summary>UWindow.UWindowWindow.PaintClients: BeforePaint, then (clipped to the child) WM_Paint and AfterPaint of every child, bottom first.</summary>
        public void PaintClients(Canvas C, float X, float Y)
        {
            float orgX = C.OrgX, orgY = C.OrgY, clipX = C.ClipX, clipY = C.ClipY;
            var child = FirstChildWindow;
            while (child != null)
            {
                var next = child.NextSiblingWindow;
                child.bUWindowActive = bUWindowActive;
                C.SetPos(0, 0);
                C.Style = 1; // STY_Normal
                C.DrawColor = Rgb(255, 255, 255);
                C.SpaceX = 0;
                C.SpaceY = 0;
                child.BeforePaint(C, X - child.WinLeft, Y - child.WinTop);
                if (bLeaveOnscreen) child.bLeaveOnscreen = true;
                if (bUWindowActive || child.bLeaveOnscreen)
                {
                    C.OrgX = C.OrgX + child.WinLeft * Root.GUIScale;
                    C.OrgY = C.OrgY + child.WinTop * Root.GUIScale;
                    if (!child.bNoClip)
                    {
                        C.ClipX = Math.Min(WinWidth - child.WinLeft, child.WinWidth) * Root.GUIScale;
                        C.ClipY = Math.Min(WinHeight - child.WinTop, child.WinHeight) * Root.GUIScale;
                        child.ClippingRegion.X = (int)(ClippingRegion.X - child.WinLeft);
                        child.ClippingRegion.Y = (int)(ClippingRegion.Y - child.WinTop);
                        child.ClippingRegion.W = ClippingRegion.W;
                        child.ClippingRegion.H = ClippingRegion.H;
                        if (child.ClippingRegion.X < 0) { child.ClippingRegion.W += child.ClippingRegion.X; child.ClippingRegion.X = 0; }
                        if (child.ClippingRegion.Y < 0) { child.ClippingRegion.H += child.ClippingRegion.Y; child.ClippingRegion.Y = 0; }
                        if (child.ClippingRegion.W > child.WinWidth - child.ClippingRegion.X) child.ClippingRegion.W = (int)(child.WinWidth - child.ClippingRegion.X);
                        if (child.ClippingRegion.H > child.WinHeight - child.ClippingRegion.Y) child.ClippingRegion.H = (int)(child.WinHeight - child.ClippingRegion.Y);
                    }
                    if (child.ClippingRegion.W > 0 && child.ClippingRegion.H > 0)
                    {
                        child.WindowEvent(WinMessage.WM_Paint, C, X - child.WinLeft, Y - child.WinTop, 0);
                        child.AfterPaint(C, X - child.WinLeft, Y - child.WinTop);
                    }
                    C.OrgX = orgX;
                    C.OrgY = orgY;
                }
                child = next;
            }
            C.ClipX = clipX;
            C.ClipY = clipY;
        }

        /// <summary>UWindow.UWindowWindow.FindWindowUnder: the topmost visible descendant containing the point (else self).</summary>
        public UWindowWindow FindWindowUnder(float X, float Y)
        {
            var child = LastChildWindow;
            while (child != null)
            {
                child.bUWindowActive = bUWindowActive;
                if (bLeaveOnscreen) child.bLeaveOnscreen = true;
                if ((bUWindowActive || child.bLeaveOnscreen) && Inside(child, X, Y) && !child.CheckMousePassThrough(X - child.WinLeft, Y - child.WinTop))
                    return child.FindWindowUnder(X - child.WinLeft, Y - child.WinTop);
                child = child.PrevSiblingWindow;
            }
            return this;
        }

        static bool Inside(UWindowWindow c, float X, float Y) =>
            X >= c.WinLeft && X <= c.WinLeft + c.WinWidth && Y >= c.WinTop && Y <= c.WinTop + c.WinHeight;

        /// <summary>UWindow.UWindowWindow.PropagateKey: keys go to the active (else topmost) child that accepts focus.</summary>
        public bool PropagateKey(WinMessage Msg, Canvas C, float X, float Y, int Key)
        {
            var child = LastChildWindow;
            if (ActiveWindow != null && child != ActiveWindow && !child.bTransient) child = ActiveWindow;
            while (child != null)
            {
                child.bUWindowActive = bUWindowActive;
                if (bLeaveOnscreen) child.bLeaveOnscreen = true;
                if ((bUWindowActive || child.bLeaveOnscreen) && child.bAcceptsFocus)
                {
                    child.WindowEvent(Msg, C, X - child.WinLeft, Y - child.WinTop, Key);
                    return true;
                }
                child = child.PrevSiblingWindow;
            }
            return false;
        }

        /// <summary>UWindow.UWindowWindow.CheckKeyFocusWindow.</summary>
        public UWindowWindow CheckKeyFocusWindow()
        {
            var child = LastChildWindow;
            if (ActiveWindow != null && child != ActiveWindow && !child.bTransient) child = ActiveWindow;
            while (child != null)
            {
                child.bUWindowActive = bUWindowActive;
                if (bLeaveOnscreen) child.bLeaveOnscreen = true;
                if ((bUWindowActive || child.bLeaveOnscreen) && child.bAcceptsFocus) return child.CheckKeyFocusWindow();
                child = child.PrevSiblingWindow;
            }
            return this;
        }

        /// <summary>UWindow.UWindowWindow.MessageClients: a mouse message goes to the topmost child under the point.</summary>
        public bool MessageClients(WinMessage Msg, Canvas C, float X, float Y, int Key)
        {
            var child = LastChildWindow;
            while (child != null)
            {
                child.bUWindowActive = bUWindowActive;
                if (bLeaveOnscreen) child.bLeaveOnscreen = true;
                if ((bUWindowActive || child.bLeaveOnscreen) && Inside(child, X, Y) && !child.CheckMousePassThrough(X - child.WinLeft, Y - child.WinTop))
                {
                    child.WindowEvent(Msg, C, X - child.WinLeft, Y - child.WinTop, Key);
                    return true;
                }
                child = child.PrevSiblingWindow;
            }
            return false;
        }

        /// <summary>UWindow.UWindowWindow.ActivateWindow.</summary>
        public void ActivateWindow(int Depth, bool bTransientNoDeactivate)
        {
            if (this == Root) { if (Depth == 0) FocusWindow(); return; }
            if (WaitModal()) return;
            if (!bAlwaysBehind) { ParentWindow.HideChildWindow(this); ParentWindow.ShowChildWindow(this); }
            if (!(bTransient || bTransientNoDeactivate))
            {
                if (ParentWindow.ActiveWindow != null && ParentWindow.ActiveWindow != this) ParentWindow.ActiveWindow.Deactivated();
                ParentWindow.ActiveWindow = this;
                ParentWindow.ActivateWindow(Depth + 1, false);
                Activated();
            }
            else ParentWindow.ActivateWindow(Depth + 1, true);
            if (Depth == 0) FocusWindow();
        }

        /// <summary>UWindow.UWindowWindow.BringToFront.</summary>
        public void BringToFront()
        {
            if (this == Root) return;
            if (!bAlwaysBehind && !WaitModal()) { ParentWindow.HideChildWindow(this); ParentWindow.ShowChildWindow(this); }
            ParentWindow.BringToFront();
        }

        public void SendToBack() { ParentWindow.HideChildWindow(this); ParentWindow.ShowChildWindow(this, true); }

        /// <summary>UWindow.UWindowWindow.HideChildWindow: unlinks the child; the active window becomes the topmost non-always-on-top one.</summary>
        public void HideChildWindow(UWindowWindow Child)
        {
            if (!Child.bWindowVisible) return;
            Child.bWindowVisible = false;
            if (LastChildWindow == Child)
            {
                LastChildWindow = Child.PrevSiblingWindow;
                if (LastChildWindow != null) LastChildWindow.NextSiblingWindow = null; else FirstChildWindow = null;
            }
            else if (FirstChildWindow == Child)
            {
                FirstChildWindow = Child.NextSiblingWindow;
                if (FirstChildWindow != null) FirstChildWindow.PrevSiblingWindow = null; else LastChildWindow = null;
            }
            else
            {
                for (var w = FirstChildWindow; w != null; w = w.NextSiblingWindow)
                    if (w.NextSiblingWindow == Child)
                    {
                        w.NextSiblingWindow = Child.NextSiblingWindow;
                        w.NextSiblingWindow.PrevSiblingWindow = w;
                        break;
                    }
            }
            ActiveWindow = null;
            for (var w = LastChildWindow; w != null; w = w.PrevSiblingWindow)
                if (!w.bAlwaysOnTop) { ActiveWindow = w; break; }
            if (ActiveWindow == null) ActiveWindow = LastChildWindow;
        }

        public void SetAcceptsFocus()
        {
            if (bAcceptsFocus) return;
            bAcceptsFocus = true;
            if (this != Root) ParentWindow.SetAcceptsFocus();
        }

        public void CancelAcceptsFocus()
        {
            for (var c = LastChildWindow; c != null; c = c.PrevSiblingWindow) c.CancelAcceptsFocus();
            bAcceptsFocus = false;
        }

        /// <summary>UWindow.UWindowWindow.GetMouseXY: the root's mouse position (truncated) in this window's coordinates.</summary>
        public void GetMouseXY(out float X, out float Y)
        {
            X = (int)Root.MouseX;
            Y = (int)Root.MouseY;
            for (var p = this; p != Root; p = p.ParentWindow) { X -= p.WinLeft; Y -= p.WinTop; }
        }

        public void GlobalToWindow(float GlobalX, float GlobalY, out float WinX, out float WinY)
        {
            WinX = GlobalX; WinY = GlobalY;
            for (var p = this; p != Root; p = p.ParentWindow) { WinX -= p.WinLeft; WinY -= p.WinTop; }
        }

        public void WindowToGlobal(float WinX, float WinY, out float GlobalX, out float GlobalY)
        {
            GlobalX = WinX; GlobalY = WinY;
            for (var p = this; p != Root; p = p.ParentWindow) { GlobalX += p.WinLeft; GlobalY += p.WinTop; }
        }

        /// <summary>UWindow.UWindowWindow.ShowChildWindow: links the child at the top (below the always-on-top ones) or at the back.</summary>
        public void ShowChildWindow(UWindowWindow Child, bool bAtBack = false)
        {
            if (!Child.bTransient) ActiveWindow = Child;
            if (Child.bWindowVisible) return;
            Child.bWindowVisible = true;
            if (bAtBack)
            {
                if (FirstChildWindow == null) { Child.NextSiblingWindow = null; Child.PrevSiblingWindow = null; LastChildWindow = Child; FirstChildWindow = Child; }
                else { FirstChildWindow.PrevSiblingWindow = Child; Child.NextSiblingWindow = FirstChildWindow; Child.PrevSiblingWindow = null; FirstChildWindow = Child; }
                return;
            }
            var w = LastChildWindow;
            while (true)
            {
                if (Child.bAlwaysOnTop || w == null || !w.bAlwaysOnTop)
                {
                    if (w == null)
                    {
                        if (LastChildWindow == null) { Child.NextSiblingWindow = null; Child.PrevSiblingWindow = null; LastChildWindow = Child; FirstChildWindow = Child; }
                        else { Child.NextSiblingWindow = FirstChildWindow; Child.PrevSiblingWindow = null; FirstChildWindow.PrevSiblingWindow = Child; FirstChildWindow = Child; }
                    }
                    else
                    {
                        Child.NextSiblingWindow = w.NextSiblingWindow;
                        Child.PrevSiblingWindow = w;
                        if (w.NextSiblingWindow != null) w.NextSiblingWindow.PrevSiblingWindow = Child; else LastChildWindow = Child;
                        w.NextSiblingWindow = Child;
                    }
                    break;
                }
                w = w.PrevSiblingWindow;
            }
        }

        /// <summary>UWindow.UWindowWindow.ShowWindow.</summary>
        public virtual void ShowWindow() { ParentWindow.ShowChildWindow(this); WindowShown(); }

        /// <summary>UWindow.UWindowWindow.HideWindow.</summary>
        public virtual void HideWindow() { WindowHidden(); ParentWindow.HideChildWindow(this); }

        /// <summary>UWindow.UWindowWindow.CreateWindow: a new child at (X, Y, W, H), created and shown on top.</summary>
        public T CreateWindow<T>(float X, float Y, float W, float H, UWindowWindow OwnerW = null) where T : UWindowWindow, new()
        {
            var child = new T();
            child.BeginPlay();
            child.WinTop = Y; child.WinLeft = X; child.WinWidth = W; child.WinHeight = H;
            child.Root = Root;
            child.ParentWindow = this;
            child.OwnerWindow = OwnerW ?? this;
            child.bAlwaysBehind = false;
            child.LookAndFeel = LookAndFeel;
            child.BeforeCreate();
            child.Created();
            ShowChildWindow(child);
            child.AfterCreate();
            return child;
        }

        // ------------------------------------------------------------------------------------------------ drawing

        /// <summary>Texture'X'.USize/VSize (0 when unknown).</summary>
        public int USize(ObjRef t) => Root != null ? Root.TexU(t) : 0;
        public int VSize(ObjRef t) => Root != null ? Root.TexV(t) : 0;

        public void DrawClippedTexture(Canvas C, float X, float Y, ObjRef Tex)
        {
            if (Tex.IsNone) return;
            DrawStretchedTextureSegment(C, X, Y, USize(Tex), VSize(Tex), 0, 0, USize(Tex), VSize(Tex), Tex);
        }

        public void DrawStretchedTexture(Canvas C, float X, float Y, float W, float H, ObjRef Tex)
        {
            if (Tex.IsNone) return;
            DrawStretchedTextureSegment(C, X, Y, W, H, 0, 0, USize(Tex), VSize(Tex), Tex);
        }

        /// <summary>UWindow.UWindowWindow.DrawStretchedTextureSegment: DrawTileClipped inside the clipping region.</summary>
        public void DrawStretchedTextureSegment(Canvas C, float X, float Y, float W, float H, float tX, float tY, float tW, float tH, ObjRef Tex)
        {
            if (Tex.IsNone) return;
            float orgX = C.OrgX, orgY = C.OrgY, clipX = C.ClipX, clipY = C.ClipY;
            float s = Root.GUIScale;
            C.SetOrigin(orgX + ClippingRegion.X * s, orgY + ClippingRegion.Y * s);
            C.SetClip(ClippingRegion.W * s, ClippingRegion.H * s);
            C.SetPos((X - ClippingRegion.X) * s, (Y - ClippingRegion.Y) * s);
            C.DrawTileClipped(Tex, W * s, H * s, tX, tY, tW, tH);
            C.SetClip(clipX, clipY);
            C.SetOrigin(orgX, orgY);
        }

        /// <summary>UWindow.UWindowWindow.ClipText: one line, clipped to the clipping region.</summary>
        public void ClipText(Canvas C, float X, float Y, string S, bool bCheckHotkey = false)
        {
            float orgX = C.OrgX, orgY = C.OrgY, clipX = C.ClipX, clipY = C.ClipY;
            float s = Root.GUIScale;
            C.SetOrigin(orgX + ClippingRegion.X * s, orgY + ClippingRegion.Y * s);
            C.SetClip(ClippingRegion.W * s, ClippingRegion.H * s);
            C.SetPos((X - ClippingRegion.X) * s, (Y - ClippingRegion.Y) * s);
            C.DrawTextClipped(S ?? "", bCheckHotkey);
            C.SetClip(clipX, clipY);
            C.SetOrigin(orgX, orgY);
        }

        /// <summary>
        /// UWindow.UWindowWindow.WrapClipText: word wrapping at WinWidth ("\n" and CR break lines); returns the line count.
        /// </summary>
        public int WrapClipText(Canvas C, float X, float Y, string S, bool bCheckHotkey = false, int Length = 0, int PaddingLength = 0, bool bNoDraw = false)
        {
            S ??= "";
            S = S.Replace("\\n", "\r");
            int i = 0, numLines = 1;
            bool sentry = true;
            string outS = "";
            while (sentry && Y < WinHeight)
            {
                if (outS.Length == 0) { i++; outS = Length > 0 ? Left(S, Length) : S; }
                int spacePos = outS.IndexOf(' '), crPos = outS.IndexOf('\r');
                bool bCR = false;
                int wordPos;
                if (crPos != -1 && (crPos < spacePos || spacePos == -1)) { wordPos = crPos; bCR = true; } else wordPos = spacePos;
                C.SetPos(0, 0);
                string temp = wordPos == -1 ? outS : outS.Substring(0, wordPos) + " ";
                TextSize(C, temp, out float w, out float h);
                if (Mid(outS, temp.Length).Length == 0 && PaddingLength > 0)
                {
                    TextSize(C, Mid(S, Length, PaddingLength), out float pw, out _);
                    if (w + X + pw > WinWidth && X > 0) { X = 0; Y += h; numLines++; }
                }
                else if (w + X > WinWidth && X > 0) { X = 0; Y += h; numLines++; }
                if (!bNoDraw) ClipText(C, X, Y, temp, bCheckHotkey);
                X += w;
                if (bCR) { X = 0; Y += h; numLines++; }
                outS = Mid(outS, temp.Length);
                if (outS.Length == 0 && i > 0) sentry = false;
            }
            return numLines;
        }

        protected static string Left(string s, int n) => n <= 0 ? "" : n >= s.Length ? s : s.Substring(0, n);
        protected static string Mid(string s, int start, int count = int.MaxValue)
        {
            if (start < 0) start = 0;
            if (start >= s.Length) return "";
            return count >= s.Length - start ? s.Substring(start) : s.Substring(start, Math.Max(0, count));
        }

        /// <summary>UWindow.UWindowWindow.TextSize: Canvas.TextSize in GUI units.</summary>
        public void TextSize(Canvas C, string Text, out float W, out float H)
        {
            C.SetPos(0, 0);
            float w = 0, h = 0;
            C.TextSize(Text ?? "", ref w, ref h);
            W = w / Root.GUIScale;
            H = h / Root.GUIScale;
        }

        public virtual void ResolutionChanged(float W, float H)
        {
            for (var c = LastChildWindow; c != null; c = c.PrevSiblingWindow) c.ResolutionChanged(W, H);
        }

        /// <summary>UWindow.UWindowWindow.ShowModal.</summary>
        public virtual void ShowModal(UWindowWindow W) { ModalWindow = W; W.ShowWindow(); W.BringToFront(); }

        /// <summary>UWindow.UWindowWindow.WaitModal: true while a modal window of this window is visible.</summary>
        public virtual bool WaitModal()
        {
            if (ModalWindow != null && ModalWindow.bWindowVisible) return true;
            ModalWindow = null;
            return false;
        }

        public virtual void WindowHidden() { for (var c = LastChildWindow; c != null; c = c.PrevSiblingWindow) c.WindowHidden(); }
        public virtual void WindowShown() { for (var c = LastChildWindow; c != null; c = c.PrevSiblingWindow) c.WindowShown(); }
        public virtual bool CheckMousePassThrough(float X, float Y) => false;

        public bool WindowIsVisible()
        {
            if (this == Root) return true;
            return bWindowVisible && ParentWindow.WindowIsVisible();
        }

        public virtual void WindowDone(UWindowWindow W) { }

        /// <summary>UWindow.UWindowWindow.RemoveAmpersand / ParseAmpersand (hot-key markers).</summary>
        public static string RemoveAmpersand(string S)
        {
            if (string.IsNullOrEmpty(S) || S.IndexOf('&') < 0) return S ?? "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < S.Length; i++)
            {
                if (S[i] != '&') { sb.Append(S[i]); continue; }
                if (i + 1 < S.Length && S[i + 1] == '&') { sb.Append('&'); i++; }
            }
            return sb.ToString();
        }

        public bool MouseIsOver() => Root.MouseWindow == this;

        /// <summary>UWindow.UWindowWindow.ToolTip: passed up to the first child of the root (FEBook shows it).</summary>
        public virtual void ToolTip(string strTip) { if (ParentWindow != Root && ParentWindow != null) ParentWindow.ToolTip(strTip); }

        public UWindowWindow FindChildWindow<T>() where T : UWindowWindow
        {
            for (var c = LastChildWindow; c != null; c = c.PrevSiblingWindow)
            {
                if (c is T) return c;
                var f = c.FindChildWindow<T>();
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Engine Localize(Section, Key, Package) through the canvas back end.</summary>
        public string Localize(string section, string key, string package) =>
            Root?.Console?.Localize(section, key, package) ?? "";
    }

    /// <summary>
    /// Hand port of UWindow.UWindowLookAndFeel + the parts of UWindowWin95LookAndFeel the book reaches (the root's
    /// configured look, UWindowRootWindow.default.LookAndFeelClass): client areas are black; checkboxes use the Win95
    /// check textures; small buttons draw nothing (the base class has no implementation and Win95 adds none).
    /// </summary>
    public class UWindowLookAndFeel
    {
        public Color EditBoxTextColor;
        public int Size_ScrollbarWidth = 12;
        public Region HLine = new Region(5, 78, 1, 2);

        /// <summary>UWindowWin95LookAndFeel.DrawClientArea.</summary>
        public virtual void DrawClientArea(UWindowClientWindow W, Canvas C) =>
            W.DrawStretchedTexture(C, 0, 0, W.WinWidth, W.WinHeight, new ObjRef("UWindow.BlackTexture"));

        public virtual void Button_DrawSmallButton(UWindowSmallButton B, Canvas C) { }

        /// <summary>UWindowWin95LookAndFeel.Checkbox_SetupSizes.</summary>
        public virtual void Checkbox_SetupSizes(UWindowCheckbox W, Canvas C)
        {
            W.TextSize(C, W.Text, out float tw, out float th);
            W.WinHeight = Math.Max(th + 1, 16);
            switch (W.Align)
            {
                case TextAlign.TA_Left: W.ImageX = W.WinWidth - 16; W.TextX = 0; break;
                case TextAlign.TA_Right: W.ImageX = 0; W.TextX = W.WinWidth - tw; break;
                default: W.ImageX = (W.WinWidth - 16) / 2; W.TextX = (W.WinWidth - tw) / 2; break;
            }
            W.ImageY = (W.WinHeight - 16) / 2;
            W.TextY = (W.WinHeight - th) / 2;
            string t = W.bChecked ? (W.bDisabled ? "ChkCheckedDisabled" : "ChkChecked") : (W.bDisabled ? "ChkUncheckedDisabled" : "ChkUnchecked");
            W.UpTexture = W.DownTexture = W.OverTexture = W.DisabledTexture = new ObjRef("UWindow.Icons." + t);
        }

        public virtual void Checkbox_Draw(UWindowCheckbox W, Canvas C) { }
    }

    /// <summary>
    /// Hand port of UWindow.UWindowRootWindow: mouse tracking/capture, the fonts and GUI scale, modal handling and quitting
    /// (through the console's host). Mouse cursors are the host's (HP1 on Windows draws the Windows cursor:
    /// Viewport.bWindowsMouseAvailable), so DrawMouse draws nothing.
    /// </summary>
    public class UWindowRootWindow : UWindowWindow
    {
        public UWindowWindow MouseWindow, FocusedWindow, KeyFocusWindow;
        public bool bMouseCapture;
        public float MouseX, MouseY, OldMouseX, OldMouseY;
        public new HPConsole Console;
        public bool bQuickKeyEnable;
        public float GUIScale = 1f;
        public float RealWidth, RealHeight;
        public readonly ObjRef[] Fonts = new ObjRef[10];
        public bool bRequestQuit, bAllowConsole, bHideMouse;
        /// <summary>The combo box whose list is open (a press outside the list closes it; HPConsole.MouseButton).</summary>
        public UWindowComboControl OpenCombo;
        public float QuitTime;

        /// <summary>UWindow.UWindowRootWindow.BeginPlay.</summary>
        public override void BeginPlay() { Root = this; MouseWindow = this; KeyFocusWindow = this; }

        /// <summary>UWindow.UWindowRootWindow.Created: look and feel, fonts.</summary>
        public override void Created()
        {
            LookAndFeel = new UWindowLookAndFeel();
            SetupFonts();
        }

        /// <summary>UWindow.UWindowRootWindow.MoveMouse: mouse enter/leave and MouseMove of the window under the mouse (or the capturing one).</summary>
        public void MoveMouse(float X, float Y)
        {
            MouseX = X; MouseY = Y;
            var newMouseWindow = !bMouseCapture ? FindWindowUnder(X, Y) : MouseWindow;
            if (newMouseWindow != MouseWindow)
            {
                MouseWindow.MouseLeave();
                newMouseWindow.MouseEnter();
                MouseWindow = newMouseWindow;
            }
            if (MouseX != OldMouseX || MouseY != OldMouseY)
            {
                OldMouseX = MouseX; OldMouseY = MouseY;
                MouseWindow.GetMouseXY(out float tx, out float ty);
                MouseWindow.MouseMove(tx, ty);
            }
        }

        public void DisableMouse() => bHideMouse = true;
        public void EnableMouse() => bHideMouse = false;

        public bool CheckCaptureMouseUp()
        {
            if (!bMouseCapture) return false;
            MouseWindow.GetMouseXY(out float x, out float y);
            MouseWindow.LMouseUp(x, y);
            bMouseCapture = false;
            return true;
        }

        public bool CheckCaptureMouseDown()
        {
            if (!bMouseCapture) return false;
            MouseWindow.GetMouseXY(out float x, out float y);
            MouseWindow.LMouseDown(x, y);
            bMouseCapture = false;
            return true;
        }

        public void CancelCapture() => bMouseCapture = false;

        public void CaptureMouse(UWindowWindow W = null)
        {
            bMouseCapture = true;
            if (W != null) MouseWindow = W;
        }

        /// <summary>UWindow.UWindowRootWindow.CloseActiveWindow: Esc in UWindow mode.</summary>
        public void CloseActiveWindow()
        {
            if (ActiveWindow != null) ActiveWindow.EscClose(); else Console.CloseUWindow();
        }

        public override void Resized() => ResolutionChanged(WinWidth, WinHeight);

        /// <summary>UWindow.UWindowRootWindow.SetScale.</summary>
        public void SetScale(float NewScale)
        {
            WinWidth = RealWidth / NewScale;
            WinHeight = RealHeight / NewScale;
            GUIScale = NewScale;
            ClippingRegion = new Region(0, 0, (int)WinWidth, (int)WinHeight);
            SetupFonts();
            Resized();
        }

        /// <summary>UWindow.UWindowRootWindow.SetPosScaled.</summary>
        public void SetPosScaled(Canvas c, float X, float Y) => c.SetPos(X * GUIScale, Y * GUIScale);

        /// <summary>UWindow.UWindowRootWindow.DrawTileScaled: only the size is scaled (the texture rectangle is not).</summary>
        public void DrawTileScaled(Canvas c, ObjRef Tex, float XL, float YL, float U, float V, float UL, float VL) =>
            c.DrawTile(Tex, XL * GUIScale, YL * GUIScale, U, V, UL, VL);

        /// <summary>UWindow.UWindowRootWindow.SetupFonts (GUIScale 2 uses the 20/30 pixel Tahoma fonts).</summary>
        public void SetupFonts()
        {
            bool big = GUIScale == 2f;
            Fonts[F_Normal] = new ObjRef(big ? "UWindowFonts.Tahoma20" : "UWindowFonts.Tahoma10");
            Fonts[F_Bold] = new ObjRef(big ? "UWindowFonts.TahomaB20" : "UWindowFonts.TahomaB10");
            Fonts[F_Large] = new ObjRef(big ? "UWindowFonts.Tahoma30" : "UWindowFonts.Tahoma20");
            Fonts[F_LargeBold] = new ObjRef(big ? "UWindowFonts.TahomaB30" : "UWindowFonts.TahomaB20");
            Fonts[F_HPMenuLarge] = new ObjRef("UWindow.FontHPMenuLarge");
        }

        public override void HideWindow() { }

        /// <summary>UWindow.UWindowRootWindow.DoQuitGame: closes everything and asks the host to quit.</summary>
        public void DoQuitGame()
        {
            Close();
            Console?.Host?.QuitGame();
        }

        public override void Tick(float Delta)
        {
            if (bRequestQuit)
            {
                if (QuitTime > 0.25f) DoQuitGame();
                QuitTime += Delta;
            }
        }

        public override bool WaitModal()
        {
            if (ModalWindow != null && ModalWindow.bWindowVisible) return true;
            ModalWindow = null;
            return false;
        }

        // texture sizes through the canvas back end (cached by it)
        internal int TexU(ObjRef t) => Console != null && Console.TexSize(t, out int u, out _) ? u : 0;
        internal int TexV(ObjRef t) => Console != null && Console.TexSize(t, out _, out int v) ? v : 0;
    }

    /// <summary>UWindow.UWindowClientWindow: closing a client window closes its parent.</summary>
    public class UWindowClientWindow : UWindowWindow
    {
        public override void Close(bool bByParent = false)
        {
            if (!bByParent && ParentWindow != null && ParentWindow != Root) ParentWindow.Close(bByParent);
            base.Close(bByParent);
        }
    }

    /// <summary>UWindow.UWindowDialogClientWindow: owns dialog controls (tab order) and receives their notifications.</summary>
    public class UWindowDialogClientWindow : UWindowClientWindow
    {
        public float DesiredWidth, DesiredHeight;
        public UWindowDialogControl TabLast;

        public virtual void Notify(UWindowDialogControl C, byte E) { }

        /// <summary>UWindow.UWindowDialogClientWindow.CreateControl.</summary>
        public T CreateControl<T>(float X, float Y, float W, float H, UWindowWindow OwnerW = null) where T : UWindowDialogControl, new()
        {
            var c = CreateWindow<T>(X, Y, W, H, OwnerW);
            c.Register(this);
            c.Notify(DE_Created);
            if (TabLast == null) { TabLast = c; c.TabNext = c; c.TabPrev = c; }
            else
            {
                c.TabNext = TabLast.TabNext;
                c.TabPrev = TabLast;
                TabLast.TabNext.TabPrev = c;
                TabLast.TabNext = c;
                TabLast = c;
            }
            return c;
        }

        public override void Paint(Canvas C, float X, float Y)
        {
            base.Paint(C, X, Y);
            LookAndFeel?.DrawClientArea(this, C);
        }
    }
}
