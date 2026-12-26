using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Code.Networking;
using Code.Persistence;
using Mirror;
using UnityEngine;
using UnityEngine.UIElements;
using Code.Scripts.Audio;

namespace Code.UI
{
    public class MainMenuController : MonoBehaviour
    {
        public static int SingleplayerMaxPoints = 12;

        // Para que los RPCs (PlayerNetworkSync) puedan empujar datos al lobby UI.
        public static MainMenuController Instance { get; private set; }

        private UIDocument _uiDocument;
        private VisualElement _root;

        // Screens
        private VisualElement _screenMain;
        private VisualElement _screenSingleplayerSetup;
        private VisualElement _screenPlay;
        private VisualElement _screenLobby;
        private VisualElement _screenSettings;
        private VisualElement _screenCredits;
        private VisualElement _screenAuth;

        private VisualElement[] _allScreens;
        private VisualElement _currentScreen;

        // Top Profile UI
        private Label _lblProfileName;
        private Label _lblProfileStatus;
        private Label _lblProfileLevel;
        private Label _lblProfileCoins;
        private Label _lblProfileWinrate;

        // Auth & Profile Screen UI
        private VisualElement _panelProfileView;
        private VisualElement _panelLoginView;
        private Label _lblCardUsername;
        private Label _lblCardEmail;
        private Label _lblStatLevel;
        private Label _lblStatCoins;
        private Label _lblStatWins;
        private Label _lblStatLosses;
        private Label _lblStatWinrate;
        private Label _lblStatEnvido;

        private Button _btnTabLogin;
        private Button _btnTabRegister;
        private VisualElement _groupAuthDisplayName;
        private TextField _inputAuthUser;
        private TextField _inputAuthPass;
        private TextField _inputAuthDisplayName;
        private Label _lblAuthSubmit;
        private Label _lblAuthStatus;
        private Toggle _toggleAuthRemember;
        private bool _isRegisterMode;

        // Lobby UI labels
        private Label _lblRoomCode;
        private Label _lblT1P1, _lblT1P2, _lblT2P1, _lblT2P2;
        private Button _btnLobbyStart;
        private Button _btnLobbyReady;
        private Button _btnSwapRow1, _btnSwapRow2;
        private Button _btnReconnect;
        private Label _lblPlayStatus;
        private Label _lblLobbyStatus;

        private float _lobbyRefreshTimer;
        private Coroutine _statusRoutine;

        // Enter puede disparar KeyDown + NavigationSubmit en el mismo frame:
        // sin este guard se intentaba unir dos veces a la misma sala.
        private bool _isConnecting;

        // Campos editables de nombre de equipo en el lobby (índice = equipo)
        private readonly TextField[] _teamNameFields = new TextField[2];

        // Nickname en multijugador (editable en invitado, bloqueado si inició sesión)
        private VisualElement _groupMultiplayerGuest;
        private VisualElement _groupMultiplayerLogged;
        private TextField _inputNickname;
        private Label _lblMultiplayer;

