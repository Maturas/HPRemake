using System;
using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Payloads of the co-op protocol (engine-free; NGO only carries the bytes as named messages).
    /// Host-authoritative (M2.md §2): clients send input, the host sends snapshot deltas every tick.
    /// </summary>
    public static class NetProtocol
    {
        /// <summary>Bumped for incompatible payload changes; checked during connection approval.</summary>
        public const ushort Version = 10; // 10: actor-state v8 (HP3 spawned static meshes, bone attachments) and the HP3 creature slot (FB1210 C7/C10). 9: lobby mode (story co-op / experimental PvP duel, H2.11). 8: 32-bit input button masks (co-op teleport, coop-rules.md §8). 7: level/load epochs in input, game in lobby, live mesh materials in actor state.

        public const string InputMessage = "hp.input";
        public const string SnapshotMessage = "hp.snapshot";
        public const string AssignMessage = "hp.assign";
        public const string JoinRequestMessage = "hp.join";
        public const string LeaveMessage = "hp.leave";
        /// <summary>Host → client, reliable: presentation events of one tick (sounds, music cues, HUD sounds).</summary>
        public const string EventsMessage = "hp.events";
        /// <summary>Host → client, reliable: the level and presentation epoch (connect, level change, load).</summary>
        public const string LevelMessage = "hp.level";
        /// <summary>Client → host, reliable: the canvas size and subtitle setting of each of the client's views.</summary>
        public const string ViewMessage = "hp.view";

        /// <summary>Host → client, reliable: the lobby (members, chosen level, lobby/in-game) whenever it changes.</summary>
        public const string LobbyStateMessage = "hp.lobby";
        /// <summary>Client → host, reliable: this machine's name, local player count and ready flag.</summary>
        public const string LobbySetMessage = "hp.lobbyset";
        /// <summary>Client → host, reliable: the client's game session exists and wants the level message.</summary>
        public const string SessionReadyMessage = "hp.ready";

        /// <summary>Frames repeated in every input message (covers 3 consecutive lost packets).</summary>
        public const int InputRedundancy = 4;

        // Approval: [u16 version][u8 local players][str machine name (optional)][u8 capabilities (optional)].
        const byte Hp3Capability = 1;
        public static byte[] EncodeApproval(int localPlayers, string name = null, ushort? version = null)
        {
            var w = new ByteWriter(8);
            w.U16(version ?? Version);
            w.U8((byte)localPlayers);
            w.Str(name ?? "");
            w.U8(Hp3Capability);
            return w.ToArray();
        }

        /// <summary>The machine name of an approval payload ("" when absent).</summary>
        public static string ApprovalName(byte[] payload)
        {
            if (payload == null || payload.Length <= 3) return "";
            try { var r = new ByteReader(payload); r.U16(); r.U8(); return r.Str() ?? ""; }
            catch (FormatException) { return ""; }
        }

        /// <summary>Whether the joining build understands HP3 lobby and presentation data.</summary>
        public static bool ApprovalSupportsHp3(byte[] payload)
        {
            if (payload == null || payload.Length <= 3) return false;
            try
            {
                var r = new ByteReader(payload);
                r.U16(); r.U8(); r.Str();
                return r.Remaining > 0 && (r.U8() & Hp3Capability) != 0;
            }
            catch (FormatException) { return false; }
        }

        public static bool TryDecodeApproval(byte[] payload, out ushort version, out int localPlayers)
        {
            version = 0;
            localPlayers = 0;
            if (payload == null || payload.Length < 3) return false;
            var r = new ByteReader(payload);
            version = r.U16();
            localPlayers = r.U8();
            return true;
        }
    }

    /// <summary>Client → host, every client tick: [i32 ack][u8 n] n × ([u8 slot][i32 firstSeq][u8 count] count × frame).</summary>
    public struct InputMessage
    {
        public struct SlotFrames
        {
            public int Slot;
            /// <summary>Sequence of the first frame; when <see cref="Predicted"/>: the host network tick it is meant for.</summary>
            public int FirstSequence;
            /// <summary>Not the original (M4.7): the client predicts this slot; sequences are target network ticks.</summary>
            public bool Predicted;
            public PlayerInputFrame[] Frames;
        }

        /// <summary>Newest snapshot tick the client holds (the host deltas against it).</summary>
        public int AckTick;
        /// <summary>M4.7: newest predicted-set tick the client holds (the host deltas the set against it); −1 none.</summary>
        public int SetAckTick;
        public byte Epoch;
        public SlotFrames[] Slots;

        public void Write(ByteWriter w)
        {
            w.I32(AckTick);
            w.I32(SetAckTick);
            w.U8(Epoch);
            w.U8((byte)(Slots?.Length ?? 0));
            if (Slots == null) return;
            foreach (var s in Slots)
            {
                w.U8((byte)(s.Slot | (s.Predicted ? 0x80 : 0)));
                w.I32(s.FirstSequence);
                w.U8((byte)s.Frames.Length);
                foreach (var f in s.Frames) f.Write(w);
            }
        }

        public static InputMessage Read(ByteReader r)
        {
            var m = new InputMessage { AckTick = r.I32(), SetAckTick = r.I32(), Epoch = r.U8() };
            int n = r.U8();
            m.Slots = new SlotFrames[n];
            for (int i = 0; i < n; i++)
            {
                int sb = r.U8();
                var s = new SlotFrames { Slot = sb & 0x7F, Predicted = (sb & 0x80) != 0, FirstSequence = r.I32() };
                int c = r.U8();
                s.Frames = new PlayerInputFrame[c];
                for (int k = 0; k < c; k++) s.Frames[k] = PlayerInputFrame.Read(r);
                m.Slots[i] = s;
            }
            return m;
        }
    }

    /// <summary>
    /// Host → client, every tick: [i32 tick][i32 baseline tick or −1][u8 epoch][u8 host flags] then the body. A
    /// <see cref="SnapshotSections"/> blob is delta-coded section by section against the baseline's sections
    /// ([u8 0xFF][VarU n] n × <see cref="SnapshotDelta"/>), so a section that changes length (an actor spawned, a HUD
    /// line drawn) does not shift the bytes of the others; any other payload is one <see cref="SnapshotDelta"/>
    /// ([u8 0] then the delta). Ticks are the host's network ticks (monotonic across level changes and loads, so a
    /// baseline is never ambiguous); the epoch tells the client which level/load the snapshot belongs to.
    /// Host flags: host-ruled session options (<see cref="FlagPrediction"/>).
    /// </summary>
    public static class SnapshotMessage
    {
        /// <summary>Not the original (co-op, owner 2026-11-13): the host's "Online prediction" setting is on; clients predict only then.</summary>
        public const byte FlagPrediction = 1;

        public static void Write(ByteWriter w, int tick, int baselineTick, byte[] baseline, byte[] snapshot, byte epoch = 0, byte flags = 0)
        {
            w.I32(tick);
            w.I32(baseline != null ? baselineTick : -1);
            w.U8(epoch);
            w.U8(flags);
            if (SnapshotSections.IsSectioned(snapshot))
            {
                // PERF (backlog1): sections are delta-coded in place (no copies of the sections of either snapshot).
                var cur = SnapshotSections.Ranges(snapshot);
                var bas = baseline != null && SnapshotSections.IsSectioned(baseline) ? SnapshotSections.Ranges(baseline) : null;
                w.U8(0xFF);
                w.VarU((uint)cur.Length);
                for (int i = 0; i < cur.Length; i++)
                {
                    bool hasBase = bas != null && i < bas.Length;
                    SnapshotDelta.Encode(hasBase ? baseline : null, hasBase ? bas[i].offset : 0, hasBase ? bas[i].count : 0,
                                         snapshot, cur[i].offset, cur[i].count, w);
                }
            }
            else
            {
                w.U8(0);
                SnapshotDelta.Encode(baseline, snapshot, w);
            }
        }

        /// <summary>Decodes against the client's history; false if the referenced baseline is no longer held.</summary>
        public static bool TryRead(ByteReader r, SnapshotHistory history, out int tick, out byte[] snapshot) =>
            TryRead(r, history, out tick, out _, out snapshot);

        public static bool TryRead(ByteReader r, SnapshotHistory history, out int tick, out byte epoch, out byte[] snapshot) =>
            TryRead(r, history, out tick, out epoch, out _, out snapshot);

        public static bool TryRead(ByteReader r, SnapshotHistory history, out int tick, out byte epoch, out byte flags, out byte[] snapshot)
        {
            tick = r.I32();
            int baseTick = r.I32();
            epoch = r.U8();
            flags = r.U8();
            snapshot = null;
            byte[] baseline = null;
            if (baseTick >= 0 && !history.TryGet(baseTick, out baseline)) return false;
            byte kind = r.U8();
            if (kind == 0) { snapshot = SnapshotDelta.Decode(baseline, r); return true; }
            if (kind != 0xFF) throw new FormatException("unknown snapshot body");
            int n = (int)r.VarU();
            if (n > 64) throw new FormatException("too many snapshot sections");
            var bas = baseline != null && SnapshotSections.IsSectioned(baseline) ? SnapshotSections.Ranges(baseline) : null;
            if (!Pooled)
            {
                var cur = new byte[n][];
                for (int i = 0; i < n; i++)
                {
                    bool hasBase = bas != null && i < bas.Length;
                    cur[i] = SnapshotDelta.Decode(hasBase ? baseline : null, hasBase ? bas[i].offset : 0, hasBase ? bas[i].count : 0, r);
                }
                snapshot = SnapshotSections.Join(cur);
                return true;
            }
            // PERF round 3: the sections are decoded straight into one joined buffer — the one the history is about to
            // evict for this tick when there is one (before: each section a new array, then a new joined copy, ~2 × 250 KB
            // per Grandstaircase_hub snapshot on a guest). Same bytes as Join(sections); the buffer may be longer than them.
            int start = r.Position;
            var lens = _lens ??= new int[64];
            int header = 4 + VarLen((uint)n), total = 0;
            for (int i = 0; i < n; i++) { lens[i] = SnapshotDelta.Skip(r); header += VarLen((uint)lens[i]); total += lens[i]; }
            int end = r.Position;
            var buf = history.TakeOlderSlot(tick);
            if (buf == null || ReferenceEquals(buf, baseline) || buf.Length < header + total) buf = new byte[header + total + (header + total) / 8 + 64];
            int p = 0;
            int magic = 0x53535048;
            buf[p++] = (byte)magic; buf[p++] = (byte)(magic >> 8); buf[p++] = (byte)(magic >> 16); buf[p++] = (byte)(magic >> 24);
            p = PutVar(buf, p, (uint)n);
            for (int i = 0; i < n; i++) p = PutVar(buf, p, (uint)lens[i]);
            r.Seek(start);
            for (int i = 0; i < n; i++)
            {
                bool hasBase = bas != null && i < bas.Length;
                p += SnapshotDelta.DecodeInto(hasBase ? baseline : null, hasBase ? bas[i].offset : 0, hasBase ? bas[i].count : 0, r, buf, p);
            }
            if (r.Position != end) throw new FormatException("snapshot sections decoded inconsistently");
            snapshot = buf;
            return true;
        }

        /// <summary>
        /// PERF round 3: sectioned snapshots are decoded into reused buffers (<see cref="SnapshotHistory.TakeOlderSlot"/>),
        /// which can be longer than the snapshot — readers go by the section header (<see cref="SnapshotSections.Ranges"/>).
        /// Off: a new exactly sized array per snapshot (as before).
        /// </summary>
        public static bool Pooled = true;

        [ThreadStatic] static int[] _lens;

        static int VarLen(uint v) { int n = 1; while (v >= 0x80) { v >>= 7; n++; } return n; }

        static int PutVar(byte[] b, int p, uint v)
        {
            while (v >= 0x80) { b[p++] = (byte)(v | 0x80); v >>= 7; }
            b[p++] = (byte)v;
            return p;
        }
    }

    /// <summary>
    /// A snapshot made of independent sections (actor states, presentation state, HUD canvases…):
    /// [i32 magic "HPSS"][VarU n][VarU length]×n then the sections' bytes.
    /// </summary>
    public static class SnapshotSections
    {
        const int Magic = 0x53535048; // "HPSS" little-endian

        public static bool IsSectioned(byte[] blob) =>
            blob != null && blob.Length >= 5 && (blob[0] | blob[1] << 8 | blob[2] << 16 | blob[3] << 24) == Magic;

        public static byte[] Join(IReadOnlyList<byte[]> sections)
        {
            int total = 0;
            foreach (var s in sections) total += s?.Length ?? 0;
            var w = new ByteWriter(total + 8 + sections.Count * 3);
            w.I32(Magic);
            w.VarU((uint)sections.Count);
            foreach (var s in sections) w.VarU((uint)(s?.Length ?? 0));
            foreach (var s in sections) if (s != null && s.Length > 0) w.Bytes(s, 0, s.Length);
            return w.ToArray();
        }

        /// <summary>
        /// <see cref="Join(IReadOnlyList{byte[]})"/> of a first section given as <paramref name="first"/>[0, +<paramref name="firstLength"/>)
        /// (a writer's buffer) followed by <paramref name="rest"/>: the same bytes without copying the first section out first.
        /// </summary>
        public static byte[] Join(byte[] first, int firstLength, IReadOnlyList<byte[]> rest)
        {
            int total = firstLength;
            foreach (var s in rest) total += s?.Length ?? 0;
            var w = new ByteWriter(total + 8 + (rest.Count + 1) * 3);
            w.I32(Magic);
            w.VarU((uint)(rest.Count + 1));
            w.VarU((uint)firstLength);
            foreach (var s in rest) w.VarU((uint)(s?.Length ?? 0));
            if (firstLength > 0) w.Bytes(first, 0, firstLength);
            foreach (var s in rest) if (s != null && s.Length > 0) w.Bytes(s, 0, s.Length);
            return w.ToArray();
        }

        /// <summary>
        /// PERF round 2: <see cref="Join(byte[], int, IReadOnlyList{byte[]})"/> into a reused buffer (grown with headroom
        /// when too small; the bytes past the returned length are left over from earlier use). A host made a new ~250 KB
        /// Grandstaircase_hub snapshot per frame (~15 MB/s of garbage); now the snapshot history's evicted buffers are
        /// refilled. Readers of such a buffer go by the section header (<see cref="Ranges"/>), never by its Length.
        /// </summary>
        public static int JoinInto(ref byte[] buffer, byte[] first, int firstLength, IReadOnlyList<byte[]> rest)
        {
            int n = rest.Count + 1;
            int header = 4 + VarLen((uint)n) + VarLen((uint)firstLength);
            int total = firstLength;
            foreach (var s in rest) { int l = s?.Length ?? 0; total += l; header += VarLen((uint)l); }
            int size = header + total;
            if (buffer == null || buffer.Length < size) buffer = new byte[size + size / 8 + 64];
            var b = buffer;
            int p = 0;
            int magic = Magic;
            b[p++] = (byte)magic; b[p++] = (byte)(magic >> 8); b[p++] = (byte)(magic >> 16); b[p++] = (byte)(magic >> 24);
            p = PutVar(b, p, (uint)n);
            p = PutVar(b, p, (uint)firstLength);
            foreach (var s in rest) p = PutVar(b, p, (uint)(s?.Length ?? 0));
            if (firstLength > 0) { Buffer.BlockCopy(first, 0, b, p, firstLength); p += firstLength; }
            foreach (var s in rest) if (s != null && s.Length > 0) { Buffer.BlockCopy(s, 0, b, p, s.Length); p += s.Length; }
            return p;
        }

        static int VarLen(uint v) { int n = 1; while (v >= 0x80) { v >>= 7; n++; } return n; }

        static int PutVar(byte[] b, int p, uint v)
        {
            while (v >= 0x80) { b[p++] = (byte)(v | 0x80); v >>= 7; }
            b[p++] = (byte)v;
            return p;
        }

        /// <summary>Where each section lies inside <paramref name="blob"/> (no copies; PERF, backlog1).</summary>
        public static (int offset, int count)[] Ranges(byte[] blob)
        {
            if (!IsSectioned(blob)) throw new FormatException("not a sectioned snapshot");
            var r = new ByteReader(blob);
            r.I32();
            int n = (int)r.VarU();
            if (n > 64) throw new FormatException("too many snapshot sections");
            var res = new (int, int)[n];
            for (int i = 0; i < n; i++) res[i].Item2 = (int)r.VarU();
            int pos = r.Position;
            for (int i = 0; i < n; i++)
            {
                if (res[i].Item2 < 0 || pos + res[i].Item2 > blob.Length) throw new FormatException("payload truncated");
                res[i].Item1 = pos;
                pos += res[i].Item2;
            }
            return res;
        }

        /// <summary>
        /// PERF round 3: <see cref="Split"/> that copies only sections <paramref name="first"/>.. (the entries before it are
        /// null; a guest reads the large actor section in place, <see cref="Ranges"/>).
        /// </summary>
        public static byte[][] SplitFrom(byte[] blob, int first, (int offset, int count)[] ranges)
        {
            var res = new byte[ranges.Length][];
            for (int i = first; i < ranges.Length; i++)
            {
                var a = new byte[ranges[i].count];
                Buffer.BlockCopy(blob, ranges[i].offset, a, 0, a.Length);
                res[i] = a;
            }
            return res;
        }

        public static byte[][] Split(byte[] blob)
        {
            if (!IsSectioned(blob)) throw new FormatException("not a sectioned snapshot");
            var r = new ByteReader(blob);
            r.I32();
            int n = (int)r.VarU();
            if (n > 64) throw new FormatException("too many snapshot sections");
            var len = new int[n];
            for (int i = 0; i < n; i++) len[i] = (int)r.VarU();
            var res = new byte[n][];
            for (int i = 0; i < n; i++) res[i] = r.Bytes(len[i]);
            return res;
        }
    }

    /// <summary>
    /// Host → client: the level a client must show and the presentation epoch ([u8 epoch][str map][i32 first net tick]).
    /// Sent on connect and after every level change or load; snapshots and events of another epoch are ignored.
    /// </summary>
    public struct LevelMessage
    {
        public byte Epoch;
        public string Map;
        public int FirstTick;
        public bool CheckpointReload;

        public void Write(ByteWriter w) { w.U8(Epoch); w.Str(Map); w.I32(FirstTick); w.Bool(CheckpointReload); }
        public static LevelMessage Read(ByteReader r) => new LevelMessage { Epoch = r.U8(), Map = r.Str(), FirstTick = r.I32(), CheckpointReload = r.Bool() };
    }

    /// <summary>One machine in the lobby (the host or a client) with the local players it brings.</summary>
    public struct LobbyMember
    {
        /// <summary>NGO client id; the host's own entry uses <see cref="HostId"/>.</summary>
        public ulong ClientId;
        public const ulong HostId = ulong.MaxValue;
        public string Name;
        /// <summary>Local players of that machine (1–3; all machines together ≤ 3).</summary>
        public int Seats;
        public bool Ready;
        public bool IsHost => ClientId == HostId;
    }

    public enum LobbyGame : byte { HP1 = 1, HP2 = 2, HP3 = 3 }

    /// <summary>Host → clients: the whole lobby. **Not the original** (the original has no network play).</summary>
    public sealed class LobbyStateMessage
    {
        public bool InGame;
        public LobbyGame Game = LobbyGame.HP1;
        public string Map = "";
        public LobbyMember[] Members = Array.Empty<LobbyMember>();
        /// <summary>A notice for everyone ("Ron's machine left"), "" = none.</summary>
        public string Notice = "";
        /// <summary>The host is in the HP1 book menu choosing new game / load (clients wait; docs/specs/front-end.md).</summary>
        public bool HostInBook;
        /// <summary>Experimental, not the original (H2.11, owner feedback 2026-11-19): the HP2 lobby is in PvP duel mode and
        /// <see cref="Map"/> is the arena (otherwise story co-op).</summary>
        public bool Pvp;

        public void Write(ByteWriter w)
        {
            w.Bool(InGame); w.U8((byte)Game); w.Str(Map); w.Str(Notice);
            w.U8((byte)Members.Length);
            foreach (var m in Members) { w.I32((int)(m.ClientId & 0xffffffff)); w.I32((int)(m.ClientId >> 32)); w.Str(m.Name); w.U8((byte)m.Seats); w.Bool(m.Ready); }
            w.Bool(HostInBook);
            w.Bool(Pvp);
        }

        public static LobbyStateMessage Read(ByteReader r)
        {
            var m = new LobbyStateMessage { InGame = r.Bool(), Game = (LobbyGame)r.U8(), Map = r.Str(), Notice = r.Str() };
            if (m.Game != LobbyGame.HP1 && m.Game != LobbyGame.HP2 && m.Game != LobbyGame.HP3) throw new FormatException("unknown lobby game");
            int n = r.U8();
            m.Members = new LobbyMember[n];
            for (int i = 0; i < n; i++)
            {
                ulong lo = (uint)r.I32(), hi = (uint)r.I32();
                m.Members[i] = new LobbyMember { ClientId = lo | hi << 32, Name = r.Str(), Seats = r.U8(), Ready = r.Bool() };
            }
            m.HostInBook = r.Bool();
            m.Pvp = r.Bool();
            return m;
        }
    }

    /// <summary>Client → host: its lobby entry.</summary>
    public struct LobbySetMessage
    {
        public string Name;
        public int Seats;
        public bool Ready;
        public void Write(ByteWriter w) { w.Str(Name); w.U8((byte)Seats); w.Bool(Ready); }
        public static LobbySetMessage Read(ByteReader r) => new LobbySetMessage { Name = r.Str(), Seats = r.U8(), Ready = r.Bool() };
    }

    /// <summary>
    /// A typed join address: "192.168.0.10", "192.168.0.10:7777", "[fe80::1]:7777", "pc-name" (resolved, IPv4 first),
    /// surrounding whitespace ignored. Unity Transport only takes literal IP addresses and fails to start on anything
    /// else — one cause of the "scene without a player, offline" join failure (docs/specs/net-lobby.md §1).
    /// </summary>
    public static class NetAddress
    {
        public static bool TryParse(string text, ushort defaultPort, out string ip, out ushort port, out string error)
        {
            ip = null; port = defaultPort; error = null;
            string t = (text ?? "").Trim();
            if (t.Length == 0) { error = "Enter the host's address (for example 192.168.0.10)."; return false; }
            string host = t;
            if (t.StartsWith("[", StringComparison.Ordinal))
            {
                int e = t.IndexOf(']');
                if (e < 0) { error = $"'{t}' is not a valid address."; return false; }
                host = t.Substring(1, e - 1);
                string rest = t.Substring(e + 1);
                if (rest.StartsWith(":", StringComparison.Ordinal) && (!ushort.TryParse(rest.Substring(1), out port) || port == 0)) { error = $"'{rest.Substring(1)}' is not a valid port (1–65535)."; return false; }
            }
            else
            {
                int c = t.LastIndexOf(':');
                if (c > 0 && t.IndexOf(':') == c) // exactly one colon: host:port (several = a bare IPv6 address)
                {
                    host = t.Substring(0, c).Trim();
                    if (!ushort.TryParse(t.Substring(c + 1).Trim(), out port) || port == 0) { error = $"'{t.Substring(c + 1)}' is not a valid port (1–65535)."; return false; }
                }
            }
            if (System.Net.IPAddress.TryParse(host, out var literal)) { ip = literal.ToString(); return true; }
            foreach (char ch in host)
                if (!(char.IsLetterOrDigit(ch) || ch == '-' || ch == '.' || ch == '_')) { error = $"'{host}' is not a valid address."; return false; }
            try
            {
                var found = System.Net.Dns.GetHostAddresses(host);
                System.Net.IPAddress pick = null;
                foreach (var a in found) if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) { pick = a; break; }
                if (pick == null && found.Length > 0) pick = found[0];
                if (pick == null) { error = $"The name '{host}' has no address."; return false; }
                ip = pick.ToString();
                return true;
            }
            catch (Exception)
            {
                error = $"The name '{host}' could not be found. Use the host's IP address as shown on its lobby screen.";
                return false;
            }
        }

        /// <summary>This machine's IPv4 addresses on active network adapters (what a host shows to its guests).</summary>
        public static List<string> LocalAddresses()
        {
            var res = new List<string>();
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        var a = ua.Address;
                        if (a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        string s = a.ToString();
                        if (s.StartsWith("169.254.", StringComparison.Ordinal) || res.Contains(s)) continue;
                        res.Add(s);
                    }
                }
            }
            catch (Exception) { }
            return res;
        }
    }

    /// <summary>
    /// Client → host: per player slot, the HUD canvas width (the canvas is 480 high, HudPresenter) and whether that
    /// machine shows subtitles ([u8 n] n × ([u8 slot][u16 size x][u8 flags: 1 = subtitles])).
    /// </summary>
    public struct ViewMessage
    {
        public struct View { public int Slot; public int SizeX; public bool Subtitles; public bool ModernSubtitles; }
        public View[] Views;

        public void Write(ByteWriter w)
        {
            w.U8((byte)(Views?.Length ?? 0));
            if (Views != null) foreach (var v in Views) { w.U8((byte)v.Slot); w.U16((ushort)Math.Max(1, Math.Min(65535, v.SizeX))); w.U8((byte)((v.Subtitles ? 1 : 0) | (v.ModernSubtitles ? 2 : 0))); }
        }

        public static ViewMessage Read(ByteReader r)
        {
            int n = r.U8();
            var m = new ViewMessage { Views = new View[n] };
            for (int i = 0; i < n; i++)
            {
                int slot = r.U8(), width = r.U16();
                byte flags = r.U8();
                m.Views[i] = new View { Slot = slot, SizeX = width, Subtitles = (flags & 1) != 0, ModernSubtitles = (flags & 2) != 0 };
            }
            return m;
        }
    }

    /// <summary>
    /// Host → client, reliable-sequenced: the presentation events of one network tick ([i32 tick][u8 epoch][VarU n]
    /// n × event). Every <see cref="SimEvent"/> field presentation reads is carried; strings are inline (events are few).
    /// The client plays them when its interpolated render clock reaches the tick (sound in step with the picture).
    /// </summary>
    public static class EventsMessage
    {
        /// <summary>A HUD's interface sound (baseHud countdown ticks) for one player's view: Slot = player slot, Data = sound.</summary>
        public const string HudSound = "HudSound";

        /// <summary>Event types client presentation consumes (SimAudio) plus <see cref="HudSound"/>.</summary>
        public static bool Forwarded(string type) => type == "PlaySound" || type == "StopSound" || type == "PlayMusic"
            || type == "StreamMusic" || type == "StopStreamMusic" || type == HudSound;

        public static void Write(ByteWriter w, int tick, byte epoch, IReadOnlyList<SimEvent> events)
        {
            w.I32(tick);
            w.U8(epoch);
            w.VarU((uint)events.Count);
            bool hasSoundFlags = false;
            foreach (var e in events)
            {
                w.I32(e.Tick); w.I32(e.ActorId); w.Str(e.Type); w.Str(e.Data);
                w.F32(e.Volume); w.F32(e.Pitch); w.F32(e.Radius);
                w.I32(e.Slot); w.Bool(e.NoOverride);
                w.F32(e.X); w.F32(e.Y); w.F32(e.Z);
                w.F32(e.Duration); w.I32(e.SoundId); w.I32(e.SourcePlayer);
                w.F32(e.A); w.F32(e.B); w.F32(e.C);
                hasSoundFlags |= e.Flags != 0;
            }
            if (hasSoundFlags)
                foreach (var e in events) w.I32(e.Flags);
        }

        public static int Read(ByteReader r, out byte epoch, List<SimEvent> into)
        {
            int tick = r.I32();
            epoch = r.U8();
            int n = (int)r.VarU();
            if (n < 0 || n > 4096) throw new FormatException("too many events");
            int offset = into.Count;
            for (int i = 0; i < n; i++)
            {
                into.Add(new SimEvent
                {
                    Tick = r.I32(), ActorId = r.I32(), Type = r.Str(), Data = r.Str(),
                    Volume = r.F32(), Pitch = r.F32(), Radius = r.F32(),
                    Slot = r.I32(), NoOverride = r.Bool(),
                    X = r.F32(), Y = r.F32(), Z = r.F32(),
                    Duration = r.F32(), SoundId = r.I32(), SourcePlayer = r.I32(),
                    A = r.F32(), B = r.F32(), C = r.F32(),
                });
            }
            if (r.Remaining > 0)
            {
                if (r.Remaining != n * sizeof(int)) throw new FormatException("invalid event flags length");
                for (int i = offset; i < into.Count; i++)
                {
                    var e = into[i];
                    e.Flags = r.I32();
                    into[i] = e;
                }
            }
            return tick;
        }
    }

    /// <summary>Host → client: which slots the client's local players own ([u8 n] n × [u8 local index][u8 slot]), or a refusal.</summary>
    public struct AssignMessage
    {
        public bool Refused;
        public string Reason;
        public (int localIndex, int slot)[] Slots;

        public void Write(ByteWriter w)
        {
            w.Bool(Refused);
            w.Str(Reason);
            w.U8((byte)(Slots?.Length ?? 0));
            if (Slots != null) foreach (var (li, s) in Slots) { w.U8((byte)li); w.U8((byte)s); }
        }

        public static AssignMessage Read(ByteReader r)
        {
            var m = new AssignMessage { Refused = r.Bool(), Reason = r.Str() };
            int n = r.U8();
            m.Slots = new (int, int)[n];
            for (int i = 0; i < n; i++) m.Slots[i] = (r.U8(), r.U8());
            return m;
        }
    }

    /// <summary>Ring of recent snapshots by tick (host: delta baselines per client; client: decode baselines).</summary>
    public sealed class SnapshotHistory
    {
        readonly int[] _ticks;
        readonly byte[][] _data;

        public SnapshotHistory(int capacity = 64)
        {
            _ticks = new int[capacity];
            _data = new byte[capacity][];
            for (int i = 0; i < capacity; i++) _ticks[i] = -1;
        }

        public int Newest { get; private set; } = -1;

        public void Put(int tick, byte[] data)
        {
            int i = (int)((uint)tick % (uint)_ticks.Length);
            _ticks[i] = tick;
            _data[i] = data;
            if (tick > Newest) Newest = tick;
        }

        /// <summary>
        /// PERF round 2: removes and returns the buffer that a <see cref="Put"/> of <paramref name="tick"/> would replace (the
        /// oldest one in its slot; null when none), so the caller can refill it instead of allocating a new snapshot.
        /// </summary>
        public byte[] TakeSlot(int tick)
        {
            int i = (int)((uint)tick % (uint)_ticks.Length);
            var d = _data[i];
            _ticks[i] = -1;
            _data[i] = null;
            return d;
        }

        /// <summary>
        /// PERF round 3 (client): <see cref="TakeSlot"/> only when the slot holds an older tick than <paramref name="tick"/>
        /// (a late or duplicate snapshot never takes a newer baseline's buffer).
        /// </summary>
        public byte[] TakeOlderSlot(int tick)
        {
            int i = (int)((uint)tick % (uint)_ticks.Length);
            if (_data[i] == null || _ticks[i] >= tick) return null;
            return TakeSlot(tick);
        }

        public bool TryGet(int tick, out byte[] data)
        {
            data = null;
            if (tick < 0) return false;
            int i = (int)((uint)tick % (uint)_ticks.Length);
            if (_ticks[i] != tick) return false;
            data = _data[i];
            return true;
        }

        public void Clear()
        {
            for (int i = 0; i < _ticks.Length; i++) { _ticks[i] = -1; _data[i] = null; }
            Newest = -1;
        }
    }

    /// <summary>
    /// Who owns each player slot (host side). Owner −1 = free; otherwise a connection id (the host's own local
    /// players use <see cref="LocalOwner"/>) plus the owner's local player index.
    /// </summary>
    public sealed class SlotTable
    {
        public const ulong LocalOwner = ulong.MaxValue;
        readonly ulong?[] _owner;
        readonly int[] _localIndex;

        public SlotTable(int slots)
        {
            _owner = new ulong?[slots];
            _localIndex = new int[slots];
        }

        public int Capacity => _owner.Length;
        public int Free { get { int n = 0; foreach (var o in _owner) if (o == null) n++; return n; } }
        public bool IsFree(int slot) => _owner[slot] == null;
        public ulong? Owner(int slot) => _owner[slot];
        public int LocalIndex(int slot) => _localIndex[slot];

        /// <summary>Lowest free slot for (owner, local index), or −1 when full.</summary>
        public int Allocate(ulong owner, int localIndex)
        {
            for (int s = 0; s < _owner.Length; s++)
                if (_owner[s] == null) { _owner[s] = owner; _localIndex[s] = localIndex; return s; }
            return -1;
        }

        public void Release(int slot) { _owner[slot] = null; _localIndex[slot] = 0; }

        public List<int> SlotsOf(ulong owner)
        {
            var l = new List<int>();
            for (int s = 0; s < _owner.Length; s++) if (_owner[s] == owner) l.Add(s);
            return l;
        }

        public int SlotOf(ulong owner, int localIndex)
        {
            for (int s = 0; s < _owner.Length; s++) if (_owner[s] == owner && _localIndex[s] == localIndex) return s;
            return -1;
        }
    }
}
