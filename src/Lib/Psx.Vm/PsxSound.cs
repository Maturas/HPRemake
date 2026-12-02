using System;
using System.Collections.Generic;
using Psx.Formats;
using Psx.Formats.Audio;
using Psx.Formats.Wad;

namespace Psx.Vm
{
    /// <summary>What a voice plays: sample table kind (0 front end, 1 bank A, 2 bank B, 3 switchable bank, 4 streams) and index.</summary>
    public struct PsxSoundRef
    {
        public int Kind, Index, Bank;
        public override string ToString() => Kind == 3 ? $"bank{Bank}:{Index}" : $"{Kind}:{Index}";
    }

    /// <summary>Where the VM's sound driver sends its voices (Unity AudioSources; null = silent, state still tracked).</summary>
    public interface IPsxSoundOut
    {
        /// <param name="voice">Unique voice handle (group * 32 + channel).</param>
        /// <param name="vol">0..0x7F.</param><param name="pitch">4096 = the sample's own rate.</param>
        /// <param name="left">Left/right volume 0..0x7F (negative = phase-inverted "behind" in the original).</param>
        void Start(int voice, PsxSoundRef r, int vol, int pitch, int left, int right);
        void Stop(int voice);
        void Update(int voice, int vol, int pitch, int left, int right);
    }

    /// <summary>
    /// P1.2: the VM side of the PS1 sound driver (HP1 EURO1.GAM). Ported: the strat-facing layer — channel groups
    /// (+0xBC, !0x4CE6C), the sample lookup by kind incl. the switchable-bank remap (!0x4CDD0; the current bank is the
    /// TROP zone byte under the camera, !0x555C8 / !0x5508C), play (!0x3879C: volume * strat +0xC0 &gt;&gt; 7, pitch 2^(p/4096)
    /// with the strat's +0xC1 offset, !0x4D7CC; start silent beyond the outer range +0xB4), the per-frame positional
    /// update of every strat's voices (!0x369F0 / !0x3684C: distance with y doubled, !0x4CF7C; volume 0x7F inside the
    /// inner range +0xB0 falling linearly to 0 at +0xB4, panned by the angle to the camera in quadrants, !0x4D0EC),
    /// the voice mask +0xB8 (a strat is not freed while its voices play), stop / volume / pitch ops.
    /// Voice lifetime: a non-looping voice ends after its decoded length at its pitch (the ADPCM end flag), a looping
    /// one (ADPCM loop flags) runs until stopped.
    /// // Not the original: the SPU voice allocator, ADSR envelopes, reverb and the CD streaming of speech are not
    /// emulated (the host plays decoded PCM); voices per group are capped at 32 like the native group size.
    /// </summary>
    public sealed class PsxSound
    {
        readonly StratVm _vm;
        WadFile _wad;
        public IPsxSoundOut Out;
        /// <summary>Started voices (for tests / logs): (tick, ref, vol, pitch).</summary>
        public readonly List<(long tick, PsxSoundRef r, int vol, int pitch)> Log = new List<(long, PsxSoundRef, int, int)>();

        /// <summary>Diagnostics: actor index and WAD offset of the instruction that started each logged voice.</summary>
        public readonly List<(int actor, int pc)> Starters = new List<(int, int)>();

        sealed class Voice { public PsxSoundRef R; public int Vol, Pitch, L, Rt; public bool Loop, Silent; public double End; public uint Strat; }
        sealed class Group { public int Kind; public readonly Voice[] V = new Voice[32]; }
        readonly Dictionary<int, Group> _groups = new Dictionary<int, Group>();
        int _nextGroup = 1;
        readonly Dictionary<(int, int, int), (double secs, bool loop)> _len = new Dictionary<(int, int, int), (double, bool)>();
        double _now;   // seconds of logic time

        public PsxSound(StratVm vm) { _vm = vm; }

        public void Load(WadFile w)
        {
            _wad = w;
            foreach (var g in _groups.Values) for (int i = 0; i < 32; i++) if (g.V[i] != null) Out?.Stop(0);
            _groups.Clear();
            _len.Clear();
        }

