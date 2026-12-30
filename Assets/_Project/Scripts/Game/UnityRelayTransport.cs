using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Net;
using Unity.Collections;
using Unity.Jobs;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using Unity.Networking.Transport.Utilities;
using UnityEngine;

namespace CatanRoguelike.Game
{
    internal sealed class UnityRelayTransport : IRelayTransport
    {
        private sealed class Link
        {
            public int Id;
            public NetworkConnection Connection;
            public readonly Queue<byte[]> Outgoing = new();
            public bool Closing;
            public float CloseAt;
            public bool DisconnectSent;
        }

        private NetworkDriver _driver;
        private NetworkPipeline _reliable;
        private readonly bool _host;
        private readonly Dictionary<int, Link> _links = new();
        private readonly Queue<RelayEvent> _events = new();
        private int _nextId = 1;
        private bool _disposed;
        private bool _destroyed;
        private bool _failed;
        private float _disposeAt;

        public RelayConnectionStatus RelayStatus =>
            _driver.IsCreated ? _driver.GetRelayConnectionStatus() : RelayConnectionStatus.NotEstablished;
        public bool Destroyed => _destroyed;

        public UnityRelayTransport(RelayServerData data, bool host)
        {
            _host = host;
            var settings = new NetworkSettings(Allocator.Temp);
            try
            {
                settings.WithRelayParameters(ref data);
                settings.WithReliableStageParameters(windowSize: 128);
                settings.WithNetworkConfigParameters(connectTimeoutMS: 1000, maxConnectAttempts: 10,
                    disconnectTimeoutMS: 15000, heartbeatTimeoutMS: 500,
                    receiveQueueCapacity: 1024, sendQueueCapacity: 1024);
                _driver = NetworkDriver.Create(settings);
                _reliable = _driver.CreatePipeline(typeof(ReliableSequencedPipelineStage));
                if (host)
                {
                    if (_driver.Bind(NetworkEndpoint.AnyIpv4) != 0 || _driver.Listen() != 0)
                        throw new InvalidOperationException("Could not start listening through Unity Relay.");
                }
                else
                {
                    var connection = _driver.Connect();
                    if (!connection.IsCreated)
                        throw new InvalidOperationException("Could not connect through Unity Relay.");
                    _links[0] = new Link { Id = 0, Connection = connection };
                }
            }
            catch
            {
                if (_driver.IsCreated) _driver.Dispose();
                _destroyed = true;
                throw;
            }
            finally
            {
                settings.Dispose();
            }
            UnityRelayRunner.Ensure().Track(this);
        }

        public void Poll()
        {
            if (_destroyed || !_driver.IsCreated)
                return;
            _driver.ScheduleUpdate().Complete();

            if (!_failed && _driver.GetRelayConnectionStatus() == RelayConnectionStatus.AllocationInvalid)
            {
                _failed = true;
                if (!_disposed)
                    _events.Enqueue(new RelayEvent(RelayEventKind.Failed, 0));
            }

            if (_host)
            {
                NetworkConnection accepted;
                while ((accepted = _driver.Accept()).IsCreated)
                {
                    if (_disposed)
                    {
                        _driver.Disconnect(accepted);
                        continue;
                    }
                    int id = _nextId++;
                    _links[id] = new Link { Id = id, Connection = accepted };
                    _events.Enqueue(new RelayEvent(RelayEventKind.Connected, id));
                }
            }

            NetworkEvent.Type type;
            while ((type = _driver.PopEvent(out NetworkConnection connection, out DataStreamReader reader))
                   != NetworkEvent.Type.Empty)
            {
                Link link = _links.Values.FirstOrDefault(l => l.Connection.Equals(connection));
                if (link == null)
                    continue;
                if (type == NetworkEvent.Type.Connect)
                {
                    if (!_host && !_disposed)
                        _events.Enqueue(new RelayEvent(RelayEventKind.Connected, link.Id));
                }
                else if (type == NetworkEvent.Type.Data)
                {
                    if (_disposed || link.Closing)
                        continue;
                    var bytes = new byte[reader.Length - reader.GetBytesRead()];
                    reader.ReadBytes(new Span<byte>(bytes));
                    _events.Enqueue(new RelayEvent(RelayEventKind.Data, link.Id, bytes));
                }
                else if (type == NetworkEvent.Type.Disconnect)
                {
                    _links.Remove(link.Id);
                    if (!_disposed && !link.Closing)
                        _events.Enqueue(new RelayEvent(RelayEventKind.Disconnected, link.Id));
                }
            }

            float now = Time.realtimeSinceStartup;
            foreach (var link in _links.Values.ToArray())
            {
                Flush(link);
                if (link.Closing && !link.DisconnectSent &&
                    (link.Outgoing.Count == 0 && now >= link.CloseAt || now >= link.CloseAt + 2f))
                {
                    _driver.ScheduleFlushSend().Complete();
                    if (_driver.GetConnectionState(link.Connection) != NetworkConnection.State.Disconnected)
                        _driver.Disconnect(link.Connection);
                    link.DisconnectSent = true;
                }
            }
            _driver.ScheduleFlushSend().Complete();

            if (_disposed && now >= _disposeAt &&
                (_links.Values.All(l => l.Outgoing.Count == 0) || now >= _disposeAt + 2f))
            {
                foreach (var link in _links.Values)
                {
                    if (!link.DisconnectSent &&
                        _driver.GetConnectionState(link.Connection) != NetworkConnection.State.Disconnected)
                        _driver.Disconnect(link.Connection);
                }
                _driver.ScheduleUpdate().Complete();
                DestroyNow();
            }
        }