        private void OnEnable()
        {
            Instance = this;
            _uiDocument = GetComponent<UIDocument>();
            if (_uiDocument == null) return;

            _root = _uiDocument.rootVisualElement;
            if (_root == null) return;

            EnsureAuthManager();

            // Screens
            _screenMain             = _root.Q<VisualElement>("screen-main");
            _screenSingleplayerSetup = _root.Q<VisualElement>("screen-singleplayer-setup");
            _screenPlay             = _root.Q<VisualElement>("screen-play");
            _screenLobby            = _root.Q<VisualElement>("screen-lobby");
            _screenSettings         = _root.Q<VisualElement>("screen-settings");
            _screenCredits          = _root.Q<VisualElement>("screen-credits");
            _screenAuth             = _root.Q<VisualElement>("screen-auth");

            _allScreens = new[]
            {
                _screenMain, _screenSingleplayerSetup, _screenPlay,
                _screenLobby, _screenSettings, _screenCredits, _screenAuth
            };

            // Top Profile labels
            _lblProfileName    = _root.Q<Label>("lbl-profile-name");
            _lblProfileStatus  = _root.Q<Label>("lbl-profile-status");
            _lblProfileLevel   = _root.Q<Label>("lbl-profile-level");
            _lblProfileCoins   = _root.Q<Label>("lbl-profile-coins");
            _lblProfileWinrate = _root.Q<Label>("lbl-profile-winrate");

            var lblVersion = _root.Q<Label>("lbl-game-version");
            if (lblVersion != null) lblVersion.text = $"v{Application.version}";

            // Auth Screen Elements
            // Auth & Profile Screen Elements
            _panelProfileView     = _root.Q<VisualElement>("panel-profile-view");
            _panelLoginView       = _root.Q<VisualElement>("panel-login-view");
            _lblCardUsername      = _root.Q<Label>("lbl-card-username");
            _lblCardEmail         = _root.Q<Label>("lbl-card-email");
            _lblStatLevel         = _root.Q<Label>("lbl-stat-level");
            _lblStatCoins         = _root.Q<Label>("lbl-stat-coins");
            _lblStatWins          = _root.Q<Label>("lbl-stat-wins");
            _lblStatLosses        = _root.Q<Label>("lbl-stat-losses");
            _lblStatWinrate       = _root.Q<Label>("lbl-stat-winrate");
            _lblStatEnvido        = _root.Q<Label>("lbl-stat-envido");

            _btnTabLogin          = _root.Q<Button>("btn-tab-login");
            _btnTabRegister       = _root.Q<Button>("btn-tab-register");
            _groupAuthDisplayName = _root.Q<VisualElement>("group-auth-displayname");
            _inputAuthUser        = _root.Q<TextField>("input-auth-user");
            _inputAuthPass        = _root.Q<TextField>("input-auth-pass");
            _inputAuthDisplayName = _root.Q<TextField>("input-auth-displayname");
            _lblAuthSubmit        = _root.Q<Label>("lbl-auth-submit");
            _lblAuthStatus        = _root.Q<Label>("lbl-auth-status");
            _toggleAuthRemember   = _root.Q<Toggle>("toggle-auth-remember");
            if (_toggleAuthRemember != null)
            {
                _toggleAuthRemember.value = LocalSaveProvider.IsRememberMeEnabled();
                _toggleAuthRemember.RegisterValueChangedCallback(evt =>
                {
                    LocalSaveProvider.SetRememberMeEnabled(evt.newValue);
                });
            }

            // Lobby labels
            _lblRoomCode  = _root.Q<Label>("lbl-room-code");
            _lblT1P1      = _root.Q<Label>("lbl-t1-p1");
            _lblT1P2      = _root.Q<Label>("lbl-t1-p2");
            _lblT2P1      = _root.Q<Label>("lbl-t2-p1");
            _lblT2P2      = _root.Q<Label>("lbl-t2-p2");
            _btnLobbyStart = _root.Q<Button>("btn-lobby-start");
            _btnLobbyReady = _root.Q<Button>("btn-lobby-ready");
            _btnSwapRow1   = _root.Q<Button>("btn-lobby-swap-1");
            _btnSwapRow2   = _root.Q<Button>("btn-lobby-swap-2");
            _lblPlayStatus  = _root.Q<Label>("lbl-play-status");
            _lblLobbyStatus = _root.Q<Label>("lbl-lobby-status");

            // Multiplayer player name / card
            _groupMultiplayerGuest  = _root.Q<VisualElement>("group-multiplayer-guest");
            _groupMultiplayerLogged = _root.Q<VisualElement>("group-multiplayer-logged");
            _inputNickname          = _root.Q<TextField>("input-nickname");
            _lblMultiplayer         = _root.Q<Label>("lbl-multiplayer-name");

            if (_inputNickname != null)
            {
                string savedNick = PlayerPrefs.GetString("playerNickname", "Gaucho");
                _inputNickname.SetValueWithoutNotify(savedNick);

                _inputNickname.RegisterValueChangedCallback(evt =>
                {
                    string newNick = evt.newValue != null ? evt.newValue.Trim() : "";
                    if (string.IsNullOrEmpty(newNick)) newNick = "Gaucho";

                    PlayerPrefs.SetString("playerNickname", newNick);
                    PlayerPrefs.Save();

                    if (CloudAuthManager.Instance != null && CloudAuthManager.Instance.IsGuest && CloudAuthManager.Instance.CurrentPlayer != null)
                    {
                        CloudAuthManager.Instance.CurrentPlayer.username = newNick;
                        _ = CloudAuthManager.Instance.SaveProfileAsync();
                    }

                    if (_lblProfileName != null) _lblProfileName.text = newNick;
                });
            }

            // Profile & Auth Bindings
            Bind("btn-profile-info", OpenAuthOrProfileScreen);
            Bind("btn-profile-logout", HandleAuthLogout);
            Bind("btn-profile-back", () => ShowScreen(_screenMain));
            Bind("btn-auth-back", () => ShowScreen(_screenMain));
            Bind("btn-tab-login", () => SetAuthMode(false));
            Bind("btn-tab-register", () => SetAuthMode(true));
            Bind("btn-auth-submit", HandleAuthSubmit);
            Bind("btn-auth-guest", HandleAuthGuest);

            if (_inputAuthPass != null)
                _inputAuthPass.isPasswordField = true;

            if (CloudAuthManager.Instance != null)
            {
                CloudAuthManager.Instance.OnProfileUpdated += UpdateProfileUI;
                if (CloudAuthManager.Instance.CurrentPlayer != null)
                {
                    UpdateProfileUI(CloudAuthManager.Instance.CurrentPlayer);
                }
            }

            // Main Menu
            _btnReconnect = _root.Q<Button>("btn-main-reconnect");
            Bind("btn-main-reconnect", HandleReconnect);
            CheckActiveSessionForReconnect();

            Bind("btn-main-singleplayer", () => ShowScreen(_screenSingleplayerSetup));
            Bind("btn-main-play",         () => ShowScreen(_screenPlay));
            Bind("btn-main-settings",     () => ShowScreen(_screenSettings));
            Bind("btn-main-credits",      () => ShowScreen(_screenCredits));

            SetupExtraMainMenuFeatures();

            var btnQuit = _root.Q<Button>("btn-main-quit");
            if (btnQuit != null) btnQuit.style.display = DisplayStyle.None;

            // Singleplayer Setup
            Bind("btn-single-start", HandleSingleplayerStart);
            Bind("btn-single-back",  () => ShowScreen(_screenMain));

            // Play / Connection
            Bind("btn-play-host", HandleHostRoom);
            Bind("btn-play-join", HandleJoinRoom);
            Bind("btn-play-back", () => ShowScreen(_screenMain));

            // Settings
            Bind("btn-settings-back", () => ShowScreen(_screenMain));

            // Credits
            Bind("btn-credits-back", () => ShowScreen(_screenMain));

            // Lobby
            Bind("btn-lobby-back",   HandleLeaveLobby);
            Bind("btn-lobby-ready",  HandleReadyState);
            Bind("btn-lobby-start",  HandleStartGame);
            Bind("btn-lobby-swap-1", () => HandleSwapRow(0));
            Bind("btn-lobby-swap-2", () => HandleSwapRow(1));
            Bind("btn-copy-code",    HandleCopyRoomCode);

            // El código en sí también copia al clickearlo
            _lblRoomCode?.RegisterCallback<ClickEvent>(_ => HandleCopyRoomCode());

            // Only host sees Start button
            if (_btnLobbyStart != null)
                _btnLobbyStart.style.display = DisplayStyle.None;

            // Enter dentro del campo de código = unirse directo, sin tocar el botón.
            var roomCodeField = _root.Q<TextField>("input-room-code");
            if (roomCodeField != null)
            {
                // TrickleDown: el TextElement interno consume el KeyDown antes de
                // que suba en burbuja, así que hay que escucharlo en bajada.
                roomCodeField.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                    evt.StopPropagation();
                    HandleJoinRoom();
                }, TrickleDown.TrickleDown);

                // Teclados táctiles mandan submit de navegación en vez de KeyDown.
                roomCodeField.RegisterCallback<NavigationSubmitEvent>(evt =>
                {
                    evt.StopPropagation();
                    HandleJoinRoom();
                });
            }

