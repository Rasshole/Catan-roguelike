using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace CatanRoguelike.Game
{
    /// <summary>Real Unity Gaming Services: anonymous sign-in, private Lobby and encrypted Relay.</summary>
    public sealed class UnityRelayServices : IRelayServices
    {
        private const string RelayKey = "relayCode";
        private const string GameKey = "game";
        private const string GameValue = "catan-roguelike-1";
        private static readonly SemaphoreSlim InitGate = new(1, 1);

        private readonly string _profile;
        private readonly bool _separate;
        private IUnityServices _unity;
        private string _projectId;
        private Task _initializing;
        private readonly Dictionary<string, RelayLobbyEntry> _previousLobbies = new();

        public static UnityRelayServices Default { get; private set; }
        public bool IsReady => _unity != null && _unity.State == ServicesInitializationState.Initialized
                               && _unity.GetAuthenticationService() != null
                               && _unity.GetAuthenticationService().IsSignedIn;

        public UnityRelayServices(string profile = null, bool separate = false)
        {
            _profile = profile;
            _separate = separate;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register()
        {
            RelayNetSession.LinkedProjectId = Application.cloudProjectId;
            string profile = Environment.GetEnvironmentVariable("CATAN_ONLINE_PROFILE");
            Default = new UnityRelayServices(ValidProfile(profile) ? profile : null);
            RelayNetSession.Services = Default;
        }

        private static bool ValidProfile(string profile)
        {
            if (string.IsNullOrEmpty(profile) || profile.Length > 30)
                return false;
            foreach (char c in profile)
                if (!(char.IsLetterOrDigit(c) && c < 128 || c == '_' || c == '-'))
                    return false;
            return true;
        }

        public Task InitializeAsync()
        {
            string project = RelayNetSession.FindProjectId();
            if (!Guid.TryParse(project, out _))
                return Task.FromException(new InvalidOperationException("The Unity project ID is not valid."));
            if (_initializing != null)
                return _initializing;
            _initializing = InitializeInternalAsync(project);
            return Track(_initializing);
        }

        private async Task Track(Task task)
        {
            try { await task; }
            finally
            {
                if (ReferenceEquals(_initializing, task))
                    _initializing = null;
            }
        }

        private async Task InitializeInternalAsync(string project)
        {
            await InitGate.WaitAsync();
            try
            {
                UnityRelayRunner.Ensure();
                if (_projectId != null && _projectId != project)
                    throw new InvalidOperationException("The Unity project ID changed. Restart the game to use the new one.");

                var options = new InitializationOptions();
                if (!string.IsNullOrEmpty(_profile))
                    options.SetProfile(_profile);

                if (_unity == null)
                {
                    if (_separate)
                    {
                        // The default registry must exist before another one can be created.
                        if (UnityServices.Instance == null)
                            throw new InvalidOperationException("Unity Services are not ready yet.");
                        _unity = UnityServices.CreateServices("catan-" + Guid.NewGuid().ToString("N"));
                    }
                    else
                    {
                        _unity = UnityServices.Instance;
                    }
                }

                bool differ = !string.Equals(project, Application.cloudProjectId, StringComparison.OrdinalIgnoreCase);
                if (differ)
                    ApplyProjectOverride(project);

                if (_separate)
                {
                    if (_unity.State != ServicesInitializationState.Initialized)
                        await _unity.InitializeAsync(options);
                }
                else
                {
                    if (UnityServices.State == ServicesInitializationState.Initializing && _unity != null)
                    {
                        while (UnityServices.State == ServicesInitializationState.Initializing)
                            await Task.Yield();
                    }
                    if (UnityServices.State != ServicesInitializationState.Initialized)
                        await UnityServices.InitializeAsync(options);
                    _unity = UnityServices.Instance;
                }

                _projectId = project;
                var auth = _unity.GetAuthenticationService();
                if (!auth.IsSignedIn || auth.IsExpired)
                    await auth.SignInAnonymouslyAsync();
            }
            finally
            {
                InitGate.Release();
            }
        }

        private sealed class OverrideProject : Unity.Services.Core.Configuration.Internal.ICloudProjectId
        {
            private readonly string _id;
            public OverrideProject(string id) { _id = id; }
            public string GetCloudProjectId() => _id;
        }

        /// <summary>
        /// UGS reads the project ID from Application.cloudProjectId and has no public runtime override.
        /// Only when an env var or CatanRelay.json selects a different project, supply that ID to the SDK.
        /// </summary>
        private static void ApplyProjectOverride(string project)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var registryType = FindType("Unity.Services.Core.Internal.CorePackageRegistry");
            if (registryType == null)
                throw new InvalidOperationException("Cannot apply the Unity project ID override.");
            object registry = Member(registryType, null, "Instance");
            object inner = Member(registry?.GetType(), registry, "Registry");
            object tree = Member(inner?.GetType(), inner, "Tree");
            object packages = Member(tree?.GetType(), tree, "PackageTypeHashToInstance");
            if (packages is IDictionary dict)
            {
                foreach (object package in dict.Values)
                {
                    if (package == null || package.GetType().Name != "CorePackageInitializer")
                        continue;
                    var property = package.GetType().GetProperty("CloudProjectId", flags);
                    if (property == null)
                        break;
                    var current = property.GetValue(package) as Unity.Services.Core.Configuration.Internal.ICloudProjectId;
                    if (current != null && current.GetCloudProjectId() != project && !(current is OverrideProject))
                        throw new InvalidOperationException("The Unity project ID changed. Restart the game to use the new one.");
                    property.SetValue(package, new OverrideProject(project));
                    return;
                }
            }
            throw new InvalidOperationException("Cannot apply the Unity project ID override.");
        }

        private static Type FindType(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(name, false);
                if (type != null) return type;
            }
            return null;
        }

        private static object Member(Type type, object target, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            while (type != null)
            {
                var p = type.GetProperty(name, flags | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(target);
                var f = type.GetField(name, flags | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(target);
                type = type.BaseType;
            }
            return null;
        }

        public async Task<RelayRoom> HostAsync(string name)
        {
            await InitializeAsync();
            var relay = _unity.GetRelayService();
            var lobbies = _unity.GetLobbyService();

            // Extra transport slots let the host add seats and let players reconnect before old links time out.
            int capacity = MatchConfig.MaxSeats + 3;
            var allocation = await relay.CreateAllocationAsync(capacity);
            string relayCode = await relay.GetJoinCodeAsync(allocation.AllocationId);
            var transport = new UnityRelayTransport(allocation.ToRelayServerData("dtls"), true);
            Lobby lobby = null;
            try
            {
                await WaitForRelay(transport);
                string lobbyName = "Catan - " + (string.IsNullOrWhiteSpace(name) ? "Host" : name.Trim());
                if (lobbyName.Length > 60)
                    lobbyName = lobbyName.Substring(0, 60);
                lobby = await lobbies.CreateLobbyAsync(lobbyName, capacity + 1, new CreateLobbyOptions
                {
                    IsPrivate = true,
                    Data = new Dictionary<string, DataObject>
                    {
                        { RelayKey, new DataObject(DataObject.VisibilityOptions.Member, relayCode) },
                        { GameKey, new DataObject(DataObject.VisibilityOptions.Member, GameValue) }
                    }
                });
                string lobbyId = lobby.Id;
                return new RelayRoom
                {
                    Transport = transport,
                    JoinCode = lobby.LobbyCode,
                    RelayCode = relayCode,
                    Heartbeat = () => lobbies.SendHeartbeatPingAsync(lobbyId),
                    Leave = () => lobbies.DeleteLobbyAsync(lobbyId)
                };
            }
            catch
            {
                transport.Dispose();
                if (lobby != null)
                    _ = RelayRoom.SafeLeave(() => lobbies.DeleteLobbyAsync(lobby.Id));
                throw;
            }
        }

        public async Task<RelayLobbyEntry> JoinLobbyAsync(string code)
        {
            await InitializeAsync();
            var lobbies = _unity.GetLobbyService();
            string playerId = _unity.GetAuthenticationService().PlayerId;
            Lobby lobby;
            try
            {
                lobby = await lobbies.JoinLobbyByCodeAsync(code);
            }
            catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.LobbyNotFound
                                                   || ex.Reason == LobbyExceptionReason.EntityNotFound)
            {
                throw new RelayCodeNotFoundException();
            }
            catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.LobbyFull)
            {
                if (_previousLobbies.TryGetValue(code, out var previous) && previous != null)
                    return previous;
                throw new RelayJoinRejectedException("The lobby is full.");
            }
            catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.LobbyLocked)
            {
                throw new RelayJoinRejectedException("The host has locked this lobby.");
            }
            catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.ValidationError
                                                   || ex.Reason == LobbyExceptionReason.BadRequest
                                                   || ex.Reason == LobbyExceptionReason.InvalidArgument
                                                   || ex.Reason == LobbyExceptionReason.InvalidJoinCode)
            {
                throw new RelayCodeNotFoundException();
            }

            string lobbyId = lobby.Id;
            Func<Task> leave = async () =>
            {
                await lobbies.RemovePlayerAsync(lobbyId, playerId);
            };

            if (lobby.Data == null || !lobby.Data.TryGetValue(RelayKey, out var data)
                || !lobby.Data.TryGetValue(GameKey, out var game) || game.Value != GameValue)
            {
                await RelayRoom.SafeLeave(leave);
                throw new RelayJoinRejectedException("This code belongs to a different or incompatible game.");
            }

            var entry = new RelayLobbyEntry { Code = lobby.LobbyCode, RelayCode = data.Value, Leave = leave };
            _previousLobbies[code] = entry;
            return entry;
        }

        public async Task<IRelayTransport> JoinRelayAsync(string relayCode)
        {
            await InitializeAsync();
            try
            {
                var allocation = await _unity.GetRelayService().JoinAllocationAsync(relayCode);
                return new UnityRelayTransport(allocation.ToRelayServerData("dtls"), false);
            }
            catch (RelayServiceException ex) when (ex.Reason == RelayExceptionReason.JoinCodeNotFound
                                                   || ex.Reason == RelayExceptionReason.EntityNotFound
                                                   || ex.Reason == RelayExceptionReason.AllocationNotFound)
            {
                throw new RelayCodeNotFoundException();
            }
        }

        private static async Task WaitForRelay(UnityRelayTransport transport)
        {
            float deadline = Time.realtimeSinceStartup + 8f;
            while (transport.RelayStatus != RelayConnectionStatus.Established)
            {
                if (transport.Destroyed || transport.RelayStatus == RelayConnectionStatus.AllocationInvalid
                    || Time.realtimeSinceStartup >= deadline)
                    throw new RelayConnectionFailedException("Could not reach the Unity Relay server.");
                await Task.Delay(50);
            }
        }
    }
}