        private void Flush(Link link)
        {
            if (link.DisconnectSent || link.Outgoing.Count == 0)
                return;
            var state = _driver.GetConnectionState(link.Connection);
            if (state == NetworkConnection.State.Disconnected)
            {
                link.Outgoing.Clear();
                return;
            }
            if (state != NetworkConnection.State.Connected)
                return;

            int sent = 0;
            while (link.Outgoing.Count > 0 && sent < 64)
            {
                byte[] packet = link.Outgoing.Peek();
                int result = _driver.BeginSend(_reliable, link.Connection, out DataStreamWriter writer, packet.Length);
                if (result < 0)
                    break;
                writer.WriteBytes(new Span<byte>(packet));
                result = _driver.EndSend(writer);
                if (result == (int)Unity.Networking.Transport.Error.StatusCode.NetworkSendQueueFull)
                {
                    _driver.ScheduleFlushSend().Complete();
                    break;
                }
                if (result < 0)
                {
                    Debug.LogWarning("Internet message could not be sent (" + result + "). Reconnecting.");
                    link.Outgoing.Clear();
                    if (!_host || !link.Closing)
                    {
                        if (!_disposed)
                        {
                            link.Closing = true;
                            link.CloseAt = Time.realtimeSinceStartup;
                            _events.Enqueue(new RelayEvent(RelayEventKind.Disconnected, link.Id));
                        }
                    }
                    break;
                }
                link.Outgoing.Dequeue();
                sent++;
            }
        }

        public bool TryGetEvent(out RelayEvent e)
        {
            if (_events.Count > 0)
            {
                e = _events.Dequeue();
                return true;
            }
            e = default;
            return false;
        }

        public void Send(int connection, byte[] packet)
        {
            if (_disposed || !_links.TryGetValue(connection, out var link) || link.Closing)
                return;
            if (link.Outgoing.Count > 12000)
            {
                CloseConnection(connection);
                _events.Enqueue(new RelayEvent(RelayEventKind.Disconnected, connection));
                return;
            }
            link.Outgoing.Enqueue(packet);
        }

        public void CloseConnection(int connection)
        {
            if (_links.TryGetValue(connection, out var link) && !link.Closing)
            {
                link.Closing = true;
                link.CloseAt = Time.realtimeSinceStartup + 0.3f;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _disposeAt = Time.realtimeSinceStartup + 0.6f;
            _events.Clear();
            if (!_destroyed && _driver.IsCreated)
            {
                try
                {
                    foreach (var link in _links.Values)
                        Flush(link);
                    _driver.ScheduleFlushSend().Complete();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("Could not flush internet messages while leaving: " + ex.Message);
                }
            }
        }

        public void DestroyNow()
        {
            if (_destroyed)
                return;
            _destroyed = true;
            _disposed = true;
            if (_driver.IsCreated)
            {
                foreach (var link in _links.Values)
                {
                    if (!link.DisconnectSent &&
                        _driver.GetConnectionState(link.Connection) != NetworkConnection.State.Disconnected)
                        _driver.Disconnect(link.Connection);
                }
                _driver.ScheduleUpdate().Complete();
                _driver.Dispose();
            }
            _links.Clear();
        }
    }

    /// <summary>Pumps every internet session, including handshakes and graceful shutdowns.</summary>
    internal sealed class UnityRelayRunner : MonoBehaviour
    {
        private static UnityRelayRunner _instance;
        private readonly List<UnityRelayTransport> _transports = new();
        private bool _backgroundOverridden;
        private bool _previousRunInBackground;

        public static UnityRelayRunner Ensure()
        {
            if (_instance == null)
            {
                var go = new GameObject("CatanInternetRelay");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<UnityRelayRunner>();
            }
            return _instance;
        }

        public void Track(UnityRelayTransport transport) => _transports.Add(transport);

        private void Update()
        {
            foreach (var session in RelayConnection.Active)
            {
                try { session.ProcessNetwork(); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
            for (int i = _transports.Count - 1; i >= 0; i--)
            {
                var transport = _transports[i];
                try
                {
                    // Also pumps transports before their session exists and after it was disposed.
                    transport.Poll();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
                if (transport.Destroyed)
                    _transports.RemoveAt(i);
            }
        }

        private void LateUpdate()
        {
            // The host sends the game state, so keep networking alive when a desktop window loses focus.
            if (_transports.Count > 0 && !_backgroundOverridden)
            {
                _previousRunInBackground = Application.runInBackground;
                Application.runInBackground = true;
                _backgroundOverridden = true;
            }
            else if (_transports.Count == 0 && _backgroundOverridden)
            {
                Application.runInBackground = _previousRunInBackground;
                _backgroundOverridden = false;
            }
        }

        private void OnApplicationQuit()
        {
            foreach (var session in RelayConnection.Active)
            {
                try { session.Dispose(); }
                catch (Exception ex) { Debug.LogWarning(ex.Message); }
            }
        }

        private void OnDestroy()
        {
            foreach (var transport in _transports)
            {
                try { transport.DestroyNow(); }
                catch (Exception) { }
            }
            _transports.Clear();
            if (_instance == this)
                _instance = null;
        }
    }
}
