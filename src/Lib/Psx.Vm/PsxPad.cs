namespace Psx.Vm
{
    /// <summary>PS1 digital pad bits (pressed = 1, i.e. the inverted hardware word).</summary>
    public static class PadBit
    {
        public const uint Select = 0x1, L3 = 0x2, R3 = 0x4, Start = 0x8, Up = 0x10, Right = 0x20, Down = 0x40, Left = 0x80;
        public const uint L2 = 0x100, R2 = 0x200, L1 = 0x400, R1 = 0x800, Triangle = 0x1000, Circle = 0x2000, Cross = 0x4000, Square = 0x8000;
    }

    /// <summary>
    /// The pad-to-game translation of EURO1.GAM!0x131CC (HP1), applied once per logic tick before the strats run.
    /// Inputs: the pressed buttons (PS1 bit layout) and, for an analog pad, the left stick bytes (0..255, 0x80 centre).
    /// Outputs, read by the strats through vars 0x3F (buttons !0x78E10), 0x42/0x43 (stick x/y !0x78DF4/!0x78DF0, ±0x2000),
    /// 0x44 (magnitude !0x78DB0), 0x45 (stick angle !0x78DD8), 0x46 (camera-relative angle, + !0x78D8C = camera yaw)
    /// and 0x47 (pad type !0x78DE4: 1 digital, 2 analog).
    /// The calibration is the defaults of !0x12E44 (centre 0x80, range 0..0xFF).
    /// // Not the original (P1.1): the pad driver (port scan, multitap, vibration, the config byte +0x32 of the pad
    /// // record) is replaced by these inputs; all button groups are enabled (config 0x3F).
    /// </summary>
    public static class PsxPad
    {
        const uint Buttons = 0x80078E10, StickX = 0x80078DF4, StickY = 0x80078DF0, Mag = 0x80078DB0, Angle = 0x80078DD8;
        const uint CamYaw = 0x80078D8C, PadType = 0x80078DE4;
        // !0x12E44 defaults
        const int Centre = 0x80, MagLimit = 47, DirDead = 84, DigLo = 0x40, DigHi = 0xBF;

        /// <param name="pressed">PadBit mask.</param>
        /// <param name="lx">Left stick x (0 = left, 0xFF = right) or -1 for a digital pad.</param>
        /// <param name="ly">Left stick y (0 = up, 0xFF = down).</param>
        public static void Apply(StratVm vm, uint pressed, int lx = -1, int ly = -1)
        {
            var r = vm.Ram;
            bool analog = lx >= 0;
            int sx = 0, sy = 0, mag = 0, ang = 0;
            uint outb = pressed & 9;
            r.W16(CamYaw, r.S16(0x8007898E));
            r.W32(PadType, analog ? 2 : 1);
            if (mag < MagLimit)
            {
                if ((pressed & PadBit.Up) != 0) sy = 0x1FC0;
                if ((pressed & PadBit.Down) != 0) sy = -0x2000;
                if ((pressed & PadBit.Left) != 0) sx = 0x1FC0;
                if ((pressed & PadBit.Right) != 0) sx = -0x2000;
                outb |= pressed & 0xF0;
                ang = ObjOps.Ratan2(vm, sx, sy);
                if ((pressed & 0xF0) != 0) { mag = 0xB5; r.W32(PadType, 2); }
                if (analog && mag < MagLimit)
                {
                    if (lx < DigLo) outb |= 0x80;
                    if (DigHi < lx) outb |= 0x20;
                    if (ly < DigLo) outb |= 0x10;
                    if (DigHi < ly) outb |= 0x40;
                    sx = System.Math.Clamp(Centre - lx, -0x80, 0x7F) * 0x40;
                    sy = System.Math.Clamp(Centre - ly, -0x80, 0x7F) * 0x40;
                    mag = ObjOps.Sqrt12(sx * sx + sy * sy) >> 12;
                    ang = ObjOps.Ratan2(vm, sx, sy);
                }
            }
            outb |= pressed & (0x8000 | 0x4000 | 0xC00 | 0x2000 | 0x1300);
            r.W32(StickX, sx); r.W32(StickY, sy); r.W32(Mag, mag); r.W16(Angle, (short)ang);
            uint pl = vm.ObjA;
            if (DirDead < mag && pl != 0)
            {
                int d = (int)((((uint)r.U16(CamYaw) + (uint)(ushort)ang & 0xFFF) - (uint)(r.S32(pl + 0x28) >> 12)) * 0x100000) >> 0x14;
                if (((uint)(d + 0x1FF) & 0xFFFF) < 0x3FF) outb |= 0x10000;
                if (-0x680 < d && d < -0x180) outb |= 0x80000;
                if (((uint)(d - 0x181) & 0xFFFF) < 0x4FF) outb |= 0x40000;
                if (0xC00 < ((uint)(d + 0x600) & 0xFFFF)) outb |= 0x20000;
            }
            r.W32(Buttons, outb);
            // P1.3 (p1hp2): HP2's pad read (!0x13208) ends with !0x7DF7C = ~x, !0x7DF78 = ~y: the stored stick axes are
            // bitwise inverted after the direction bits were made (HP1 !0x131CC stores them as they are). Strats reading
            // vars 0x42/0x43 (the attic chest of T1L2M003, +0x10C97C) depend on it.
            if (vm.Game.Game == Psx.Formats.Strat.PsxGame.HP2) { r.W32(StickX, ~sx); r.W32(StickY, ~sy); }
        }

        /// <summary>
        /// !0x240D4: the view from the camera strat (objB): pitch = rot.x, yaw = rot.y (4096-step), eye = objB position
        /// minus a quarter of the view direction (1024 units). Also stores the camera yaw (!0x7898E) the pad code uses.
        /// </summary>
        public static bool CameraView(StratVm vm, out int ex, out int ey, out int ez, out int pitch, out int yaw)
        {
            var r = vm.Ram;
            uint c = vm.ObjB;
            ex = ey = ez = pitch = yaw = 0;
            if (c == 0) return false;
            pitch = (short)(r.S32(c + 0x24) >> 12);
            yaw = r.S32(c + 0x28) >> 12;
            r.W16(0x8007898C, (short)pitch); r.W16(0x8007898E, (short)yaw);
            ex = r.S32(c + 0x34) - (vm.Sin(yaw) * vm.Sin(-pitch + 0x400) >> 14);
            ey = r.S32(c + 0x38) - ((int)((uint)r.U16(0x8006C940 + (uint)((-pitch & 0xFFF) * 2)) << 16) >> 18);
            ez = r.S32(c + 0x3C) - (vm.Sin(yaw + 0x400) * vm.Sin(-pitch + 0x400) >> 14);
            // P1.3 (p1next): !0x240D4 stores the eye at !0x78994 (read by the HUD projection !0x40AE0, the positional
            // sound !0x369F0 and the low-detail distance); it was never written, so those used (0, 0, 0)
            r.W32(0x80078994, ex); r.W32(0x80078998, ey); r.W32(0x8007899C, ez);
            return true;
        }
    }
}
