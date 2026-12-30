using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace CatanRoguelike.Core.Net
{
    public static class InternetJoinCodes
    {
        /// <summary>Unity lobby and relay codes are plain alphanumeric; never drop or remap characters.</summary>
        public static string Normalize(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return "";
            var sb = new StringBuilder();
            foreach (char raw in code.Trim())
            {
                if (char.IsWhiteSpace(raw) || raw == '-')
                    continue;
                char c = char.ToUpperInvariant(raw);
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                    return "";
                sb.Append(c);
                if (sb.Length > JoinCodes.Length)
                    return "";
            }
            return sb.ToString();
        }

        public static bool IsValid(string code) => Normalize(code).Length == JoinCodes.Length;
    }

    public enum RelayEventKind { Connected, Data, Disconnected, Failed }

    public struct RelayEvent
    {
        public RelayEventKind Kind;
        public int Connection;
        public byte[] Data;

        public RelayEvent(RelayEventKind kind, int connection, byte[] data = null)
        {
            Kind = kind;
            Connection = connection;
            Data = data;
        }
    }

    /// <summary>Reliable, ordered packet transport. A client uses connection 0 for the host.</summary>
    public interface IRelayTransport : IDisposable
    {
        void Poll();
        bool TryGetEvent(out RelayEvent e);
        void Send(int connection, byte[] packet);
        void CloseConnection(int connection);
    }

    public sealed class RelayRoom
    {
        public IRelayTransport Transport;
        public string JoinCode = "";
        public string RelayCode = "";
        public Func<Task> Heartbeat;
        public Func<Task> Leave;
        private bool _closed;
        public Task Cleanup { get; private set; } = Task.CompletedTask;

        public Task Close()
        {
            if (_closed)
                return Cleanup;
            _closed = true;
            try { Transport?.Dispose(); } catch (Exception) { }
            Cleanup = SafeLeave(Leave);
            return Cleanup;
        }

        public static async Task SafeLeave(Func<Task> leave)
        {
            if (leave == null)
                return;
            try { await leave(); }
            catch (Exception) { /* The service expires abandoned lobbies by itself. */ }
        }
    }

    public sealed class RelayLobbyEntry
    {
        public string Code = "";
        public string RelayCode = "";
        public Func<Task> Leave;
    }

    public sealed class RelayCodeNotFoundException : Exception
    {
        public RelayCodeNotFoundException(string message = "No game was found with this code.") : base(message) { }
    }

    /// <summary>The host rejected the join (full, already started, kicked). Do not silently try another game.</summary>
    public sealed class RelayJoinRejectedException : Exception
    {
        public RelayJoinRejectedException(string message) : base(message) { }
    }

    public sealed class RelayConnectionFailedException : Exception
    {
        public RelayConnectionFailedException(string message) : base(message) { }
    }

    public interface IRelayServices
    {
        Task InitializeAsync();
        Task<RelayRoom> HostAsync(string name);
        Task<RelayLobbyEntry> JoinLobbyAsync(string code);
        Task<IRelayTransport> JoinRelayAsync(string relayCode);
    }

    /// <summary>Splits NetWire envelopes into small packets and reassembles them in order.</summary>
    public static class RelayFraming
    {
        public const int HeaderSize = 8;
        public const int ChunkSize = 800;

        public static List<byte[]> Split(NetEnvelope envelope)
        {
            byte[] data = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(envelope));
            if (data.Length <= 0 || data.Length > NetConnection.MaxBytes)
                throw new InvalidOperationException("Message too large.");
            var packets = new List<byte[]>();
            for (int offset = 0; offset < data.Length; offset += ChunkSize)
            {
                int n = Math.Min(ChunkSize, data.Length - offset);
                var packet = new byte[HeaderSize + n];
                Write(packet, 0, data.Length);
                Write(packet, 4, offset);
                Buffer.BlockCopy(data, offset, packet, HeaderSize, n);
                packets.Add(packet);
            }
            return packets;
        }

        internal static void Write(byte[] b, int i, int v)
        {
            b[i] = (byte)(v >> 24);
            b[i + 1] = (byte)(v >> 16);
            b[i + 2] = (byte)(v >> 8);
            b[i + 3] = (byte)v;
        }

        internal static int Read(byte[] b, int i) =>
            (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
    }

    public sealed class RelayAssembler
    {
        private byte[] _buffer;
        private int _received;

        public NetEnvelope Add(byte[] packet, int maxBytes = NetConnection.MaxBytes)
        {
            if (packet == null || packet.Length <= RelayFraming.HeaderSize)
                throw new InvalidDataException("Empty packet.");
            int total = RelayFraming.Read(packet, 0);
            int offset = RelayFraming.Read(packet, 4);
            int n = packet.Length - RelayFraming.HeaderSize;
            if (total <= 0 || total > maxBytes)
                throw new InvalidDataException("Invalid message size.");
            if (_buffer == null)
            {
                if (offset != 0)
                    throw new InvalidDataException("Message does not start at the beginning.");
                _buffer = new byte[total];
                _received = 0;
            }
            if (_buffer.Length != total || offset != _received || n > total - _received)
                throw new InvalidDataException("Invalid message fragment.");
            Buffer.BlockCopy(packet, RelayFraming.HeaderSize, _buffer, _received, n);
            _received += n;
            if (_received != total)
                return null;
            string json = Encoding.UTF8.GetString(_buffer);
            _buffer = null;
            _received = 0;
            var env = JsonConvert.DeserializeObject<NetEnvelope>(json);
            if (env == null || string.IsNullOrEmpty(env.Type))
                throw new InvalidDataException("Invalid message.");
            return env;
        }
    }
}
