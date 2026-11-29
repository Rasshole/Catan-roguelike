using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using CatanRoguelike.Core.Match;
using Newtonsoft.Json;

namespace CatanRoguelike.Core.Net
{
    /// <summary>Length-prefixed JSON envelopes used by the LAN transport.</summary>
    public sealed class NetEnvelope
    {
        public string Type { get; set; } = "";
        public string Body { get; set; } = "";

        public static NetEnvelope Of(string type, object body = null) => new()
        {
            Type = type,
            Body = body == null ? "" : JsonConvert.SerializeObject(body)
        };

        public T Read<T>() => string.IsNullOrEmpty(Body) ? default : JsonConvert.DeserializeObject<T>(Body);
    }

    public sealed class NetHello
    {
        public string ClientId { get; set; } = "";
        public string Name { get; set; } = "";
        public string JoinCode { get; set; } = "";
    }

    public sealed class NetWelcome
    {
        public int Seat { get; set; }
        public string JoinCode { get; set; } = "";
        public bool IsHost { get; set; }
        public string Error { get; set; }
    }

    public sealed class NetLobbySnapshot
    {
        public string JoinCode { get; set; } = "";
        public string Status { get; set; } = "";
        public NetSessionPhase Phase { get; set; }
        public MatchConfig Draft { get; set; }
        public List<NetLobbySeat> Seats { get; set; } = new();
    }

    public sealed class NetRulesEdit
    {
        public int? SeatCount { get; set; }
        public int? Seed { get; set; }
        public string MapSize { get; set; }
        public int? VictoryPoints { get; set; }
        public bool? PartyRules { get; set; }
        public bool? TurnTimer { get; set; }
        public float? TurnSeconds { get; set; }
        public bool? EventCards { get; set; }
        public bool? Shenanigans { get; set; }
        public bool? Fishermen { get; set; }
    }

    /// <summary>Framed TCP: 4-byte big-endian length + UTF-8 JSON, plus a thread-safe inbound queue.</summary>
    public sealed class NetConnection : IDisposable
    {
        public const int MaxBytes = 1_000_000;
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly ConcurrentQueue<NetEnvelope> _inbox = new();
        private readonly object _writeGate = new();
        private readonly List<byte> _buf = new();
        private volatile bool _closed;
        public bool IsAlive => !_closed && _tcp.Connected;
        public string Peer { get; }
        public string ClientId { get; set; } = "";

        public NetConnection(TcpClient tcp)
        {
            _tcp = tcp;
            _tcp.NoDelay = true;
            _stream = tcp.GetStream();
            Peer = tcp.Client.RemoteEndPoint?.ToString() ?? "";
        }

        public bool TryDequeue(out NetEnvelope env) => _inbox.TryDequeue(out env);

        public void Poll()
        {
            if (_closed)
                return;
            try
            {
                while (_tcp.Client.Available > 0)
                {
                    int avail = _tcp.Client.Available;
                    var tmp = new byte[Math.Min(Math.Max(avail, 1), 65536)];
                    int n = _stream.Read(tmp, 0, tmp.Length);
                    if (n <= 0)
                    {
                        _closed = true;
                        return;
                    }

                    for (int i = 0; i < n; i++)
                        _buf.Add(tmp[i]);
                    PumpFrames();
                }

                if (!_tcp.Connected)
                    _closed = true;
            }
            catch (IOException)
            {
                _closed = true;
            }
            catch (SocketException)
            {
                _closed = true;
            }
        }

        private void PumpFrames()
        {
            while (_buf.Count >= 4)
            {
                int len = (_buf[0] << 24) | (_buf[1] << 16) | (_buf[2] << 8) | _buf[3];
                if (len <= 0 || len > MaxBytes)
                {
                    _closed = true;
                    return;
                }

                if (_buf.Count < 4 + len)
                    return;
                var json = Encoding.UTF8.GetString(_buf.Skip(4).Take(len).ToArray());
                _buf.RemoveRange(0, 4 + len);
                var env = JsonConvert.DeserializeObject<NetEnvelope>(json);
                if (env != null)
                    _inbox.Enqueue(env);
            }
        }

