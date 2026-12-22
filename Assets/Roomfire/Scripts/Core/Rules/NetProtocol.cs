using System;
using System.Text;

namespace Roomfire.Core
{
    /// <summary>Message ids of the LAN protocol (spec §5). One byte at the start of every payload.</summary>
    public enum NetMsg : byte
    {
        Hello = 1,      // client -> host
        Welcome = 2,    // host -> client
        Reject = 3,     // host -> client
        Pose = 4,       // client -> host (own), host -> clients (relay, several per message)
        Shot = 5,       // client -> host
        Snapshot = 6,   // host -> clients, match state
        Kill = 7,       // host -> clients
        Ping = 8,       // client -> host
        Pong = 9,       // host -> client
        Setup = 10,     // host -> clients: mode, bases, floor, start time on the host clock
        Reload = 11,    // client -> host
        Damage = 12,    // host -> victim and shooter: hit marker / damage direction
        Left = 13,      // host -> clients: a player left the room
        Origin = 14,    // host -> clients: where the origin marker sits in shared space right now
        Interact = 15,  // client -> host: interact button held (S&D plant / defuse)
        Objective = 16, // host -> all: objective state (zones, flags, tags, bomb), 10 Hz
        Loadout = 17,   // client -> host: chosen weapon for the next match / next life
        UseStreak = 18, // client -> host: activate an earned killstreak
        Streak = 19,    // host -> all: a killstreak went off (player, kind, shared position, seconds)
        Blocked = 20,   // host -> shooter: the shot reached a spawn-protected player (victim id)
    }

    /// <summary>What a player's phone offers or agreed to, sent when joining.</summary>
    [System.Flags]
    public enum PlayerFlags : byte
    {
        None = 0,
        /// <summary>The phone can confirm hits with on-device body detection.</summary>
        BodyCheck = 1,
    }

    public enum RejectReason : byte
    {
        None = 0,
        WrongCode = 1,
        WrongVersion = 2,
        Full = 3,
        MatchRunning = 4,
    }

    /// <summary>
    /// Allocation-free little-endian writer over a caller-owned buffer. Overflow throws, so a
    /// message that does not fit is a bug, never silent truncation.
    /// </summary>
    public struct ByteWriter
    {
        private readonly byte[] _buf;
        public int Length { get; private set; }

        public ByteWriter(byte[] buffer) { _buf = buffer; Length = 0; }

        public byte[] Buffer => _buf;

        private void Need(int n)
        {
            if (Length + n > _buf.Length) throw new InvalidOperationException("ByteWriter overflow");
        }

        public void U8(byte v) { Need(1); _buf[Length++] = v; }
        public void Bool(bool v) => U8(v ? (byte)1 : (byte)0);
        public void U16(ushort v) { Need(2); _buf[Length++] = (byte)v; _buf[Length++] = (byte)(v >> 8); }
        public void I16(short v) => U16((ushort)v);
        public void U32(uint v)
        {
            Need(4);
            _buf[Length++] = (byte)v; _buf[Length++] = (byte)(v >> 8);
            _buf[Length++] = (byte)(v >> 16); _buf[Length++] = (byte)(v >> 24);
        }
        public void I32(int v) => U32((uint)v);
        public void F32(float v) => U32((uint)BitConverter.SingleToInt32Bits(v));
        public void F64(double v) { long l = BitConverter.DoubleToInt64Bits(v); U32((uint)l); U32((uint)(l >> 32)); }

        /// <summary>Position in mm, rotation smallest-three: 10 bytes.</summary>
        public void Pose(V3 p, float qx, float qy, float qz, float qw)
        {
            I16(NetCodec.PackPosition(p.X)); I16(NetCodec.PackPosition(p.Y)); I16(NetCodec.PackPosition(p.Z));
            U32(NetCodec.PackRotation(qx, qy, qz, qw));
        }

        public void Vec(V3 p)
        {
            I16(NetCodec.PackPosition(p.X)); I16(NetCodec.PackPosition(p.Y)); I16(NetCodec.PackPosition(p.Z));
        }

        /// <summary>Short UTF-8 string, length-prefixed, at most <paramref name="maxBytes"/> bytes (cut on a char boundary).</summary>
        public void Str(string s, int maxBytes = 48)
        {
            s ??= "";
            int n = 0, chars = 0;
            while (chars < s.Length)
            {
                int step = char.IsHighSurrogate(s[chars]) && chars + 1 < s.Length ? 2 : 1;
                int b = Encoding.UTF8.GetByteCount(s.ToCharArray(chars, step));
                if (n + b > maxBytes) break;
                n += b; chars += step;
            }
            U8((byte)n);
            Need(n);
            Length += Encoding.UTF8.GetBytes(s, 0, chars, _buf, Length);
        }
    }

    /// <summary>Reader matching <see cref="ByteWriter"/>. Reading past the end throws.</summary>
    public struct ByteReader
    {
        private readonly byte[] _buf;
        private readonly int _end;
        public int Position { get; private set; }

        public ByteReader(byte[] buffer, int length) { _buf = buffer; _end = length; Position = 0; }

        public int Remaining => _end - Position;

        private void Need(int n)
        {
            if (Position + n > _end) throw new FormatException("ByteReader underflow");
        }