        public WadFile Wad => _wad;

        /// <summary>!0x4CE6C: a channel group of <paramref name="kind"/> (0 sfx, 1/2 streams); returns its handle.</summary>
        public int AllocGroup(int kind, int count)
        {
            int h = _nextGroup++;
            _groups[h] = new Group { Kind = kind };
            return h;
        }

        public void FreeGroup(int h)
        {
            if (!_groups.TryGetValue(h, out var g)) return;
            for (int i = 0; i < 32; i++) if (g.V[i] != null) { Out?.Stop(h * 32 + i); g.V[i] = null; }
            _groups.Remove(h);
        }

        /// <summary>The ADPCM data of a sample (offset in the WAD, size), or size 0.</summary>
        public (int off, int size, int rate) Locate(PsxSoundRef r)
        {
            if (_wad == null) return (0, 0, 0);
            var s = _wad.Sounds;
            switch (r.Kind)
            {
                case 1:
                case 2:
                {
                    var list = r.Kind == 1 ? s.A : s.B;
                    if (r.Index < 0 || r.Index >= list.Count) return (0, 0, 0);
                    int p = r.Kind == 1 ? s.ADataOffset : s.BDataOffset;
                    for (int i = 0; i < r.Index; i++) p += (int)list[i].Size;
                    return (p, (int)list[r.Index].Size, Rate(list[r.Index]));
                }
                case 3:
                {
                    var bank = s.Banks.Find(b => b.Bit == r.Bank);
                    if (bank == null || r.Index < 0 || r.Index >= bank.Records.Count) return (0, 0, 0);
                    int p = _wad.StreamOffset + s.StreamBase + bank.StreamOffset;
                    for (int i = 0; i < r.Index; i++) p += (int)bank.Records[i].Size;
                    return (p, (int)bank.Records[r.Index].Size, Rate(bank.Records[r.Index]));
                }
                case 4:
                {
                    if (r.Index < 0 || r.Index >= s.Streams.Count) return (0, 0, 0);
                    var st = s.Streams[r.Index];
                    return (_wad.StreamOffset + s.StreamBase + st.Offset, st.Size, st.Rate);
                }
            }
            return (0, 0, 0);
        }

        /// <summary>Sample rate of a bank record: its SPU pitch word (4096 = 44.1 kHz). // uncertain: Rate vs Pitch field roles.</summary>
        static int Rate(SampleRecord r) => r.Pitch != 0 ? (int)Math.Round(r.Pitch * 44100.0 / 4096) : (int)Math.Max(1, r.Rate);

        /// <summary>
        /// FB1119 P5: the voices a sample plays on: 2 for a stereo stream (stream record kind bit 0, !0x4B56C: request +0x3E
        /// = (kind &amp; 1) + 1; HP1 has 209 such streams, the music), else 1.
        /// </summary>
        public int Channels(PsxSoundRef r)
        {
            if (r.Kind != 4 || _wad?.Sounds == null || r.Index < 0 || r.Index >= _wad.Sounds.Streams.Count) return 1;
            return (_wad.Sounds.Streams[r.Index].Kind & 1) + 1;
        }

        (double secs, bool loop) Length(PsxSoundRef r)
        {
            var k = (r.Kind, r.Index, r.Bank);
            if (_len.TryGetValue(k, out var v)) return v;
            if (Channels(r) == 2)
            {
                // one channel's length (the chunks interleave L, R), as the stereo decode walks it
                var pcm2 = Pcm(r, out int rate2, out bool lp2, out _);
                v = (rate2 > 0 ? pcm2.Length / 2 / (double)rate2 : 0, lp2);
                _len[k] = v;
                return v;
            }
            var (off, size, rate) = Locate(r);
            bool loop = false;
            int blocks = 0;
            if (size > 0)
            {
                var d = _wad.Data;
                for (int b = 0; b < size / 16 && off + b * 16 + 1 < d.Length; b++)
                {
                    blocks++;
                    byte f = d[off + b * 16 + 1];
                    if ((f & 2) != 0 && (f & 1) != 0) { loop = true; break; }   // end with "repeat": a loop
                    if ((f & 1) != 0) break;
                }
            }
            v = (rate > 0 ? blocks * 28.0 / rate : 0, loop);
            _len[k] = v;
            return v;
        }

