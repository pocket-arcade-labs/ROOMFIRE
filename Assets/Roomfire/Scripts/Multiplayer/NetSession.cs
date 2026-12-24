using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Roomfire.Core;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>Called for every received protocol message. <paramref name="r"/> is positioned after the id byte.</summary>
    public delegate void NetMessageHandler(int fromPlayer, NetMsg msg, ref ByteReader r);

    /// <summary>
    /// Why a phone is not, or no longer, in the room. The host sends these words with the goodbye, always in
    /// capitals: that tells them from Netcode's own account of a connection.
    /// </summary>
    public static class RoomEnd
    {
        public const string HostLeft = "HOST LEFT", Lost = "CONNECTION LOST", WrongCode = "WRONG ROOM CODE", Full = "ROOM IS FULL",
            InMatch = "MATCH IN PROGRESS", OtherVersion = "UPDATE THE APP: VERSION MISMATCH", BadRequest = "BAD JOIN REQUEST",
            CameBack = "YOU CAME BACK ON ANOTHER CONNECTION";
    }

    /// <summary>
    /// LAN session for same-room play (spec §5): NGO over UnityTransport, host = server, up to 8
    /// players. All gameplay traffic is our own compact protocol (<see cref="NetProtocol"/>) sent as
    /// two NGO named messages, one reliable and one unreliable-sequenced; no NetworkObjects are
    /// spawned, so there are no prefab hashes to keep in sync between builds.
    /// Player ids are small ints: the host is 0, clients get 1..7 in join order.
    /// The host's own sends to itself are delivered locally, never through the transport.
    /// </summary>
    public sealed class NetSession : MonoBehaviour
    {
        public const int MaxPlayers = 8;
        public const ushort DefaultPort = 7777;
        /// <summary>The name of whoever has not typed one: several in a room can have it.</summary>
        public const string NoName = "PLAYER";
        private const string ReliableChannel = "rf.r";
        private const string UnreliableChannel = "rf.u";
        private const int MaxMessage = 1200; // stays under one MTU for the unreliable channel

        public event NetMessageHandler Received;
        public event Action<int, string> PlayerJoined;
        /// <summary>A player left the room: id and name (their entry is gone by then).</summary>
        public event Action<int, string> PlayerLeft;
        /// <summary>The session ended for this device (host closed, kicked, network lost, rejected). Arg: reason for the UI.</summary>
        public event Action<string> Ended;
        /// <summary>Client only: the host accepted us and assigned <see cref="LocalPlayerId"/>.</summary>
        public event Action Joined;

        public bool IsActive => _nm != null && _nm.IsListening;
        public bool IsHost { get; private set; }
        public int LocalPlayerId { get; private set; } = -1;
        public JoinInfo HostInfo { get; private set; }
        public ClockSync Clock { get; } = new ClockSync();

        /// <summary>Seconds on the host clock: the timebase for poses, shots and match rules.</summary>
        public double Now => IsHost ? LocalTime : Clock.HostTime(LocalTime);
        private static double LocalTime => Time.realtimeSinceStartupAsDouble;

        /// <summary>Client only: seconds since anything came from the host (its phone is asleep, or the Wi-Fi is gone).</summary>
        public double HostSilence => IsHost || _nm == null || !_nm.IsConnectedClient ? 0.0 : LocalTime - _heard;
        private double _heard;

        /// <summary>
        /// A player's name, or "PLAYER n" when none arrived. The fallbacks for valid ids are built
        /// once, so per-frame callers (the plates) never allocate.
        /// </summary>
        public string NameOf(int playerId)
        {
            if (_names.TryGetValue(playerId, out var n)) return n;
            return playerId >= 0 && playerId < MaxPlayers ? FallbackNames[playerId] : "PLAYER " + playerId;
        }

        private static readonly string[] FallbackNames = BuildFallbackNames();

        private static string[] BuildFallbackNames()
        {
            var names = new string[MaxPlayers];
            for (int i = 0; i < MaxPlayers; i++) names[i] = "PLAYER " + i;
            return names;
        }
        public bool BodyCheckOf(int playerId) => _flags.TryGetValue(playerId, out var f) && (f & PlayerFlags.BodyCheck) != 0;
        public IReadOnlyCollection<int> Players => _names.Keys;

        private NetworkManager _nm;
        private UnityTransport _transport;
        // Between a start that worked and the leave: Netcode reports a leave of our own as a disconnect too, a few frames later.
        private bool _open;
        private readonly byte[] _send = new byte[MaxMessage];
        private byte[] _recv = new byte[MaxMessage];
        // Host-to-itself messages are copied out of the send buffer first: a handler may Begin() a reply.
        private readonly byte[][] _loop = { new byte[MaxMessage], new byte[MaxMessage], new byte[MaxMessage], new byte[MaxMessage] };
        private int _loopDepth;
        private readonly List<ulong> _targets = new List<ulong>(MaxPlayers);
        private readonly Dictionary<ulong, int> _clientToPlayer = new Dictionary<ulong, int>();
        private readonly Dictionary<int, ulong> _playerToClient = new Dictionary<int, ulong>();
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();
        private readonly Dictionary<int, PlayerFlags> _flags = new Dictionary<int, PlayerFlags>();
        private readonly Dictionary<ulong, (string name, PlayerFlags flags)> _pendingHello = new Dictionary<ulong, (string, PlayerFlags)>();
        private readonly Dictionary<ulong, (string why, double until)> _turnedAway = new Dictionary<ulong, (string, double)>();
        private const double GoodbyeSeconds = 3;
        private string _localName;
        private double _nextPing;
        private int _pingsSent;

        private void OnDestroy()
        {
            Leave();
            if (_nm != null) Destroy(_nm.gameObject);
        }

        private void EnsureManager()
        {
            if (_nm != null) return;
            // At the root of the scene: Netcode does not start a manager that hangs under another object.
            var go = new GameObject("NetworkManager");
            _nm = go.AddComponent<NetworkManager>(); // before its transport: it goes first too, and says goodbye over it
            _transport = go.AddComponent<UnityTransport>();
            // Who joins asks until the host answers. If the answer is lost, Unity Transport 2.7.5 takes the host's next word for
            // it and then never says that it is connected: ten seconds of waiting, and "could not reach the room". That word
            // comes after 500 ms of silence, so the phone asks several times before, not once a second.
            _transport.ConnectTimeoutMS = 100;
            _transport.MaxConnectAttempts = 600;
            _nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = _transport,
                ConnectionApproval = true,
                EnableSceneManagement = false,
                ForceSamePrefabs = false,
                AutoSpawnPlayerPrefabClientSide = false,
                TickRate = 30,
            };
            _nm.ConnectionApprovalCallback = Approve;
            _nm.OnClientConnectedCallback += OnClientConnected;
            _nm.OnClientDisconnectCallback += OnClientDisconnected;
            _nm.OnTransportFailure += () => EndSession(RoomEnd.Lost);
        }

        // ------------------------------------------------------------------ start / stop

        /// <summary>Starts hosting on this device's Wi-Fi / hotspot address. Returns false if there is no LAN address.</summary>
        public bool Host(string playerName, PlayerFlags flags, ushort port = DefaultPort)
        {
            Leave();
            var ip = LocalLanAddress();
            if (ip == null) return false;
            UseNetworkOf(ip);
            EnsureManager();
            _transport.SetConnectionData(ip, port, "0.0.0.0");
            HostInfo = new JoinInfo
            {
                Ip = ip, Port = port, Version = JoinInfo.ProtocolVersion,
                Code = JoinInfo.NewCode(new System.Random(Environment.TickCount)),
            };
            IsHost = true;
            if (!_nm.StartHost()) { IsHost = false; return false; }
            AskForLocalNetwork(ip);
            _open = true;
            RegisterHandlers();
            LocalPlayerId = 0;
            AddPlayer(0, _nm.LocalClientId, playerName, flags);
            return true;
        }

        /// <summary>
        /// The host's phone may change its network while the room is open, to a friend's hotspot for one. The room listens
        /// on every address, so only the code has to follow: true when <see cref="HostInfo"/> now names another one.
        /// </summary>
        public bool FollowAddress()
        {
            if (!IsHost || !_open) return false;
            var ip = LocalLanAddress();
            if (ip == null || ip == HostInfo.Ip) return false;
            Debug.Log("[ROOMFIRE] The host's phone has another address now; the join code follows.");
            var info = HostInfo;
            info.Ip = ip;
            HostInfo = info;
            AskForLocalNetwork(ip);
            return true;
        }

        /// <summary>Connects to a host from its scanned QR link.</summary>
        public bool Connect(JoinInfo info, string playerName, PlayerFlags flags)
        {
            Leave();
            if (info.Version != JoinInfo.ProtocolVersion) return false;
            UseNetworkOf(info.Ip);
            EnsureManager();
            _localName = playerName;
            HostInfo = info;
            _transport.SetConnectionData(info.Ip, info.Port);
            var w = new ByteWriter(new byte[64]);
            w.U8((byte)JoinInfo.ProtocolVersion);
            w.Str(info.Code, 8);
            w.Str(playerName, 32);
            w.U8((byte)flags);
            var payload = new byte[w.Length];
            Buffer.BlockCopy(w.Buffer, 0, payload, 0, w.Length);
            _nm.NetworkConfig.ConnectionData = payload;
            IsHost = false;
            _pingsSent = 0;
            _nextPing = 0;
            if (!_nm.StartClient()) return false;
            _open = true;
            RegisterHandlers();
            return true;
        }

        public void Leave()
        {
            // A host says goodbye, so that the others can tell a room that was closed from a connection that broke.
            if (_open && IsHost && _nm != null && _nm.IsListening && !_nm.ShutdownInProgress)
                foreach (var kv in _playerToClient)
                    if (kv.Key != 0) _nm.DisconnectClient(kv.Value, RoomEnd.HostLeft);
            Close();
            _clientToPlayer.Clear(); _playerToClient.Clear(); _names.Clear(); _flags.Clear(); _pendingHello.Clear(); _turnedAway.Clear();
            LocalPlayerId = -1;
            IsHost = false;
            MatchLocked = false;
        }

        private void Close()
        {
            _open = false;
            UseNetworkOf(null);
            if (_nm == null || (!_nm.IsListening && !_nm.ShutdownInProgress)) return;
            UnregisterHandlers();
            _nm.Shutdown();
        }

        /// <summary>The connection is gone. Who was in the room stays known until <see cref="Leave"/>: the results on this phone name them.</summary>
        private void EndSession(string reason)
        {
            if (!_open) { Leave(); return; }
            Close();
            Ended?.Invoke(reason);
        }

        // ------------------------------------------------------------------ host: approval and roster

        /// <summary>
        /// Netcode closes a connection in the moment it sends the reason, which on a poor Wi-Fi is then lost or late, and the
        /// friend reads that the room cannot be reached. So whoever is turned away is let in as far as to hear why
        /// (<see cref="NetMsg.Reject"/>), and goes by themselves. Another version may not know that word and is told the old way.
        /// </summary>
        private void Approve(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse res)
        {
            res.CreatePlayerObject = false;
            res.Approved = req.ClientNetworkId == NetworkManager.ServerClientId; // the host's own
            if (res.Approved) return;
            if (req.Payload == null || req.Payload.Length == 0) { res.Reason = RoomEnd.BadRequest; return; }
            try
            {
                var r = new ByteReader(req.Payload, req.Payload.Length);
                int version = r.U8();
                string code = r.Str();
                string name = Sanitize(r.Str());
                var flags = (PlayerFlags)r.U8();
                if (version != JoinInfo.ProtocolVersion) { res.Reason = RoomEnd.OtherVersion; return; }
                string why = code != HostInfo.Code ? RoomEnd.WrongCode
                    : _names.Count + _pendingHello.Count >= MaxPlayers ? RoomEnd.Full
                    : MatchLocked ? RoomEnd.InMatch : null;
                if (why == null) _pendingHello[req.ClientNetworkId] = (name, flags);
                else _turnedAway[req.ClientNetworkId] = (why, double.MaxValue);
                res.Approved = true;
            }
            catch (FormatException)
            {
                res.Reason = RoomEnd.BadRequest;
            }
        }

        /// <summary>Host sets this while a no-join phase runs (S&amp;D rounds); new players are turned away.</summary>
        public bool MatchLocked { get; set; }

        private void OnClientConnected(ulong clientId)
        {
            if (!IsHost || clientId == _nm.LocalClientId) return;
            if (_turnedAway.TryGetValue(clientId, out var no))
            {
                var r = Begin(NetMsg.Reject);
                r.Str(no.why, 64);
                Transmit(clientId, r, true);
                _turnedAway[clientId] = (no.why, LocalTime + GoodbyeSeconds);
                return;
            }
            if (!_pendingHello.TryGetValue(clientId, out var hello)) { _nm.DisconnectClient(clientId, RoomEnd.BadRequest); return; }
            _pendingHello.Remove(clientId);
            int id = 1;
            while (_names.ContainsKey(id)) id++;
            // Friends who never chose a name would all be PLAYER, in the lobby and in every line about who hit whom.
            string name = hello.name;
            for (int n = 2; hello.name == NoName && _names.ContainsValue(name); n++) name = NoName + " " + n;
            Enrol(id, clientId, name, hello.flags);

            // Welcome: your id, then the full roster so the newcomer can label everyone.
            var w = Begin(NetMsg.Welcome);
            w.U8((byte)id);
            w.U8((byte)_names.Count);
            foreach (var kv in _names) { w.U8((byte)kv.Key); w.Str(kv.Value, 32); w.U8((byte)FlagsOf(kv.Key)); }
            SendTo(id, w, true);

            // Tell everyone else about the newcomer (same message shape, id 255 = "not you").
            var j = Begin(NetMsg.Welcome);
            j.U8(255);
            j.U8(1);
            j.U8((byte)id); j.Str(name, 32); j.U8((byte)hello.flags);
            SendToAll(j, true, except: id);

            // Last: the newcomer hears the game (the sync code's place, a running match) only once it has read its Welcome.
            PlayerJoined?.Invoke(id, name);
        }

        private void OnClientDisconnected(ulong clientId)
        {
            if (_nm == null) return;
            if (!IsHost || clientId == _nm.LocalClientId)
            {
                // The host's own words are in capitals; anything else is Netcode's account of a connection that broke.
                string reason = _nm.DisconnectReason;
                bool ours = !string.IsNullOrEmpty(reason) && reason == reason.ToUpperInvariant();
                EndSession(ours ? reason : RoomEnd.Lost);
                return;
            }
            _pendingHello.Remove(clientId);
            _turnedAway.Remove(clientId);
            if (_clientToPlayer.TryGetValue(clientId, out int id))
            {
                string name = Strike(id);
                var w = Begin(NetMsg.Left);
                w.U8((byte)id);
                SendToAll(w, true);
                PlayerLeft?.Invoke(id, name); // last: it can end the match, and the others should know why
            }
        }

        /// <summary>Host: whoever heard why they cannot come in, and has not gone.</summary>
        private void PutOut()
        {
            foreach (var kv in _turnedAway)
            {
                if (LocalTime < kv.Value.until) continue;
                _turnedAway.Remove(kv.Key);
                _nm.DisconnectClient(kv.Key, kv.Value.why);
                return; // the next one in the next frame
            }
        }

        private PlayerFlags FlagsOf(int id) => _flags.TryGetValue(id, out var f) ? f : PlayerFlags.None;

        private void AddPlayer(int id, ulong clientId, string name, PlayerFlags flags)
        {
            Enrol(id, clientId, name, flags);
            PlayerJoined?.Invoke(id, name);
        }

        private void Enrol(int id, ulong clientId, string name, PlayerFlags flags)
        {
            _clientToPlayer[clientId] = id;
            _playerToClient[id] = clientId;
            _names[id] = name;
            _flags[id] = flags;
        }

        private string Strike(int id)
        {
            string name = NameOf(id);
            if (_playerToClient.TryGetValue(id, out var c)) _clientToPlayer.Remove(c);
            _playerToClient.Remove(id);
            _names.Remove(id);
            _flags.Remove(id);
            return name;
        }

        /// <summary>Host only: puts a player out of the room.</summary>
        public void Kick(int playerId, string reason)
        {
            if (IsHost && playerId != 0 && _playerToClient.TryGetValue(playerId, out var c)) _nm.DisconnectClient(c, reason);
        }

        // ------------------------------------------------------------------ messaging

        /// <summary>Starts a message on the shared send buffer. Write the body, then call one Send method. Not re-entrant.</summary>
        public ByteWriter Begin(NetMsg msg)
        {
            var w = new ByteWriter(_send);
            w.U8((byte)msg);
            return w;
        }

        public void SendToHost(in ByteWriter w, bool reliable)
        {
            if (IsHost) { DeliverLocal(w); return; }
            if (_nm == null || !_nm.IsConnectedClient) return;
            Transmit(NetworkManager.ServerClientId, w, reliable);
        }

        public void SendTo(int playerId, in ByteWriter w, bool reliable)
        {
            if (!IsHost) return;
            if (playerId == LocalPlayerId) { DeliverLocal(w); return; }
            if (_playerToClient.TryGetValue(playerId, out var c)) Transmit(c, w, reliable);
        }

        /// <summary>Host: to every player (including the host itself, locally), optionally except one.</summary>
        public void SendToAll(in ByteWriter w, bool reliable, int except = -1)
        {
            if (!IsHost) return;
            _targets.Clear();
            foreach (var kv in _playerToClient)
                if (kv.Key != except && kv.Key != LocalPlayerId) _targets.Add(kv.Value);
            if (_targets.Count > 0)
            {
                using var fw = new FastBufferWriter(w.Length, Allocator.Temp);
                fw.WriteBytesSafe(w.Buffer, w.Length);
                _nm.CustomMessagingManager.SendNamedMessage(reliable ? ReliableChannel : UnreliableChannel, _targets, fw,
                    reliable ? NetworkDelivery.ReliableSequenced : NetworkDelivery.UnreliableSequenced);
            }
            if (except != LocalPlayerId) DeliverLocal(w);
        }

        private void DeliverLocal(in ByteWriter w)
        {
            if (_loopDepth >= _loop.Length) { Debug.LogError("[ROOMFIRE] Local message loop too deep; dropped."); return; }
            var buf = _loop[_loopDepth++];
            Buffer.BlockCopy(w.Buffer, 0, buf, 0, w.Length);
            try { Deliver(LocalPlayerId, buf, w.Length); }
            finally { _loopDepth--; }
        }

        private void Transmit(ulong clientId, in ByteWriter w, bool reliable)
        {
            using var fw = new FastBufferWriter(w.Length, Allocator.Temp);
            fw.WriteBytesSafe(w.Buffer, w.Length);
            _nm.CustomMessagingManager.SendNamedMessage(reliable ? ReliableChannel : UnreliableChannel, clientId, fw,
                reliable ? NetworkDelivery.ReliableSequenced : NetworkDelivery.UnreliableSequenced);
        }

        private void RegisterHandlers()
        {
            var cmm = _nm.CustomMessagingManager;
            cmm.RegisterNamedMessageHandler(ReliableChannel, OnNamed);
            cmm.RegisterNamedMessageHandler(UnreliableChannel, OnNamed);
        }

        private void UnregisterHandlers()
        {
            var cmm = _nm?.CustomMessagingManager;
            if (cmm == null) return;
            cmm.UnregisterNamedMessageHandler(ReliableChannel);
            cmm.UnregisterNamedMessageHandler(UnreliableChannel);
        }

        private void OnNamed(ulong sender, FastBufferReader reader)
        {
            int len = reader.Length - reader.Position;
            if (len <= 0 || len > MaxMessage) return;
            reader.ReadBytesSafe(ref _recv, len);
            int from;
            if (IsHost)
            {
                if (!_clientToPlayer.TryGetValue(sender, out from)) return; // not admitted yet
            }
            else
            {
                if (sender != NetworkManager.ServerClientId) return; // clients only listen to the host
                from = 0;
                _heard = LocalTime;
            }
            Deliver(from, _recv, len);
        }

        private void Deliver(int from, byte[] buf, int len)
        {
            var r = new ByteReader(buf, len);
            NetMsg msg;
            try { msg = (NetMsg)r.U8(); } catch (FormatException) { return; }

            // Session-level messages are handled here; the rest go to gameplay.
            try
            {
                switch (msg)
                {
                    case NetMsg.Ping when IsHost:
                    {
                        double t0 = r.F64();
                        var w = Begin(NetMsg.Pong);
                        w.F64(t0); w.F64(LocalTime);
                        SendTo(from, w, false);
                        return;
                    }
                    case NetMsg.Pong when !IsHost:
                        Clock.AddSample(r.F64(), r.F64(), LocalTime);
                        return;
                    case NetMsg.Welcome when !IsHost:
                        ReadWelcome(ref r);
                        return;
                    case NetMsg.Reject when !IsHost:
                        EndSession(r.Str());
                        return;
                    case NetMsg.Left when !IsHost:
                    {
                        int left = r.U8();
                        string name = Strike(left);
                        PlayerLeft?.Invoke(left, name);
                        return;
                    }
                }
                Received?.Invoke(from, msg, ref r);
            }
            catch (FormatException e)
            {
                // A malformed message from a client is dropped; it never crashes the host.
                Debug.LogWarning($"[ROOMFIRE] Dropped malformed {msg} from player {from}: {e.Message}");
            }
        }

        private void ReadWelcome(ref ByteReader r)
        {
            int you = r.U8();
            int n = r.U8();
            for (int i = 0; i < n; i++)
            {
                int id = r.U8();
                string name = r.Str();
                var flags = (PlayerFlags)r.U8();
                if (!_names.ContainsKey(id)) AddPlayer(id, ulong.MaxValue - (ulong)id, name, flags);
            }
            if (you != 255 && LocalPlayerId < 0)
            {
                LocalPlayerId = you;
                Joined?.Invoke();
            }
        }

        private void Update()
        {
            // Clients: a burst of pings at join for a quick clock estimate, then one per second.
            if (!IsHost && _nm != null && _nm.IsConnectedClient && LocalTime >= _nextPing)
            {
                var w = Begin(NetMsg.Ping);
                w.F64(LocalTime);
                SendToHost(w, false);
                _pingsSent++;
                _nextPing = LocalTime + (_pingsSent < 6 ? 0.15 : 1.0);
            }
            if (_turnedAway.Count > 0) PutOut();
        }

        /// <summary>Back from another app or a locked screen: nothing was received there and the clock may have stood still.</summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused) return;
            _heard = LocalTime;
            _pingsSent = 0;
            _nextPing = 0;
        }

        // ------------------------------------------------------------------ helpers

        private static string Sanitize(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return NoName;
            var chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++) if (char.IsControl(chars[i])) chars[i] = ' ';
            return new string(chars).ToUpperInvariant();
        }

        /// <summary>
        /// An iPhone asks its owner about the local network when an app first turns to an address in it. For a host that
        /// would be its answer to the first friend, who waits meanwhile, so it asks when the room opens: a UDP socket
        /// that connects sends nothing, but counts (Apple TN3179). Whoever joins is asked by joining.
        /// </summary>
        private static void AskForLocalNetwork(string ownAddress)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                var neighbour = IPAddress.Parse(ownAddress).GetAddressBytes();
                neighbour[3] = (byte)(neighbour[3] == 1 ? 2 : 1);
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Connect(new IPEndPoint(new IPAddress(neighbour), 9)); // the port that throws everything away
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ROOMFIRE] Could not ask for the local network: " + e.Message);
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private bool _using;

        /// <summary>
        /// Before a room's sockets open: they are to use the network it is on, which on Android is not certain, and the
        /// Wi-Fi is to stay awake (see RoomNetwork.java). Null after the room.
        /// </summary>
        private void UseNetworkOf(string address)
        {
            if (address == null && !_using) return;
            _using = address != null;
            AskAndroid(address == null ? "leave" : "use", (network, activity) =>
            {
                if (address == null) { network.CallStatic("leave", activity); return; }
                var to = network.CallStatic<string>("use", activity, address);
                if (!string.IsNullOrEmpty(to)) Debug.Log("[ROOMFIRE] The room is not on Android's own choice of network; tied to " + to);
            });
        }

        private static void AskAndroid(string what, Action<AndroidJavaClass, AndroidJavaObject> ask)
        {
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var network = new AndroidJavaClass("com.pocketarcade.roomfire.RoomNetwork");
                ask(network, activity);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ROOMFIRE] The network is left to Android (" + what + "): " + e.Message);
            }
        }
#else
        private void UseNetworkOf(string address) { }
#endif

        /// <summary>This device's private IPv4 on Wi-Fi or its own hotspot, or null.</summary>
        public static string LocalLanAddress()
        {
            string best = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            // Android names the Wi-Fi itself. Only a phone that is the hotspot is not told, and looks through the list below.
            AskAndroid("address", (network, activity) => best = network.CallStatic<string>("address", activity));
            if (!string.IsNullOrEmpty(best)) return best;
            best = null;
#endif
            int rank = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    // Some phones do not let an app read the state, and then it is Unknown.
                    if (ni.OperationalStatus == OperationalStatus.Down || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var ip = ua.Address.ToString();
                        int r = JoinInfo.LanRank(ni.Name, ip);
                        if (r <= rank) continue;
                        best = ip;
                        rank = r;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ROOMFIRE] Could not read network interfaces: " + e.Message);
            }
            return best;
        }
    }
}