        public void Send(NetEnvelope env)
        {
            if (_closed)
                return;
            byte[] json = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(env));
            if (json.Length > MaxBytes)
                throw new InvalidOperationException("Message too large.");
            var header = new byte[4];
            header[0] = (byte)(json.Length >> 24);
            header[1] = (byte)(json.Length >> 16);
            header[2] = (byte)(json.Length >> 8);
            header[3] = (byte)json.Length;
            lock (_writeGate)
            {
                try
                {
                    _stream.Write(header, 0, 4);
                    _stream.Write(json, 0, json.Length);
                    _stream.Flush();
                }
                catch (IOException)
                {
                    _closed = true;
                }
                catch (SocketException)
                {
                    _closed = true;
                }
            }
        }

        public void Dispose()
        {
            _closed = true;
            try { _stream.Close(); } catch { /* ignore */ }
            try { _tcp.Close(); } catch { /* ignore */ }
        }
    }

    /// <summary>UDP broadcast + a temp-file fallback so two processes on one machine can find each other by code.</summary>
    public static class LanDiscovery
    {
        public const int UdpPort = 18765;
        public const string Prefix = "CATAN1";

        public static string AdvertisePath(string joinCode) =>
            Path.Combine(Path.GetTempPath(), "catan-roguelike-lobbies", JoinCodes.Normalize(joinCode) + ".txt");

        public static void Publish(string joinCode, int tcpPort, string hostName)
        {
            string code = JoinCodes.Normalize(joinCode);
            string path = AdvertisePath(code);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, $"127.0.0.1:{tcpPort}:{hostName}");
        }

        public static void Unpublish(string joinCode)
        {
            try { File.Delete(AdvertisePath(joinCode)); }
            catch { /* ignore */ }
        }

        public static bool TryResolveLocal(string joinCode, out IPEndPoint endPoint)
        {
            endPoint = null;
            string path = AdvertisePath(joinCode);
            if (!File.Exists(path))
                return false;
            string text = File.ReadAllText(path).Trim();
            var parts = text.Split(':');
            if (parts.Length < 2 || !int.TryParse(parts[1], out int port))
                return false;
            endPoint = new IPEndPoint(IPAddress.Loopback, port);
            return true;
        }

        public static byte[] Advertisement(string joinCode, int tcpPort, string hostName)
        {
            string line = $"{Prefix}|{JoinCodes.Normalize(joinCode)}|{tcpPort}|{hostName ?? ""}";
            return Encoding.UTF8.GetBytes(line);
        }

        public static bool TryParseAdvertisement(byte[] data, int length, out string joinCode, out int tcpPort, out string hostName)
        {
            joinCode = "";
            tcpPort = 0;
            hostName = "";
            string line = Encoding.UTF8.GetString(data, 0, length);
            var parts = line.Split('|');
            if (parts.Length < 3 || parts[0] != Prefix)
                return false;
            joinCode = JoinCodes.Normalize(parts[1]);
            if (!int.TryParse(parts[2], out tcpPort))
                return false;
            hostName = parts.Length > 3 ? parts[3] : "";
            return JoinCodes.IsValid(joinCode) && tcpPort > 0;
        }

        public static IPEndPoint Resolve(string joinCode, int timeoutMs = 2000)
        {
            string code = JoinCodes.Normalize(joinCode);
            if (TryResolveLocal(code, out var local))
                return local;

            using var udp = new UdpClient();
            udp.EnableBroadcast = true;
            udp.Client.ReceiveTimeout = Math.Max(200, timeoutMs);
            byte[] query = Encoding.UTF8.GetBytes($"CATANQ|{code}");
            var broadcast = new IPEndPoint(IPAddress.Broadcast, UdpPort);
            var any = new IPEndPoint(IPAddress.Any, 0);
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            udp.Send(query, query.Length, broadcast);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    var data = udp.Receive(ref any);
                    if (!TryParseAdvertisement(data, data.Length, out string got, out int port, out _) || got != code)
                        continue;
                    return new IPEndPoint(any.Address, port);
                }
                catch (SocketException)
                {
                    udp.Send(query, query.Length, broadcast);
                }
            }

            throw new InvalidOperationException(
                $"No game with the code {code} was found on this computer or this Wi-Fi.");
        }
    }
}