        /// <summary>Decoded PCM of a sample (for the host).</summary>
        public short[] Pcm(PsxSoundRef r, out int rate, out bool loops) => Pcm(r, out rate, out loops, out _);

        /// <summary>
        /// P1.3 (p1next): the voice's ADSR words as the driver hands them to SpuSetVoiceAttr (!0x48228): the sample
        /// record's +0xC / +0xE for bank samples (kinds 1-3), 0x1F1F / 0x1FC8 for streams (!0x4995C).
        /// </summary>
        public (ushort adsr1, ushort adsr2) Adsr(PsxSoundRef r)
        {
            var s = _wad?.Sounds;
            if (s == null) return (0x1F1F, 0x1FC8);
            switch (r.Kind)
            {
                case 1: case 2:
                {
                    var list = r.Kind == 1 ? s.A : s.B;
                    if (r.Index >= 0 && r.Index < list.Count) return (list[r.Index].Adsr1, list[r.Index].Adsr2);
                    break;
                }
                case 3:
                {
                    var bank = s.Banks.Find(b => b.Bit == r.Bank);
                    if (bank != null && r.Index >= 0 && r.Index < bank.Records.Count) return (bank.Records[r.Index].Adsr1, bank.Records[r.Index].Adsr2);
                    break;
                }
            }
            return (0x1F1F, 0x1FC8);
        }

        /// <summary>
        /// P1.3 (p1next): the SPU voice's left / right output gains (-1..1) from the driver's volume and the pan of
        /// !0x4D0EC: a negative side volume (a sound behind the listener) is a phase-inverted channel on the SPU.
        /// P1.3 round 6 (FB1119 P4): the driver keeps that sign only in sound mode 2 (!0x48A78 / !0x488C4: the voice
        /// volume command makes both sides positive unless the mode, !0x78798 +0xA4 set from the saved option
        /// !0x82474, is 2, the surround setting); the default mode is 1 (!0x3418C: stereo, both volumes 0x7F), so by
        /// default nothing is phase-inverted. <paramref name="surround"/> = mode 2. (With the sign kept, every sound
        /// behind Harry played with one channel inverted on ordinary stereo output: hollow, cancelling in mono.)
        /// </summary>
        public static (float left, float right) ChannelGains(int vol, int left, int right, bool surround = false)
        {
            left = Math.Clamp(left, -0x7F, 0x7F); right = Math.Clamp(right, -0x7F, 0x7F);
            if (!surround) { left = Math.Abs(left); right = Math.Abs(right); }
            return (vol / 127f * left / 127f, vol / 127f * right / 127f);
        }

        /// <summary>
        /// P1.3: decoded PCM of a sample as an SPU voice plays it (up to the ADPCM end block) and the repeat point a
        /// looping voice jumps back to (the "loop start" block, <see cref="SpuAdpcm.DecodeVoice"/>).
        /// </summary>
        public short[] Pcm(PsxSoundRef r, out int rate, out bool loops, out int loopStart)
        {
            var (off, size, rt) = Locate(r);
            rate = rt;
            loopStart = 0;
            if (size <= 0) { loops = false; return Array.Empty<short>(); }
            if (Channels(r) == 2)
            {
                // FB1119 P5: interleaved L/R frames; loopStart in frames. (Played as one mono voice the two channels'
                // 0x400-byte chunks alternated: the music ran at half speed with a 40 ms stutter.)
                var st = SpuAdpcm.DecodeStereo(_wad.Data, off, size, out loops, out loopStart);
                if (!loops || loopStart * 2 >= st.Length) loopStart = 0;
                return st;
            }
            var pcm = SpuAdpcm.DecodeVoice(_wad.Data, off, size, out loops, out loopStart);
            loops = Length(r).loop;
            if (!loops || loopStart >= pcm.Length) loopStart = 0;
            return pcm;
        }