        public byte U8() { Need(1); return _buf[Position++]; }
        public bool Bool() => U8() != 0;
        public ushort U16() { Need(2); ushort v = (ushort)(_buf[Position] | (_buf[Position + 1] << 8)); Position += 2; return v; }
        public short I16() => (short)U16();
        public uint U32()
        {
            Need(4);
            uint v = (uint)(_buf[Position] | (_buf[Position + 1] << 8) | (_buf[Position + 2] << 16) | (_buf[Position + 3] << 24));
            Position += 4; return v;
        }
        public int I32() => (int)U32();
        public float F32() => BitConverter.Int32BitsToSingle((int)U32());
        public double F64() { ulong lo = U32(), hi = U32(); return BitConverter.Int64BitsToDouble((long)(lo | (hi << 32))); }

        public void Pose(out V3 p, out float qx, out float qy, out float qz, out float qw)
        {
            p = Vec();
            NetCodec.UnpackRotation(U32(), out qx, out qy, out qz, out qw);
        }

        public V3 Vec() => new V3(NetCodec.UnpackPosition(I16()), NetCodec.UnpackPosition(I16()), NetCodec.UnpackPosition(I16()));

        public string Str()
        {
            int n = U8();
            Need(n);
            var s = Encoding.UTF8.GetString(_buf, Position, n);
            Position += n;
            return s;
        }
    }

    /// <summary>
    /// The join link in the host's QR code (spec §5.1):
    /// <c>roomfire://join?ip=192.168.1.20&amp;port=7777&amp;code=K7Q2MX&amp;v=1</c>.
    /// </summary>
    public struct JoinInfo
    {
        /// <summary>2: snapshots carry each player's shots fired and hit. 3: the setup carries the start time.</summary>
        public const int ProtocolVersion = 3;
        public const string Scheme = "roomfire://join";
        /// <summary>Join code alphabet: no 0/O/1/I/L so it can be read aloud and typed.</summary>
        public const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        public const int CodeLength = 6;

        public string Ip;
        public ushort Port;
        public string Code;
        public int Version;

        public override string ToString() => $"{Scheme}?ip={Ip}&port={Port}&code={Code}&v={Version}";

        public static string NewCode(Random rng)
        {
            var c = new char[CodeLength];
            for (int i = 0; i < c.Length; i++) c[i] = CodeAlphabet[rng.Next(CodeAlphabet.Length)];
            return new string(c);
        }

        public static bool IsValidCode(string code)
        {
            if (code == null || code.Length != CodeLength) return false;
            foreach (var ch in code) if (CodeAlphabet.IndexOf(ch) < 0) return false;
            return true;
        }

        /// <summary>Parses a scanned link. Rejects anything that is not a well-formed private-LAN ROOMFIRE link.</summary>
        public static bool TryParse(string text, out JoinInfo info)
        {
            info = default;
            if (string.IsNullOrEmpty(text) || text.Length > 200) return false;
            text = text.Trim();
            if (!text.StartsWith(Scheme + "?", StringComparison.Ordinal)) return false;
            string ip = null, code = null; int port = -1, v = -1;
            foreach (var pair in text.Substring(Scheme.Length + 1).Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) return false;
                string k = pair.Substring(0, eq), val = pair.Substring(eq + 1);
                switch (k)
                {
                    case "ip": ip = val; break;
                    case "port": if (!int.TryParse(val, out port)) return false; break;
                    case "code": code = val; break;
                    case "v": if (!int.TryParse(val, out v)) return false; break;
                }
            }
            if (ip == null || code == null || port < 1024 || port > 65535 || v < 1) return false;
            if (!IsPrivateIPv4(ip) || !IsValidCode(code)) return false;
            info = new JoinInfo { Ip = ip, Port = (ushort)port, Code = code, Version = v };
            return true;
        }

        /// <summary>Only same-network addresses: a QR code must never point a phone at the internet.</summary>
        public static bool IsPrivateIPv4(string ip)
        {
            var parts = ip.Split('.');
            if (parts.Length != 4) return false;
            var b = new int[4];
            for (int i = 0; i < 4; i++)
                if (!int.TryParse(parts[i], out b[i]) || b[i] < 0 || b[i] > 255 || parts[i].Length > 3) return false;
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254); // link-local, some hotspots
        }
    }

    /// <summary>
    /// Client-side estimate of the host clock from ping/pong round trips (NTP-style, keeping the
    /// sample with the smallest round trip in a short window). Shot timestamps and pose times are
    /// sent in host time so lag compensation rewinds to what the shooter actually saw.
    /// </summary>
    public sealed class ClockSync
    {
        private const int Window = 8;

        /// <summary>Seconds two samples may differ beyond what their round trips explain.</summary>
        private const double Slack = 0.02;

        private readonly double[] _offset = new double[Window];
        private readonly double[] _rtt = new double[Window];
        private int _count, _head;

        public double Offset { get; private set; }
        public double RoundTrip { get; private set; } = double.PositiveInfinity;
        public bool Synced => _count > 0;

        /// <summary>Feed one pong: local send time, host time when it answered, local receive time.</summary>
        public void AddSample(double localSend, double hostTime, double localReceive)
        {
            double rtt = Math.Max(0, localReceive - localSend);
            double offset = hostTime + rtt * 0.5 - localReceive;
            // A sample is right to within half its round trip. One that disagrees by more means a clock moved
            // (a phone slept in a pocket, or this is another host): what came before says nothing about now.
            if (_count > 0 && Math.Abs(offset - Offset) > (rtt + RoundTrip) * 0.5 + Slack) _count = _head = 0;
            _offset[_head] = offset;
            _rtt[_head] = rtt;
            _head = (_head + 1) % Window;
            if (_count < Window) _count++;
            int best = 0;
            for (int i = 1; i < _count; i++) if (_rtt[i] < _rtt[best]) best = i;
            Offset = _offset[best];
            RoundTrip = _rtt[best];
        }

        public double HostTime(double localNow) => localNow + Offset;
    }
}
