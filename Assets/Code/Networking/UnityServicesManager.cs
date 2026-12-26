using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Mirror;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using ULobby = Unity.Services.Lobbies.Models.Lobby;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using Code.Persistence;

namespace Code.Networking
{
    /// <summary>
    /// Manages Unity Services initialization, relay allocation and lobby join codes.
    /// Call InitializeAsync() once, then CreateHostAsync() or JoinClientAsync(code).
    /// </summary>
    public class UnityServicesManager : MonoBehaviour
    {
        public static UnityServicesManager Instance { get; private set; }

        public string CurrentLobbyCode { get; private set; }
        public string CurrentLobbyId  { get; private set; }
        public bool   IsHost           { get; private set; }
        public string PlayerName       { get; private set; }
        public string PlayerId => AuthenticationService.Instance != null && AuthenticationService.Instance.IsSignedIn ? AuthenticationService.Instance.PlayerId : null;

        private const string k_RelayCodeKey = "relayCode";
        private const int    k_MaxPlayers   = 4;
        // Must mirror the Relay SDK's own check (AllocationUtils.GetValidProtocols):
        // with WebGL as build target the SDK only accepts "wss", editor included,
        // so this cannot use "&& !UNITY_EDITOR". UnityRelayTransport picks the
        // matching network interface from RelayServerData.IsWebSocket.
#if UNITY_WEBGL
        private const string k_ConnectionType = "wss";
#else
        private const string k_ConnectionType = "dtls";
#endif

        private ULobby _currentLobby;
        private float _nextHeartbeatTime;
        private const float k_HeartbeatInterval = 15f;
        private Task _initTask;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            if (_currentLobby != null && IsHost && Time.realtimeSinceStartup >= _nextHeartbeatTime)
            {
                _nextHeartbeatTime = Time.realtimeSinceStartup + k_HeartbeatInterval;
                _ = SendHeartbeatAsync();
            }
        }

        // ─────────────────────── Initialization ───────────────────────────

        public async Task InitializeAsync(string playerName = null)
        {
            if (!string.IsNullOrWhiteSpace(playerName))
                PlayerName = playerName.Trim();

            if (UnityServices.State == ServicesInitializationState.Initialized &&
                AuthenticationService.Instance.IsSignedIn)
                return;

            if (_initTask != null && !_initTask.IsCompleted)
            {
                await _initTask;
                return;
            }

            _initTask = InitializeInternalAsync(PlayerName);
            try
            {
                await _initTask;
            }
            catch
            {
                _initTask = null;
                throw;
            }
        }

        private async Task InitializeInternalAsync(string playerName)
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
                if (!string.IsNullOrEmpty(playerName))
                {
                    // Auth profiles only allow [a-zA-Z0-9_-] up to 30 chars; the display
                    // name keeps spaces/accents, only the profile id is sanitized.
                    string profile = System.Text.RegularExpressions.Regex.Replace(playerName, "[^a-zA-Z0-9_-]", "");

                    // Para invitados (sin cuenta logueada), añadir sufijo aleatorio por sesión
                    // para evitar colisiones de PlayerId entre dos pestañas WebGL con el mismo apodo.
                    bool isLoggedIn = CloudAuthManager.Instance != null && CloudAuthManager.Instance.IsLoggedIn;
                    if (!isLoggedIn)
                    {
                        string suffix = "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                        int maxPrefix = Mathf.Max(1, 30 - suffix.Length);
                        if (profile.Length > maxPrefix) profile = profile.Substring(0, maxPrefix);
                        profile = (string.IsNullOrEmpty(profile) ? "guest" : profile) + suffix;
                    }
                    else if (profile.Length > 30)
                    {
                        profile = profile.Substring(0, 30);
                    }

                    if (!string.IsNullOrEmpty(profile))
                        options.SetProfile(profile);
                }

                await UnityServices.InitializeAsync(options);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();