        /// <summary>!0x4CDD0: sample id -> table entry; high 16 bits set = switchable-bank sound remapped through the
        /// bank map (byte [bank + id * 16]) of the current bank (TROP zone under the camera).</summary>
        bool Resolve(int kind, int id, out PsxSoundRef r)
        {
            r = new PsxSoundRef { Kind = kind, Index = id & 0xFFFF };
            if ((uint)id >> 16 == 0) return true;
            var s = _wad?.Sounds;
            if (s == null || s.SwitchMap < 0) return false;
            int bank = CurrentBank();
            if ((s.SwitchMask & (1u << bank)) == 0) return false;
            int m = s.SwitchMap + bank + (id & 0xFFFF) * 16;
            if (m >= _wad.Data.Length) return false;
            r.Index = _wad.Data[m];
            r.Bank = bank;
            r.Kind = 3;
            return true;
        }

        /// <summary>!0x555C8 / !0x5508C: byte 1 of the TROP zone record of the camera's grid cell (map header +0x48 table).</summary>
        public int CurrentBank()
        {
            var r = _vm.Ram;
            if (_wad == null || !_wad.Has("TROP")) return 0;
            uint cam = _vm.ObjB, hdr = r.U32(0x80078AE0);
            if (cam == 0 || hdr == 0) return 0;
            int x = r.S32(cam + 0x34) >> 12, z = r.S32(cam + 0x3C) >> 12;
            int w = r.S32(hdr + 0x10);
            uint tbl = r.U32(hdr + 0x48);
            if (tbl == 0 || x < 0 || z < 0) return 0;
            uint idx = r.U32(tbl + (uint)((w * z + x) * 4));
            var tc = _wad["TROP"];
            int count = Bin.S32(_wad.Data, tc.Offset), n840 = Bin.S32(_wad.Data, tc.Offset + 4);
            if (idx >= (uint)count) idx = 0;
            int rec = tc.Offset + 8 + n840 * 32 + (int)idx * 12;
            return rec + 1 < _wad.Data.Length ? _wad.Data[rec + 1] : 0;
        }

        /// <summary>
        /// Starts a voice in group <paramref name="g"/>: !0x3879C + !0x4CD3C. Returns the channel (0..31) or -1.
        /// </summary>
        /// <summary>
        /// P1.3 round 6 (FB1119 P4): the driver's volume command (!0x4BB2C, command 9) takes min(vol, 0x80). The play ops
        /// shift the script's 20.12 volume unsigned (!0x38D08: <c>vol &gt;&gt; 12</c>, then <c>* +0xC0 &gt;&gt; 7</c>), so a negative
        /// script volume arrives as about 0xFE000 and plays at the full 0x80. Harry's footsteps (HP1 bank A sample 0) are
        /// started that way: unclamped, their gain was some 8000 (the filter's gains before FB1119 P4: hard clipping on
        /// every step; after it the AudioSource volume clamp hid it at 1).
        /// </summary>
        public static int DriverVolume(int vol) => vol > 0x80 ? 0x80 : vol;

        public int Start(int g, int kind, int id, int vol, int pitch, uint strat, int left, int right, bool silent = false)
        {
            if (!_groups.TryGetValue(g, out var grp)) return -1;
            if (!Resolve(kind, id, out var sr)) return -1;
            vol = DriverVolume(vol);
            var (secs, loop) = Length(sr);
            if (secs <= 0) return -1;
            int ch = Array.FindIndex(grp.V, v => v == null);
            if (ch < 0) return -1;
            var vo = new Voice { R = sr, Vol = vol, Pitch = pitch, L = left, Rt = right, Loop = loop, Silent = silent, Strat = strat, End = _now + secs * 4096.0 / Math.Max(1, pitch) };
            grp.V[ch] = vo;
            Log.Add((_vm.Tick, sr, vol, pitch));
            uint cs = _vm.CurrentStrat;
            Starters.Add((_vm.ActorOf(cs), cs == 0 ? 0 : _vm.WadOffsetOfAddr(_vm.Ram.U32(cs) - 4)));
            Out?.Start(g * 32 + ch, sr, vol, pitch, silent ? 0 : left, silent ? 0 : right);
            return ch;
        }