            // Nombres de equipo editables (2v2). Se mandan al server al perder el
            // foco o con Enter; el server los valida y los reparte a todos.
            _teamNameFields[0] = _root.Q<TextField>("input-team1-name");
            _teamNameFields[1] = _root.Q<TextField>("input-team2-name");
            for (int i = 0; i < 2; i++)
            {
                int teamIdx = i; // copia para la clausura
                var field = _teamNameFields[i];
                if (field == null) continue;

                field.maxLength = 16;
                field.RegisterCallback<FocusOutEvent>(_ => SendTeamRename(teamIdx));
                field.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                    evt.StopPropagation();
                    SendTeamRename(teamIdx);
                }, TrickleDown.TrickleDown);
            }

            // Asegurar que DynamicBackgroundController esté activo
            if (GetComponent<DynamicBackgroundController>() == null)
            {
                gameObject.AddComponent<DynamicBackgroundController>();
            }

            // Aplicar Juicy UI a todos los botones del menú
            JuicyUIHelper.EnhanceAllButtons(_root);

            // Animación de respiración / flotación idle al título
            var titleMain = _root.Q<Label>(className: "title-main");
            if (titleMain != null) JuicyUIHelper.StartIdleFloat(titleMain, 3.5f, 3.2f);

            // Mostrar pantalla principal con pop-in elástico inicial
            _currentScreen = _screenMain;
            foreach (var s in _allScreens)
            {
                if (s != null) s.style.display = s == _screenMain ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_screenMain != null) JuicyUIHelper.PopIn(_screenMain, 0.28f);
        }

        private void OnDisable()
        {
            if (CloudAuthManager.Instance != null)
            {
                CloudAuthManager.Instance.OnProfileUpdated -= UpdateProfileUI;
            }
            if (Instance == this) Instance = null;
        }

        private void Bind(string name, Action callback)
        {
            var btn = _root.Q<Button>(name);
            if (btn != null)
            {
                btn.clicked += () =>
                {
                    if (AudioManager.Instance != null)
                        AudioManager.Instance.PlaySFX("ui_button_click_press");
                    callback?.Invoke();
                };
                btn.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    if (AudioManager.Instance != null)
                        AudioManager.Instance.PlaySFX("ui_button_hover_pop");
                });
            }
        }

        private void ShowScreen(VisualElement target)
        {
            if (target == null) return;
            if (_currentScreen == target) return;

            var prev = _currentScreen;
            _currentScreen = target;

            foreach (var s in _allScreens)
            {
                if (s == null) continue;
                if (s == target)
                {
                    JuicyUIHelper.PopIn(s, 0.24f);
                }
                else if (s == prev)
                {
                    JuicyUIHelper.PopOut(s, 0.14f);
                }
                else
                {
                    s.style.display = DisplayStyle.None;
                }
            }

            if (target == _screenMain)
            {
                CheckActiveSessionForReconnect();
            }
        }

        // ─────────────────────── Singleplayer ─────────────────────────────

        private void HandleSingleplayerStart()
        {
            var dropdown = _root.Q<DropdownField>("dropdown-single-points");
            if (dropdown != null && int.TryParse(dropdown.value, out int pts))
                SingleplayerMaxPoints = pts;

            UnityEngine.SceneManagement.SceneManager.LoadScene("GameScene");
        }

        // ─────────────────────── Multiplayer HOST ─────────────────────────

        private async void HandleHostRoom()
        {
            if (_isConnecting) return;

            string playerName = GetNickname();
            if (string.IsNullOrWhiteSpace(playerName))
            {
                ShowStatus(_lblPlayStatus, "Ingresá tu nombre antes de crear una sala.");
                return;
            }

            _isConnecting = true;
            SetButtonsInteractable(false);

            try
            {
                // Ensure UnityServicesManager exists in scene
                EnsureServicesManager();

                string lobbyCode = await UnityServicesManager.Instance.CreateHostAsync(playerName);

                // Configure and start Mirror host using relay transport
                var netMgr = NetworkManager.singleton;
                if (netMgr == null)
                    throw new Exception("NetworkManager.singleton is null — is the NetworkManager GameObject active in the MainMenu scene?");
                netMgr.StartHost();

                ShowLobbyScreen(lobbyCode, isHost: true);
            }
            catch (Exception e)
            {
                Debug.LogError($"[MainMenuController] Host error: {e.Message}");
                ShowStatus(_lblPlayStatus, "No se pudo crear la sala. Revisá tu conexión e intentá de nuevo.");
                SetButtonsInteractable(true);
            }
            finally
            {
                _isConnecting = false;
            }
        }

        // ─────────────────────── Multiplayer CLIENT ───────────────────────

        private async void HandleJoinRoom()
        {
            if (_isConnecting) return;

            string playerName = GetNickname();
            if (string.IsNullOrWhiteSpace(playerName))
            {
                ShowStatus(_lblPlayStatus, "Ingresá tu nombre antes de unirte a una sala.");
                return;
            }

            var codeInput = _root.Q<TextField>("input-room-code");
            string code   = codeInput != null ? codeInput.value.Trim() : "";

            if (string.IsNullOrEmpty(code))
            {
                ShowStatus(_lblPlayStatus, "Ingresá el código de la sala a la que querés unirte.");
                return;
            }

            _isConnecting = true;
            SetButtonsInteractable(false);

            try
            {
                EnsureServicesManager();

                await UnityServicesManager.Instance.JoinClientAsync(code, playerName);

                // Start Mirror client — address is unused (relay handles routing)
                var netMgr = NetworkManager.singleton;
                if (netMgr == null)
                    throw new Exception("NetworkManager.singleton is null — is the NetworkManager GameObject active in the MainMenu scene?");
                netMgr.StartClient();

                ShowLobbyScreen(code, isHost: false);
            }
            catch (Exception e)
            {
                Debug.LogError($"[MainMenuController] Join error: {e.Message}");
                ShowStatus(_lblPlayStatus, "Ese código no funciona: la sala no existe o ya se cerró. Revisalo e intentá de nuevo.");
                SetButtonsInteractable(true);
            }
            finally
            {
                _isConnecting = false;
            }
        }

        // ─────────────────────── Reconnection ─────────────────────────────

        public void CheckActiveSessionForReconnect()
        {
            if (_btnReconnect == null) return;

            if (MatchSessionTracker.HasActiveSession(out var session))
            {
                _btnReconnect.style.display = DisplayStyle.Flex;
                var lblText = _btnReconnect.Q<Label>(className: "menu-btn__text");
                if (lblText != null)
                {
                    lblText.text = $"🔄 RECONECTARSE A SALA {session.lobbyCode}";
                }
            }
            else
            {
                _btnReconnect.style.display = DisplayStyle.None;
            }
        }

        private async void HandleReconnect()
        {
            if (!MatchSessionTracker.HasActiveSession(out var session))
            {
                if (_btnReconnect != null) _btnReconnect.style.display = DisplayStyle.None;
                return;
            }

            _isConnecting = true;
            SetButtonsInteractable(false);
            ShowStatus(_lblPlayStatus, $"Reconectando a la sala {session.lobbyCode}...");

            try
            {
                EnsureServicesManager();

                string playerName = PlayerPrefs.GetString("playerNickname", "Gaucho");
                await UnityServicesManager.Instance.JoinClientAsync(session.lobbyCode, playerName);

                var netMgr = NetworkManager.singleton;
                if (netMgr == null) throw new Exception("NetworkManager no encontrado.");

                netMgr.StartClient();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MainMenuController] Error al reconectar: {ex.Message}");
                MatchSessionTracker.ClearSession();
                if (_btnReconnect != null) _btnReconnect.style.display = DisplayStyle.None;
                ShowStatus(_lblPlayStatus, "No se pudo reconectar: la sala ya no existe o la partida finalizó.");
                SetButtonsInteractable(true);
            }
            finally
            {
                _isConnecting = false;
            }
        }

        // ─────────────────────── Lobby screen ─────────────────────────────

        private void ShowLobbyScreen(string code, bool isHost)
        {
            ShowScreen(_screenLobby);

            if (_lblRoomCode  != null) _lblRoomCode.text  = $"CÓDIGO: {code}";
            if (_btnLobbyStart != null) _btnLobbyStart.style.display = isHost ? DisplayStyle.Flex : DisplayStyle.None;
            if (_btnLobbyReady != null) _btnLobbyReady.style.display = isHost ? DisplayStyle.None : DisplayStyle.Flex;

            // Intercambio de jugadores entre equipos: decisión exclusiva del host.
            if (_btnSwapRow1 != null) _btnSwapRow1.style.display = isHost ? DisplayStyle.Flex : DisplayStyle.None;
            if (_btnSwapRow2 != null) _btnSwapRow2.style.display = isHost ? DisplayStyle.Flex : DisplayStyle.None;

            // Only the host decides the match settings
            var dropdown = _root.Q<DropdownField>("dropdown-points");
            if (dropdown != null) dropdown.SetEnabled(isHost);

            RefreshLobbyPlayers();
            SetButtonsInteractable(true);
        }

        private void Update()
        {
            // Poll the lobby roster: player objects (PlayerNetworkSync) spawn/leave
            // asynchronously and their SyncVars update without events.
            if (_screenLobby == null || _screenLobby.style.display != DisplayStyle.Flex) return;

            _lobbyRefreshTimer += Time.deltaTime;
            if (_lobbyRefreshTimer < 0.25f) return;
            _lobbyRefreshTimer = 0f;
            RefreshLobbyPlayers();
        }

        private readonly Dictionary<Label, Button> _kickButtons = new Dictionary<Label, Button>();
        private VisualElement _extraModalOverlay;
        private Label _extraModalTitle;
        private VisualElement _extraModalBody;
        private VisualElement _extraModalFooter;
        private int _tutorialStep = 0;

        private void RefreshLobbyPlayers()
        {
            var team1 = new List<PlayerNetworkSync>();
            var team2 = new List<PlayerNetworkSync>();
            int localTeam = -1;

            // Orden estable por netId (orden de ingreso a la sala): así todas las
            // máquinas ven las mismas filas y el swap del host afecta a quien se ve.
            foreach (var sync in FindObjectsByType<PlayerNetworkSync>(FindObjectsSortMode.None).OrderBy(s => s.netId))
            {
                if (sync.isLocalPlayer)
                {
                    localTeam = Mathf.Clamp(sync.teamIndex, 0, 1);
                    if (_btnLobbyReady != null)
                        _btnLobbyReady.text = sync.isReady ? "NO LISTO" : "LISTO";
                }
                if (sync.teamIndex == 1) team2.Add(sync);
                else team1.Add(sync);
            }

            SetPlayerSlot(_lblT1P1, team1, 0);
            SetPlayerSlot(_lblT1P2, team1, 1);
            SetPlayerSlot(_lblT2P1, team2, 0);
            SetPlayerSlot(_lblT2P2, team2, 1);

            // Sólo se puede renombrar el equipo propio
            for (int i = 0; i < 2; i++)
                _teamNameFields[i]?.SetEnabled(i == localTeam);
        }

        private void SetPlayerSlot(Label lbl, List<PlayerNetworkSync> players, int idx)
        {
            if (lbl == null) return;
            if (idx >= players.Count)
            {
                lbl.text = "Esperando...";
                if (_kickButtons.TryGetValue(lbl, out var oldBtn) && oldBtn != null)
                    oldBtn.style.display = DisplayStyle.None;
                return;
            }

            var sync = players[idx];
            string displayName = string.IsNullOrEmpty(sync.playerName) ? "Jugador" : sync.playerName;
            if (sync.isLocalPlayer) displayName += " (Tú)";
            if (sync.isReady) displayName += " [LISTO]";
            lbl.text = displayName;

            // Botón de expulsar visible solo para el Host en jugadores remotos
            if (NetworkServer.active && !sync.isLocalPlayer && lbl.parent != null)
            {
                if (!_kickButtons.TryGetValue(lbl, out var kickBtn) || kickBtn == null)
                {
                    kickBtn = new Button { text = "EXPULSAR" };
                    kickBtn.style.backgroundColor = new Color(0.65f, 0.16f, 0.16f, 0.95f);
                    kickBtn.style.color = Color.white;
                    kickBtn.style.fontSize = 11;
                    kickBtn.style.paddingLeft = 6;
                    kickBtn.style.paddingRight = 6;
                    kickBtn.style.paddingTop = 2;
                    kickBtn.style.paddingBottom = 2;
                    kickBtn.style.marginLeft = 6;
                    kickBtn.style.borderTopLeftRadius = 4;
                    kickBtn.style.borderTopRightRadius = 4;
                    kickBtn.style.borderBottomLeftRadius = 4;
                    kickBtn.style.borderBottomRightRadius = 4;
                    lbl.parent.Add(kickBtn);
                    _kickButtons[lbl] = kickBtn;
                }

                uint targetNetId = sync.netId;
                kickBtn.clickable = new Clickable(() =>
                {
                    var netMgr = NetworkManager.singleton as MyNetworkingManager;
                    netMgr?.KickLobbyPlayer(targetNetId);
                });
                kickBtn.style.display = DisplayStyle.Flex;
            }
            else if (_kickButtons.TryGetValue(lbl, out var kickBtn) && kickBtn != null)
            {
                kickBtn.style.display = DisplayStyle.None;
            }
        }

        /// <summary>Mandar el rename al server si el jugador local pertenece a ese equipo.</summary>
        private void SendTeamRename(int teamIdx)
        {
            var field = _teamNameFields[teamIdx];
            if (field == null) return;

            var localPlayer = NetworkClient.localPlayer;
            var sync = localPlayer != null ? localPlayer.GetComponent<PlayerNetworkSync>() : null;
            if (sync == null || Mathf.Clamp(sync.teamIndex, 0, 1) != teamIdx) return;

            sync.CmdSetTeamName(field.value);
        }

        /// <summary>Llamado por RpcSyncTeamNames: refresca los campos sin pisar
        /// lo que el jugador esté escribiendo en ese momento.</summary>
        public void ApplyTeamNames(string team1, string team2)
        {
            var names = new[] { team1, team2 };
            for (int i = 0; i < 2; i++)
            {
                var field = _teamNameFields[i];
                if (field == null || string.IsNullOrEmpty(names[i])) continue;
                // El foco lo tiene el TextElement interno, no el TextField en sí
                var focused = field.focusController?.focusedElement as VisualElement;
                if (focused != null && (focused == field || field.Contains(focused))) continue;
                field.SetValueWithoutNotify(names[i]);
            }
        }

        /// <summary>Host only: swaps the two players shown on the given lobby row
        /// (one per team). With a single player on the row it just moves them across.</summary>
        private void HandleSwapRow(int row)
        {
            if (!NetworkServer.active) return;

            var netMgr = NetworkManager.singleton as MyNetworkingManager;
            netMgr?.SwapLobbyRow(row);
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void CopyToClipboardJS(string text);
#endif

        private static void CopyToClipboard(string text)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            // GUIUtility.systemCopyBuffer no llega al portapapeles del navegador en WebGL
            CopyToClipboardJS(text);
#else
            GUIUtility.systemCopyBuffer = text;
#endif
        }

        private void HandleCopyRoomCode()
        {
            string code = UnityServicesManager.Instance != null ? UnityServicesManager.Instance.CurrentLobbyCode : null;
            if (string.IsNullOrEmpty(code))
            {
                ShowStatus(_lblLobbyStatus, "Todavía no hay código de sala para copiar.");
                return;
            }

            CopyToClipboard(code);
            if (_lblRoomCode != null) JuicyUIHelper.Bump(_lblRoomCode, 1.2f, 0.22f);
            ShowStatus(_lblLobbyStatus, $"Código {code} copiado al portapapeles.");
        }

        private void HandleLeaveLobby()
        {
            MatchSessionTracker.ClearSession();
            if (NetworkServer.active) NetworkManager.singleton?.StopHost();
            else if (NetworkClient.active) NetworkManager.singleton?.StopClient();

            UnityServicesManager.Instance?.LeaveLobby();
            ShowScreen(_screenPlay);
        }

        /// <summary>Llamado por MyNetworkingManager.OnClientDisconnect cuando el cliente
        /// se desconecta estando todavía en la pantalla de lobby (ej. el host cerró la sala).</summary>
        public void OnDisconnectedFromLobby()
        {
            if (_screenLobby != null && _screenLobby.style.display == DisplayStyle.Flex)
            {
                MatchSessionTracker.ClearSession();
                ShowScreen(_screenPlay);
                ShowStatus(_lblPlayStatus, "Se cerró la conexión con la sala.");
            }
        }

        private void HandleReadyState()
        {
            var localObj = NetworkClient.localPlayer;
            var sync = localObj != null ? localObj.GetComponent<PlayerNetworkSync>() : null;
            if (sync != null)
            {
                sync.CmdToggleReady();
            }
        }

        // ─────────────── Ranking, Guía Rápida y Dorsos Desbloqueables ───────────────

        private void SetupExtraMainMenuFeatures()
        {
            if (_root == null) return;

            var creditsBtn = _root.Q<Button>("btn-main-credits");
            var menuContainer = creditsBtn != null ? creditsBtn.parent : _screenMain;
            if (menuContainer != null)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.justifyContent = Justify.Center;
                row.style.marginTop = 8;

                row.Add(CreateQuickMenuButton("RANKING", OpenLeaderboardModal));
                row.Add(CreateQuickMenuButton("COMO JUGAR", OpenTutorialModal));
                row.Add(CreateQuickMenuButton("DORSOS", OpenCosmeticsModal));

                menuContainer.Add(row);
            }

            // Overlay modal compartido para Ranking, Guía y Dorsos
            _extraModalOverlay = new VisualElement { name = "extra-modal-overlay" };
            _extraModalOverlay.style.position = Position.Absolute;
            _extraModalOverlay.style.left = 0;
            _extraModalOverlay.style.right = 0;
            _extraModalOverlay.style.top = 0;
            _extraModalOverlay.style.bottom = 0;
            _extraModalOverlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.72f);
            _extraModalOverlay.style.alignItems = Align.Center;
            _extraModalOverlay.style.justifyContent = Justify.Center;
            _extraModalOverlay.style.display = DisplayStyle.None;

            var card = new VisualElement();
            card.style.width = 480;
            card.style.maxWidth = Length.Percent(92);
            card.style.backgroundColor = new Color(0.14f, 0.11f, 0.09f, 0.98f);
            card.style.borderTopWidth = 2;
            card.style.borderBottomWidth = 2;
            card.style.borderLeftWidth = 2;
            card.style.borderRightWidth = 2;
            var gold = new Color(0.85f, 0.68f, 0.28f, 1f);
            card.style.borderTopColor = gold;
            card.style.borderBottomColor = gold;
            card.style.borderLeftColor = gold;
            card.style.borderRightColor = gold;
            card.style.borderTopLeftRadius = 12;
            card.style.borderTopRightRadius = 12;
            card.style.borderBottomLeftRadius = 12;
            card.style.borderBottomRightRadius = 12;
            card.style.paddingLeft = 20;
            card.style.paddingRight = 20;
            card.style.paddingTop = 18;
            card.style.paddingBottom = 18;

            _extraModalTitle = new Label("TITULO");
            _extraModalTitle.style.fontSize = 22;
            _extraModalTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            _extraModalTitle.style.color = gold;
            _extraModalTitle.style.unityTextAlign = TextAnchor.MiddleCenter;
            _extraModalTitle.style.marginBottom = 12;

            _extraModalBody = new VisualElement();
            _extraModalBody.style.marginBottom = 14;

            _extraModalFooter = new VisualElement();
            _extraModalFooter.style.flexDirection = FlexDirection.Row;
            _extraModalFooter.style.justifyContent = Justify.Center;

            card.Add(_extraModalTitle);
            card.Add(_extraModalBody);
            card.Add(_extraModalFooter);
            _extraModalOverlay.Add(card);
            _root.Add(_extraModalOverlay);
        }

        private Button CreateQuickMenuButton(string text, System.Action onClick)
        {
            var btn = new Button(onClick) { text = text };
            btn.style.backgroundColor = new Color(0.24f, 0.18f, 0.12f, 0.95f);
            btn.style.color = new Color(0.98f, 0.92f, 0.78f, 1f);
            btn.style.fontSize = 13;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            btn.style.paddingLeft = 12;
            btn.style.paddingRight = 12;
            btn.style.paddingTop = 7;
            btn.style.paddingBottom = 7;
            btn.style.marginLeft = 4;
            btn.style.marginRight = 4;
            btn.style.borderTopLeftRadius = 8;
            btn.style.borderTopRightRadius = 8;
            btn.style.borderBottomLeftRadius = 8;
            btn.style.borderBottomRightRadius = 8;
            return btn;
        }

        private void CloseExtraModal()
        {
            if (_extraModalOverlay != null)
                _extraModalOverlay.style.display = DisplayStyle.None;
        }

        private async void OpenLeaderboardModal()
        {
            if (_extraModalOverlay == null) return;
            _extraModalTitle.text = "RANKING GLOBAL";
            _extraModalBody.Clear();
            _extraModalFooter.Clear();

            var loading = new Label("Cargando ranking...");
            loading.style.color = Color.white;
            loading.style.unityTextAlign = TextAnchor.MiddleCenter;
            _extraModalBody.Add(loading);
            _extraModalFooter.Add(CreateQuickMenuButton("CERRAR", CloseExtraModal));
            _extraModalOverlay.style.display = DisplayStyle.Flex;

            if (CloudAuthManager.Instance == null)
            {
                loading.text = "Servicio de ranking no disponible.";
                return;
            }

            var (success, entries, error) = await CloudAuthManager.Instance.GetLeaderboardAsync(12);
            _extraModalBody.Clear();

            if (!success || entries == null)
            {
                var errLbl = new Label($"No se pudo cargar el ranking: {error}");
                errLbl.style.color = new Color(1f, 0.55f, 0.5f, 1f);
                errLbl.style.whiteSpace = WhiteSpace.Normal;
                _extraModalBody.Add(errLbl);
                return;
            }

            if (entries.Count == 0)
            {
                var emptyLbl = new Label("Aun no hay partidas registradas en el ranking.");
                emptyLbl.style.color = Color.white;
                emptyLbl.style.unityTextAlign = TextAnchor.MiddleCenter;
                _extraModalBody.Add(emptyLbl);
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                var row = new Label($"{i + 1}. {e.username.ToUpper()}  |  {e.gamesWon} VIC  |  NV {e.level}");
                row.style.color = i < 3 ? new Color(1f, 0.86f, 0.42f, 1f) : new Color(0.92f, 0.92f, 0.92f, 1f);
                row.style.fontSize = 14;
                row.style.marginBottom = 4;
                _extraModalBody.Add(row);
            }
        }

        private void OpenTutorialModal()
        {
            _tutorialStep = 0;
            RenderTutorialStep();
            if (_extraModalOverlay != null)
                _extraModalOverlay.style.display = DisplayStyle.Flex;
        }

        private void RenderTutorialStep()
        {
            if (_extraModalOverlay == null) return;
            _extraModalBody.Clear();
            _extraModalFooter.Clear();

            string[] titles =
            {
                "COMO JUGAR (1/3): PERICO Y PERICA",
                "COMO JUGAR (2/3): ENVIDO Y FLOR",
                "COMO JUGAR (3/3): TRUCO Y PARDA"
            };

            string[] bodies =
            {
                "La Vira define el palo ganador de la mano.\n\nEl 11 del palo de la Vira es el PERICO (carta mas fuerte).\nEl 10 del palo de la Vira es la PERICA (segunda carta mas fuerte).\nSi la Vira es 11 o 10, el 12 del mismo palo toma su lugar.\n\nLuego siguen Espadilla (1 de Espada), Bastillo (1 de Basto), 7 de Espada y 7 de Oro.",
                "Solo se cantan en la primera baza.\n\nENVIDO: suma las 2 cartas mas altas del mismo palo + 20 (figuras 10, 11, 12 valen 0).\nFLOR: 3 cartas del mismo palo, o 2 del mismo palo con Perico/Perica. La Flor anula el Envido.\nSi cantas Envido teniendo Flor, quemas tu Flor.",
                "TRUCO se apuesta por la mano (3 piedras) y puede subir a Retruco (6), Vale 9 (9) y Vale Partida.\n\nQuien gana 2 de 3 bazas gana la mano.\nPARDA (empate): si empatan la 1ra baza, la 2da define la mano. Si empatan todas, gana el equipo Mano."
            };

            _extraModalTitle.text = titles[_tutorialStep];
            var bodyLbl = new Label(bodies[_tutorialStep]);
            bodyLbl.style.color = new Color(0.95f, 0.93f, 0.88f, 1f);
            bodyLbl.style.fontSize = 14;
            bodyLbl.style.whiteSpace = WhiteSpace.Normal;
            _extraModalBody.Add(bodyLbl);

            if (_tutorialStep > 0)
                _extraModalFooter.Add(CreateQuickMenuButton("ANTERIOR", () => { _tutorialStep--; RenderTutorialStep(); }));
            if (_tutorialStep < titles.Length - 1)
                _extraModalFooter.Add(CreateQuickMenuButton("SIGUIENTE", () => { _tutorialStep++; RenderTutorialStep(); }));
            _extraModalFooter.Add(CreateQuickMenuButton("CERRAR", CloseExtraModal));
        }

        private void OpenCosmeticsModal()
        {
            if (_extraModalOverlay == null) return;
            _extraModalTitle.text = "DORSOS DE CARTAS";
            _extraModalBody.Clear();
            _extraModalFooter.Clear();

            var player = CloudAuthManager.Instance?.CurrentPlayer;
            int wins = player != null ? player.gamesWon : 0;
            int selected = player != null ? player.selectedCardBack : 0;

            var info = new Label($"Victorias acumuladas: {wins}");
            info.style.color = new Color(0.95f, 0.85f, 0.55f, 1f);
            info.style.unityTextAlign = TextAnchor.MiddleCenter;
            info.style.marginBottom = 10;
            _extraModalBody.Add(info);

            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                int req = PlayerData.GetRequiredWinsForCardBack(idx);
                bool unlocked = wins >= req;
                string labelText = unlocked
                    ? (selected == idx ? $"{PlayerData.GetCardBackName(idx)} (ACTIVO)" : $"{PlayerData.GetCardBackName(idx)} (SELECCIONAR)")
                    : $"{PlayerData.GetCardBackName(idx)} (BLOQUEADO: {req} VICTORIAS)";

                var btn = CreateQuickMenuButton(labelText, () =>
                {
                    if (CloudAuthManager.Instance != null && CloudAuthManager.Instance.SetSelectedCardBack(idx))
                    {
                        OpenCosmeticsModal();
                    }
                });
                btn.SetEnabled(unlocked);
                btn.style.marginBottom = 6;
                _extraModalBody.Add(btn);
            }

            _extraModalFooter.Add(CreateQuickMenuButton("CERRAR", CloseExtraModal));
            _extraModalOverlay.style.display = DisplayStyle.Flex;
        }

        private void HandleStartGame()
        {
            // Host only
            if (!NetworkServer.active) return;

            // Apply the points selected in the lobby (GameManager reads this on load)
            var dropdown = _root.Q<DropdownField>("dropdown-points");
            if (dropdown != null && int.TryParse(dropdown.value, out int pts))
                SingleplayerMaxPoints = pts;

            var netMgr = NetworkManager.singleton as MyNetworkingManager;
            if (netMgr == null) return;

            if (!netMgr.StartMultiplayerGame(out string error))
                ShowStatus(_lblLobbyStatus, error);
        }

        // ─────────────────────── Helpers ──────────────────────────────────

        private string GetNickname()
        {
            bool isLoggedIn = CloudAuthManager.Instance != null && CloudAuthManager.Instance.IsLoggedIn;
            if (isLoggedIn && CloudAuthManager.Instance.CurrentPlayer != null && !string.IsNullOrWhiteSpace(CloudAuthManager.Instance.CurrentPlayer.username))
            {
                return CloudAuthManager.Instance.CurrentPlayer.username.Trim();
            }

            if (_inputNickname != null && !string.IsNullOrWhiteSpace(_inputNickname.value))
            {
                return _inputNickname.value.Trim();
            }

            return PlayerPrefs.GetString("playerNickname", "Gaucho");
        }

        private void ShowStatus(Label lbl, string message, float duration = 4f)
        {
            if (lbl == null)
            {
                Debug.LogWarning($"[MainMenuController] {message}");
                return;
            }

            lbl.text = message;
            lbl.style.display = DisplayStyle.Flex;
            JuicyUIHelper.Bump(lbl, 1.15f, 0.20f);

            if (_statusRoutine != null) StopCoroutine(_statusRoutine);
            _statusRoutine = StartCoroutine(HideStatusAfter(lbl, duration));
        }

        private IEnumerator HideStatusAfter(Label lbl, float seconds)
        {
            yield return new WaitForSeconds(seconds);
            lbl.style.display = DisplayStyle.None;
        }

        private void SetButtonsInteractable(bool enabled)
        {
            var hostBtn = _root.Q<Button>("btn-play-host");
            var joinBtn = _root.Q<Button>("btn-play-join");
            if (hostBtn != null) hostBtn.SetEnabled(enabled);
            if (joinBtn != null) joinBtn.SetEnabled(enabled);
        }

        private static void EnsureServicesManager()
        {
            if (UnityServicesManager.Instance != null) return;
            var go = new GameObject("UnityServicesManager");
            go.AddComponent<UnityServicesManager>();
        }

        // ─────────────────────── Profile & Cloud Auth ─────────────────────

        private void OpenAuthOrProfileScreen()
        {
            bool isLoggedIn = CloudAuthManager.Instance != null && CloudAuthManager.Instance.IsLoggedIn;

            if (isLoggedIn)
            {
                if (_panelProfileView != null) _panelProfileView.style.display = DisplayStyle.Flex;
                if (_panelLoginView != null) _panelLoginView.style.display = DisplayStyle.None;
                PopulateProfileView(CloudAuthManager.Instance.CurrentPlayer);
            }
            else
            {
                if (_panelProfileView != null) _panelProfileView.style.display = DisplayStyle.None;
                if (_panelLoginView != null) _panelLoginView.style.display = DisplayStyle.Flex;
                SetAuthMode(false);

                // Pre-llenar credenciales recordadas si existen
                if (LocalSaveProvider.GetRememberedCredentials(out string remUser, out string remPass))
                {
                    if (_inputAuthUser != null && !string.IsNullOrEmpty(remUser))
                    {
                        _inputAuthUser.SetValueWithoutNotify(remUser);
                    }
                    if (_inputAuthPass != null && !string.IsNullOrEmpty(remPass))
                    {
                        _inputAuthPass.SetValueWithoutNotify(remPass);
                    }
                    if (_toggleAuthRemember != null)
                    {
                        _toggleAuthRemember.SetValueWithoutNotify(true);
                    }
                }
            }

            ShowScreen(_screenAuth);
        }

        private void PopulateProfileView(PlayerData player)
        {
            if (player == null) return;

            if (_lblCardUsername != null) _lblCardUsername.text = player.username;
            if (_lblCardEmail != null) _lblCardEmail.text = string.IsNullOrEmpty(player.email) ? "Cuenta en la Nube" : player.email;
            if (_lblStatLevel != null) _lblStatLevel.text = $"NV. {player.level} ({player.experience} / {player.ExperienceForNextLevel} XP)";
            if (_lblStatCoins != null) _lblStatCoins.text = $"🪙 {player.coins:N0}";
            if (_lblStatWins != null) _lblStatWins.text = $"{player.gamesWon}";
            if (_lblStatLosses != null) _lblStatLosses.text = $"{player.gamesLost}";
            if (_lblStatWinrate != null) _lblStatWinrate.text = $"{player.WinRate:F1}%";
            if (_lblStatEnvido != null) _lblStatEnvido.text = $"{player.highestEnvido} pts";
        }

        private void SetAuthMode(bool isRegister)
        {
            _isRegisterMode = isRegister;
            if (_btnTabLogin != null)
            {
                if (isRegister) _btnTabLogin.RemoveFromClassList("auth-tab-btn--active");
                else _btnTabLogin.AddToClassList("auth-tab-btn--active");
            }
            if (_btnTabRegister != null)
            {
                if (isRegister) _btnTabRegister.AddToClassList("auth-tab-btn--active");
                else _btnTabRegister.RemoveFromClassList("auth-tab-btn--active");
            }

            if (_groupAuthDisplayName != null)
            {
                _groupAuthDisplayName.style.display = isRegister ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_lblAuthSubmit != null)
            {
                _lblAuthSubmit.text = isRegister ? "CREAR CUENTA" : "INICIAR SESIÓN";
            }
        }

        private async void HandleAuthSubmit()
        {
            string user = _inputAuthUser != null ? _inputAuthUser.value?.Trim() : "";
            string pass = _inputAuthPass != null ? _inputAuthPass.value : "";
            string displayName = _inputAuthDisplayName != null ? _inputAuthDisplayName.value?.Trim() : "";
            bool rememberMe = _toggleAuthRemember == null || _toggleAuthRemember.value;

            if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
            {
                ShowStatus(_lblAuthStatus, "Por favor ingresá usuario y contraseña.");
                return;
            }

            ShowStatus(_lblAuthStatus, _isRegisterMode ? "Creando cuenta..." : "Iniciando sesión...", 10f);

            if (_isRegisterMode)
            {
                var (success, error) = await CloudAuthManager.Instance.RegisterAsync(user, pass, displayName, rememberMe);
                if (success)
                {
                    ShowStatus(_lblAuthStatus, "¡Cuenta creada y guardada con éxito!");
                    UpdateProfileUI(CloudAuthManager.Instance.CurrentPlayer);
                    OpenAuthOrProfileScreen();
                }
                else
                {
                    ShowStatus(_lblAuthStatus, error ?? "Error al registrar la cuenta.");
                }
            }
            else
            {
                var (success, error) = await CloudAuthManager.Instance.LoginAsync(user, pass, rememberMe);
                if (success)
                {
                    ShowStatus(_lblAuthStatus, "¡Sesión iniciada con éxito!");
                    UpdateProfileUI(CloudAuthManager.Instance.CurrentPlayer);
                    OpenAuthOrProfileScreen();
                }
                else
                {
                    ShowStatus(_lblAuthStatus, error ?? "Usuario o contraseña incorrectos.");
                }
            }
        }

        private void HandleAuthGuest()
        {
            CloudAuthManager.Instance.PlayAsGuest();
            string savedNick = PlayerPrefs.GetString("playerNickname", "Gaucho");
            if (CloudAuthManager.Instance.CurrentPlayer != null)
            {
                CloudAuthManager.Instance.CurrentPlayer.username = savedNick;
            }
            UpdateProfileUI(CloudAuthManager.Instance.CurrentPlayer);
            ShowStatus(_lblAuthStatus, "Modo invitado activado (sin guardar en la nube).");
            ShowScreen(_screenMain);
        }

        private void HandleAuthLogout()
        {
            CloudAuthManager.Instance?.Logout();
            string savedNick = PlayerPrefs.GetString("playerNickname", "Gaucho");
            if (CloudAuthManager.Instance != null && CloudAuthManager.Instance.CurrentPlayer != null)
            {
                CloudAuthManager.Instance.CurrentPlayer.username = savedNick;
            }
            UpdateProfileUI(CloudAuthManager.Instance?.CurrentPlayer);
            ShowStatus(_lblAuthStatus, "Sesión cerrada. Ahora estás jugando como invitado.");
            ShowScreen(_screenMain);
        }

        private void UpdateProfileUI(PlayerData player)
        {
            if (player == null) return;

            if (_lblProfileName != null)
                _lblProfileName.text = player.username;

            bool isGuest = player.isGuest || (CloudAuthManager.Instance != null && !CloudAuthManager.Instance.IsLoggedIn);

            if (_lblProfileStatus != null)
            {
                if (isGuest)
                {
                    _lblProfileStatus.text = "INVITADO";
                    _lblProfileStatus.RemoveFromClassList("profile-status--cloud");
                    _lblProfileStatus.AddToClassList("profile-status--guest");
                }
                else
                {
                    _lblProfileStatus.text = "EN LÍNEA";
                    _lblProfileStatus.RemoveFromClassList("profile-status--guest");
                    _lblProfileStatus.AddToClassList("profile-status--cloud");
                }
            }

            PopulateProfileView(player);

            if (_lblProfileLevel != null)
                _lblProfileLevel.text = $"NV. {player.level}";

            if (_lblProfileCoins != null)
                _lblProfileCoins.text = $"🪙 {player.coins:N0}";

            if (_lblProfileWinrate != null)
                _lblProfileWinrate.text = $"V: {player.gamesWon} | D: {player.gamesLost}";

            // Multijugador: si es invitado puede cambiar de apodo libremente; si está en la nube, queda bloqueado a su cuenta.
            if (_groupMultiplayerGuest != null)
                _groupMultiplayerGuest.style.display = isGuest ? DisplayStyle.Flex : DisplayStyle.None;
            if (_groupMultiplayerLogged != null)
                _groupMultiplayerLogged.style.display = isGuest ? DisplayStyle.None : DisplayStyle.Flex;

            if (isGuest)
            {
                if (_inputNickname != null && _inputNickname.value != player.username)
                {
                    _inputNickname.SetValueWithoutNotify(player.username);
                }
            }
            else
            {
                if (_lblMultiplayer != null)
                {
                    _lblMultiplayer.text = player.username;
                }
            }
        }

        private static void EnsureAuthManager()
        {
            if (CloudAuthManager.Instance != null) return;
            var go = new GameObject("CloudAuthManager");
            go.AddComponent<CloudAuthManager>();
        }
    }
}