            Debug.Log($"[UnityServicesManager] Initialized. PlayerId: {AuthenticationService.Instance.PlayerId}");
        }

        // ─────────────────────── HOST ─────────────────────────────────────

        /// <summary>
        /// Creates a relay allocation and a lobby. Returns the lobby join code to share.
        /// Configures UnityRelayTransport.HostRelayData before returning.
        /// </summary>
        public async Task<string> CreateHostAsync(string playerName = null)
        {
            await InitializeAsync(playerName);

            // The previous match's lobby may still be deleting (fire-and-forget on
            // disconnect): finish leaving first or the service rejects the creation
            // ("player is already a member of a lobby").
            await LeaveLobbyAsync();
            IsHost = false;

            // 1. Create relay allocation
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(k_MaxPlayers - 1);
            string relayJoinCode  = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
            UnityRelayTransport.HostRelayData = allocation.ToRelayServerData(k_ConnectionType);

            Debug.Log($"[UnityServicesManager] Relay join code: {relayJoinCode}");

            // 2. Create lobby storing relay code in lobby data
            var options = new CreateLobbyOptions
            {
                IsPrivate = false,
                Data = new Dictionary<string, DataObject>
                {
                    { k_RelayCodeKey, new DataObject(DataObject.VisibilityOptions.Member, relayJoinCode) }
                }
            };

            _currentLobby    = await LobbyService.Instance.CreateLobbyAsync("TrucoRoom", k_MaxPlayers, options);
            CurrentLobbyCode = _currentLobby.LobbyCode;
            CurrentLobbyId   = _currentLobby.Id;
            IsHost           = true;
            _nextHeartbeatTime = Time.realtimeSinceStartup + k_HeartbeatInterval;

            Debug.Log($"[UnityServicesManager] Lobby created. Code: {CurrentLobbyCode}");
            return CurrentLobbyCode;
        }

        // ─────────────────────── CLIENT ───────────────────────────────────

        /// <summary>
        /// Joins a lobby by its code, reads the relay join code from lobby data, joins relay.
        /// Configures UnityRelayTransport.ClientRelayData before returning.
        /// </summary>
        public async Task JoinClientAsync(string lobbyCode, string playerName = null)
        {
            await InitializeAsync(playerName);

            // Leave any stale lobby membership from the previous match first.
            await LeaveLobbyAsync();
            IsHost = false;

            // 1. Join lobby
            _currentLobby   = await LobbyService.Instance.JoinLobbyByCodeAsync(lobbyCode.Trim().ToUpper());
            CurrentLobbyCode = _currentLobby.LobbyCode;
            CurrentLobbyId   = _currentLobby.Id;

            try
            {
                // 2. Read relay code from lobby data
                if (!_currentLobby.Data.TryGetValue(k_RelayCodeKey, out var relayData))
                    throw new Exception("[UnityServicesManager] Lobby data missing relay code.");

                string relayJoinCode = relayData.Value;
                Debug.Log($"[UnityServicesManager] Joining relay: {relayJoinCode}");

                // 3. Join relay allocation
                JoinAllocation joinAllocation = await RelayService.Instance.JoinAllocationAsync(relayJoinCode);
                UnityRelayTransport.ClientRelayData = joinAllocation.ToRelayServerData(k_ConnectionType);

                MatchSessionTracker.SaveSession(CurrentLobbyCode, PlayerId, PlayerName, isHost: false);
                Debug.Log("[UnityServicesManager] Client relay configured.");
            }
            catch
            {
                await LeaveLobbyAsync();
                throw;
            }
        }

        // ─────────────────────── Cleanup ──────────────────────────────────

        public async void LeaveLobby()
        {
            try
            {
                await LeaveLobbyAsync();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[UnityServicesManager] LeaveLobby fire-and-forget error: {e.Message}");
            }
        }

        public async Task LeaveLobbyAsync()
        {
            if (_currentLobby == null) return;
            var lobby = _currentLobby;
            // Clear first so a parallel call doesn't try to delete the same lobby twice
            _currentLobby   = null;
            CurrentLobbyCode = null;
            CurrentLobbyId   = null;

            try
            {
                if (IsHost)
                    await LobbyService.Instance.DeleteLobbyAsync(lobby.Id);
                else
                    await LobbyService.Instance.RemovePlayerAsync(lobby.Id, AuthenticationService.Instance.PlayerId);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[UnityServicesManager] LeaveLobby error: {e.Message}");
            }
        }

        private async Task SendHeartbeatAsync()
        {
            if (_currentLobby == null) return;
            string lobbyId = _currentLobby.Id;
            try
            {
                await LobbyService.Instance.SendHeartbeatPingAsync(lobbyId);
            }
            catch (LobbyServiceException e) when (e.Reason == LobbyExceptionReason.LobbyNotFound)
            {
                Debug.LogWarning($"[UnityServicesManager] Heartbeat: lobby {lobbyId} ya no existe. Limpiando estado.");
                if (_currentLobby != null && _currentLobby.Id == lobbyId)
                {
                    _currentLobby = null;
                    CurrentLobbyCode = null;
                    CurrentLobbyId = null;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[UnityServicesManager] Heartbeat error: {e.Message}");
            }
        }

        private void OnDestroy()
        {
            if (_currentLobby != null) LeaveLobby();
        }
    }
}