        /// <summary>!0x4CF48 after !0x4CDD0: the channel of group g playing sample (kind, id), or -1.</summary>
        public int FindPlaying(int g, int kind, int id)
        {
            if (!_groups.TryGetValue(g, out var grp) || !Resolve(kind, id, out var sr)) return -1;
            for (int i = 0; i < 32; i++)
            {
                var v = grp.V[i];
                if (v != null && v.R.Kind == sr.Kind && v.R.Index == sr.Index && v.R.Bank == sr.Bank) return i;
            }
            return -1;
        }

        public bool IsPlaying(int g, int ch)
        {
            if (!_groups.TryGetValue(g, out var grp)) return false;
            if (ch == 0xFFFF || ch == -1) return Array.Exists(grp.V, v => v != null);
            return ch >= 0 && ch < 32 && grp.V[ch] != null;
        }

        /// <summary>!0x4CF14: stop one channel (0xFFFF = all).</summary>
        public void Stop(int g, int ch)
        {
            if (!_groups.TryGetValue(g, out var grp)) return;
            for (int i = 0; i < 32; i++)
                if ((ch == 0xFFFF || ch == i) && grp.V[i] != null) { grp.V[i] = null; Out?.Stop(g * 32 + i); }
        }

        /// <summary>!0x4CEE0 subset: set volume (flag 8) or pitch (flag 4) of a channel.</summary>
        public void Set(int g, int ch, int? vol, int? pitch)
        {
            if (!_groups.TryGetValue(g, out var grp) || ch < 0 || ch >= 32 || grp.V[ch] == null) return;
            var v = grp.V[ch];
            if (vol.HasValue) v.Vol = DriverVolume(vol.Value);
            if (pitch.HasValue)
            {
                double left = Math.Max(0, v.End - _now) * v.Pitch;
                v.Pitch = Math.Max(1, pitch.Value);
                v.End = _now + left / v.Pitch;
            }
            Out?.Update(g * 32 + ch, v.Vol, v.Pitch, v.L, v.Rt);
        }

        // ------------------------------------------------------------------ strat side
        /// <summary>!0x4D7CC: 2^(p/4096) in 20.12 (cubic series; negative p = 1 / series).</summary>
        public static int Exp2(int p)
        {
            if (p == 0) return 0x1000;
            long a = Math.Abs((long)p);
            long sq = a * a >> 12, cu = a * sq >> 12;
            long v = (a * 0xB17 >> 12) + (sq * 0x3D8 >> 12) + 0x1000 + (cu * 0xE3 >> 12);
            if (p > 0) return (int)v;
            return v == 0 ? 0 : (int)(0x100000 / v << 4);
        }

        /// <summary>!0x4CF7C: distance (y doubled, (d &gt;&gt; 6)² sums, SquareRoot12) and angle to the camera (4096 steps).</summary>
        public void DistAngle(uint s, out uint dist, out int angle)
        {
            var r = _vm.Ram;
            int ex = r.S32(0x80078994), ey = r.S32(0x80078998), ez = r.S32(0x8007899C);
            long dx = r.S32(s + 0x34) - ex >> 6, dy = r.S32(s + 0x38) - ey >> 5, dz = r.S32(s + 0x3C) - ez >> 6;
            long sum = dx * dx + dy * dy + dz * dz;
            dist = (uint)ObjOps.Sqrt12((int)Math.Min(sum, int.MaxValue));
            angle = ObjOps.Ratan2(_vm, (int)dx, (int)dz) - r.S16(0x8007898E) & 0xFFF;
        }

        /// <summary>!0x4D0EC: left/right from the distance (inner +0x20 / outer +0x24 of the request) and angle.</summary>
        public static void Pan(uint dist, int angle, uint inner, uint outer, out int left, out int right)
        {
            int l, rt;
            if (outer < dist) { l = rt = 0; }
            else
            {
                int v = 0x7F;
                if (dist >= inner && outer - inner != 0) v = (int)((outer - dist) * 0x7F / (outer - inner));
                l = rt = v;
            }
            int q = angle >> 10;
            if (angle != 0)
            {
                if (q == 1) { rt = rt * (angle - 0x400) >> 10; l = -l; }
                else if (q == 0) rt = rt * (0x400 - angle) >> 10;
                else if (q == 2) { l = l * (0xC00 - angle) >> 10; rt = -rt; }
                else l = l * (angle - 0xC00) >> 10;
            }
            left = l; right = rt;
        }

        /// <summary>!0x3879C: start sample <paramref name="id"/> for strat s in its group (allocated on first use, kind
        /// <paramref name="groupKind"/>); returns the channel or -1. The caller sets the +0xB8 bit.</summary>
        public int StratPlay(uint s, int groupKind, int tableKind, int id, int vol, int pitchOffset)
        {
            var r = _vm.Ram;
            int po = pitchOffset + r.S8(s + 0xC1) * 0x40;
            po = Math.Clamp(po, -0xA000, 0xA000);
            DistAngle(s, out uint dist, out int ang);
            bool silent = dist >= r.U32(s + 0xB4);
            int g = r.S32(s + 0xBC);
            if (g == 0)
            {
                r.W8(s + 0xAF, (byte)groupKind);
                g = AllocGroup(groupKind, 1);
                r.W32(s + 0xBC, g);
            }
            Pan(dist, ang, r.U32(s + 0xB0), r.U32(s + 0xB4), out int le, out int ri);
            return Start(g, tableKind, id, vol * r.U8(s + 0xC0) >> 7, Exp2(po), s, le, ri, silent);
        }

        /// <summary>
        /// Per frame: advance voice lifetimes by one logic tick and run the per-strat update !0x3684C over both lists
        /// (positional volume/pan of the strat's group, +0xB8 = mask of channels still playing).
        /// </summary>
        public void Frame(double dt)
        {
            _now += dt;
            foreach (var kv in _groups)
            {
                var grp = kv.Value;
                for (int i = 0; i < 32; i++)
                {
                    var v = grp.V[i];
                    if (v != null && !v.Loop && v.End <= _now) { grp.V[i] = null; Out?.Stop(kv.Key * 32 + i); }
                }
            }
            var r = _vm.Ram;
            foreach (uint head in new[] { _vm.ListHead, 0x80078A3Cu })
                for (uint s = r.U32(head); s != 0; s = r.U32(s + 0xC))
                {
                    int g = r.S32(s + 0xBC);
                    if (g == 0 || r.U32(s + 0xB8) == 0) continue;
                    if (!_groups.TryGetValue(g, out var grp)) { r.W32(s + 0xB8, 0); continue; }
                    int le = 0, ri = 0;
                    bool hidden = (r.U32(s + 0xA0) & 0x18000) == 0x18000;
                    if (!hidden)
                    {
                        DistAngle(s, out uint dist, out int ang);
                        if (dist < r.U32(s + 0xB4)) Pan(dist, ang, r.U32(s + 0xB0), r.U32(s + 0xB4), out le, out ri);
                    }
                    uint mask = 0;
                    for (int i = 0; i < 32; i++)
                    {
                        var v = grp.V[i];
                        if (v == null) continue;
                        mask |= 1u << i;
                        if (v.L != le || v.Rt != ri || v.Silent) { v.L = le; v.Rt = ri; v.Silent = false; Out?.Update(g * 32 + i, v.Vol, v.Pitch, le, ri); }
                    }
                    r.W32(s + 0xB8, mask);
                    if (mask == 0 && hidden) { FreeGroup(g); r.W32(s + 0xBC, 0); }
                }
        }

        /// <summary>!0x3515C (sound part): a freed strat releases its group.</summary>
        public void StratFreed(uint s)
        {
            int g = _vm.Ram.S32(s + 0xBC);
            if (g != 0 && _vm.Ram.U32(s + 0xB8) == 0) { FreeGroup(g); _vm.Ram.W32(s + 0xBC, 0); }
        }
    }
}
