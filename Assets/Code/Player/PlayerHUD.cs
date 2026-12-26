using System;
using System.Linq;
using Code.GameLogic;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.UIElements;
using Button = UnityEngine.UIElements.Button;
using Code.Scripts.Audio;
using Code.Domain;
using Code.UI;

namespace Code.Player
{
    public class PlayerHUD : MonoBehaviour
    {
        public static PlayerHUD Instance { get; private set; }
        
        [Header("Legacy UI References")]
        // Se removieron las referencias al Canvas viejo (pauseMenu, currentTurn, currentScore, etc)

        [Header("UI Toolkit References")]
        private UIDocument _uiDocument;
        private VisualElement _root;
        private Label _scoreLabel;
        private Label _teamLabel;
        private Label _turnLabel;
        private Label _envidoStakeLabel;
        private VisualElement _waitingIndicator;
        private Label _waitingLabel;
        private VisualElement _t1DotsContainer;
        private VisualElement _t2DotsContainer;
        private Button _envidoButton;
        private Button _trucoButton;
        private Button _florButton;
        private Button _aleyButton;
        private Button _pauseButton;

        [Header("Response Buttons")]
        private VisualElement _responseBar;
        private Label _responseTitleLabel;
        private Button _acceptButton;
        private Button _declineButton;
        private Button _envidoFirstButton;
        private Button _moreButton;

        [Header("Slider Elements")]
        private VisualElement _sliderContainer;
        private SliderInt _stonesSlider;
        private Label _sliderLabel;
        
        [Header("Hierarchy & Pause")]
        private VisualElement _hierarchyModal;
        private Button _closeHierarchyButton;
        private VisualElement _pauseModal;
        private Button _resumeButton;
        private Button _quitButton;
        
        private VisualElement _quitConfirmModal;
        private Button _confirmYesButton;
        private Button _confirmNoButton;
        private Button _infoButton;
        private Button _cameraButton;

        public int CurrentSliderValue => _stonesSlider != null ? _stonesSlider.value : 0;

        [Header("Card Action Menu")]
        private VisualElement _cardActionMenu;
        private Button _cardPlayBtn;
        private Button _cardBurnBtn;
        private Button _cardCancelBtn;

        // Botón "mirar las cartas" (sólo móvil; en PC son las teclas W/S)
        private Button _lookButton;
        private Label _lookButtonLabel;

        // Modal de fin de partida multiplayer (revancha / salir)
        private VisualElement _matchEndModal;
        private Label _matchEndTitle;
        private Label _matchEndStatus;
        private Button _matchEndRematchBtn;
        private Button _matchEndExitBtn;

        // Nuevos elementos dinámicos: reloj anti-AFK, Irse al mazo e historial de mano
        private Button _foldButton;
        private Label _turnTimerLabel;
        private Label _handStatusLabel;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            
            DontDestroyOnLoad(gameObject);
        }

        private void OnEnable()
        {
            InitializeUI();

            GameManager.OnTurnStarted += HandleTurnStarted;
            GameManager.OnScoreChanged += UpdateScore;
            TrucoEvents.OnNotificationMessage += NotifyEvent;
            TrucoEvents.OnScoresUpdated += UpdateScore;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "GameScene")
            {
                InitializeUI();
                RefreshTeamLabel();
                
                if (GameManager.Instance != null && GameManager.Instance.teams.Count >= 2)
                {
                    UpdateScore(GameManager.Instance.teams[0].teamScore, GameManager.Instance.teams[1].teamScore);
                }
            }
        }

        private void Start()
        {
            RefreshTeamLabel();
            if (GameManager.Instance != null && GameManager.Instance.teams.Count >= 2)
            {
                UpdateScore(GameManager.Instance.teams[0].teamScore, GameManager.Instance.teams[1].teamScore);
            }
        }

        private Label _notificationLabel;

        public void NotifyEvent(string message, float duration = 3f)
        {
            NotifyEventLocal(message, duration);

            // Host-side game events are mirrored to every client so they see
            // announcements, trick results and hand resolutions too.
            if (Mirror.NetworkServer.active)
            {
                var netMgr = Mirror.NetworkManager.singleton as MyNetworkingManager;
                netMgr?.BroadcastHudEvent(message, duration);
            }
        }

        /// <summary>Display-only variant; used by the network mirror to avoid re-broadcast loops.</summary>
        public void NotifyEventLocal(string message, float duration = 3f)
        {
            if (_notificationLabel == null)
            {
                _notificationLabel = _root?.Q<Label>("notification-label");
                if (_notificationLabel == null)
                {
                    Debug.LogError("[PlayerHUD] Could not find notification-label in UI Root.");
                    return;
                }
            }

            _notificationLabel.text = message;
            _notificationLabel.AddToClassList("visible");

            // Auto-hide after duration
            CancelInvoke("HideNotification");
            Invoke("HideNotification", duration);
        }

        private void HideNotification()
        {
            if (_notificationLabel != null)
                _notificationLabel.RemoveFromClassList("visible");
        }

        private void Update()
        {
            if (_cardActionMenu == null) return;
            
            bool shouldShow = false;
            
            if (Application.isMobilePlatform)
            {
                var allPlayers = FindObjectsByType<PlayerLocal>(FindObjectsSortMode.None);
                var playerLocal = allPlayers.FirstOrDefault(p => p.isLocalPlayer && p.gameObject.activeInHierarchy);
                if (playerLocal != null && playerLocal.selectedCardInteraction != null)
                {
                    shouldShow = true;
                }
            }
            
            _cardActionMenu.style.display = shouldShow ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void OnCardPlayClicked()
        {
            var allPlayers = FindObjectsByType<PlayerLocal>(FindObjectsSortMode.None);
            var playerLocal = allPlayers.FirstOrDefault(p => p.isLocalPlayer && p.gameObject.activeInHierarchy);
            if (playerLocal != null && playerLocal.selectedCardInteraction != null)
            {
                playerLocal.selectedCardInteraction.PlayCardToTable(false);
                playerLocal.selectedCardInteraction = null;
            }
        }

        private void OnCardBurnClicked()
        {
            var allPlayers = FindObjectsByType<PlayerLocal>(FindObjectsSortMode.None);
            var playerLocal = allPlayers.FirstOrDefault(p => p.isLocalPlayer && p.gameObject.activeInHierarchy);
            if (playerLocal != null && playerLocal.selectedCardInteraction != null)
            {
                playerLocal.selectedCardInteraction.PlayCardToTable(true);
                playerLocal.selectedCardInteraction = null;
            }
        }

        private void OnCardCancelClicked()
        {
            var allPlayers = FindObjectsByType<PlayerLocal>(FindObjectsSortMode.None);
            var playerLocal = allPlayers.FirstOrDefault(p => p.isLocalPlayer && p.gameObject.activeInHierarchy);
            if (playerLocal != null && playerLocal.selectedCardInteraction != null)
            {
                playerLocal.selectedCardInteraction.Deselect();
                playerLocal.selectedCardInteraction = null;
            }
        }

        private void InitializeUI()
        {
            _uiDocument = GetComponent<UIDocument>();
            if (_uiDocument == null) _uiDocument = GetComponentInChildren<UIDocument>();

            if (_uiDocument == null) return;

            _root = _uiDocument.rootVisualElement;
            if (_root == null) return;

            _scoreLabel = _root.Q<Label>("score-label");
            _teamLabel = _root.Q<Label>("team-label");
            _turnLabel = _root.Q<Label>("turn-label");
            var turnIndicator = _root.Q<VisualElement>("hud-turn-indicator");
            if (turnIndicator != null) turnIndicator.style.display = DisplayStyle.None;
            if (_turnLabel != null) _turnLabel.style.display = DisplayStyle.None;

            // Indicador de puntos de envido en juego: integrado en el banner central
            _envidoStakeLabel = _root.Q<Label>("envido-stake-label");
            if (_envidoStakeLabel != null) _envidoStakeLabel.style.display = DisplayStyle.None;

            // Indicador de "Esperando respuesta / Pensando" ante cantos
            _waitingIndicator = _root.Q<VisualElement>("hud-waiting-indicator");
            _waitingLabel = _root.Q<Label>("waiting-label");
            if (_waitingIndicator != null) _waitingIndicator.style.display = DisplayStyle.None;
            
            // Tricks dots
            _t1DotsContainer = _root.Q<VisualElement>("t1-dots");
            _t2DotsContainer = _root.Q<VisualElement>("t2-dots");

            // Notification Label (assuming it exists or creating a fallback)
            _notificationLabel = _root.Q<Label>("notification-label");
            if (_notificationLabel == null)
            {
                // Si no existe en el UXML, lo buscamos por un nombre genérico o lo ignoramos
                _notificationLabel = _root.Q<Label>("event-label");
            }

            if (_notificationLabel != null) _notificationLabel.text = "";

            UpdateLocalPlayerTeam();

            _aleyButton = _root.Q<Button>("aley-button");
            _envidoButton = _root.Q<Button>("envido-button");
            _trucoButton = _root.Q<Button>("truco-button");
            _florButton = _root.Q<Button>("flor-button");
            _pauseButton = _root.Q<Button>("pause-button");

            // Response Buttons
            _responseBar = _root.Q<VisualElement>("hud-response-bar");
            _responseTitleLabel = _root.Q<Label>("response-title-label");
            _acceptButton = _root.Q<Button>("accept-button");
            _declineButton = _root.Q<Button>("decline-button");
            _envidoFirstButton = _root.Q<Button>("envido-first-button");
            _moreButton = _root.Q<Button>("more-button");

            // Slider Elements
            _sliderContainer = _root.Q<VisualElement>("hud-slider-container");
            _stonesSlider = _root.Q<SliderInt>("stones-slider");
            _sliderLabel = _root.Q<Label>("slider-value-label");

            if (_stonesSlider != null)
            {
                _stonesSlider.UnregisterValueChangedCallback(OnStonesSliderChanged);
                _stonesSlider.RegisterValueChangedCallback(OnStonesSliderChanged);
            }

            // Hierarchy Modal
            _hierarchyModal = _root.Q<VisualElement>("hierarchy-modal");
            _closeHierarchyButton = _root.Q<Button>("close-hierarchy-button");
            SetupButton(_closeHierarchyButton, HideCardHierarchy);

            // Pause Modal
            _pauseModal = _root.Q<VisualElement>("pause-modal");
            _resumeButton = _root.Q<Button>("resume-button");
            _quitButton = _root.Q<Button>("quit-button");
            SetupButton(_resumeButton, TogglePauseMenu);
            SetupButton(_quitButton, ShowQuitConfirm);

            // Quit Confirm Modal
            _quitConfirmModal = _root.Q<VisualElement>("quit-confirm-modal");
            _confirmYesButton = _root.Q<Button>("confirm-yes-button");
            _confirmNoButton = _root.Q<Button>("confirm-no-button");
            SetupButton(_confirmYesButton, ConfirmQuitGame);
            SetupButton(_confirmNoButton, CancelQuit);

            // Info Button (to open Hierarchy)
            _infoButton = _root.Q<Button>("info-button");
            SetupButton(_infoButton, ShowCardHierarchy);

            // Camera Button
            _cameraButton = _root.Q<Button>("camera-button");
            SetupButton(_cameraButton, ToggleCamera);

            // Look Button (mirar cartas / mesa): en PC ya están las teclas W/S
            _lookButton = _root.Q<Button>("look-button");
            _lookButtonLabel = _root.Q<Label>("look-button-label");
            SetupButton(_lookButton, ToggleHandView);
            if (_lookButton != null)
                _lookButton.style.display = Application.isMobilePlatform ? DisplayStyle.Flex : DisplayStyle.None;

            // Match End Modal (multiplayer)
            _matchEndModal = _root.Q<VisualElement>("match-end-modal");
            _matchEndTitle = _root.Q<Label>("match-end-title");
            _matchEndStatus = _root.Q<Label>("match-end-status");
            _matchEndRematchBtn = _root.Q<Button>("match-end-rematch-button");
            _matchEndExitBtn = _root.Q<Button>("match-end-exit-button");
            SetupButton(_matchEndRematchBtn, OnRematchClicked);
            SetupButton(_matchEndExitBtn, ConfirmQuitGame);
            // El HUD sobrevive a la recarga de escena de la revancha: arrancar limpio
            _matchEndModal?.RemoveFromClassList("visible");
            _matchEndRematchBtn?.SetEnabled(true);

            // Card Action Menu
            _cardActionMenu = _root.Q<VisualElement>("card-action-menu");
            _cardPlayBtn = _root.Q<Button>("card-play-btn");
            _cardBurnBtn = _root.Q<Button>("card-burn-btn");
            _cardCancelBtn = _root.Q<Button>("card-cancel-btn");

            SetupButton(_cardPlayBtn, OnCardPlayClicked);
            SetupButton(_cardBurnBtn, OnCardBurnClicked);
            SetupButton(_cardCancelBtn, OnCardCancelClicked);

            // 2. Suscribirse a los eventos de los botones
            SetupButton(_aleyButton, OnALeyClicked);
            SetupButton(_envidoButton, OnEnvidoClicked);
            SetupButton(_trucoButton, OnTrucoClicked);
            SetupButton(_florButton, OnFlorClicked);
            SetupButton(_pauseButton, OnPauseClicked);

            SetupButton(_acceptButton, OnAcceptClicked);
            SetupButton(_declineButton, OnDeclineClicked);
            SetupButton(_envidoFirstButton, OnEnvidoFirstClicked);
            SetupButton(_moreButton, OnMoreClicked);

            // Ocultar los botones inicialmente
            SetupDynamicMatchElements();
            SetActionsVisible(false);
            ShowResponseButtons(false);
        }

        private void SetupDynamicMatchElements()
        {
            if (_root == null) return;

            // 1. Botón "IRSE AL MAZO" junto a los botones de canto
            _foldButton = _root.Q<Button>("fold-button");
            if (_foldButton == null && _trucoButton != null && _trucoButton.parent != null)
            {
                _foldButton = new Button { name = "fold-button", text = "IRSE AL MAZO" };
                _foldButton.style.backgroundColor = new Color(0.55f, 0.16f, 0.16f, 0.95f);
                _foldButton.style.color = Color.white;
                _foldButton.style.fontSize = 14;
                _foldButton.style.unityFontStyleAndWeight = FontStyle.Bold;
                _foldButton.style.paddingLeft = 12;
                _foldButton.style.paddingRight = 12;
                _foldButton.style.paddingTop = 8;
                _foldButton.style.paddingBottom = 8;
                _foldButton.style.marginLeft = 6;
                _foldButton.style.borderTopLeftRadius = 8;
                _foldButton.style.borderTopRightRadius = 8;
                _foldButton.style.borderBottomLeftRadius = 8;
                _foldButton.style.borderBottomRightRadius = 8;
                _trucoButton.parent.Add(_foldButton);
            }
            SetupButton(_foldButton, OnFoldClicked);
            SetButtonVisible(_foldButton, false);

            // 2. Reloj anti-AFK discreto (arriba centro)
            _turnTimerLabel = _root.Q<Label>("turn-timer-label");
            if (_turnTimerLabel == null)
            {
                _turnTimerLabel = new Label { name = "turn-timer-label", text = "" };
                _turnTimerLabel.style.position = Position.Absolute;
                _turnTimerLabel.style.top = 14;
                _turnTimerLabel.style.right = 18;
                _turnTimerLabel.style.fontSize = 20;
                _turnTimerLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                _turnTimerLabel.style.color = new Color(1f, 0.92f, 0.55f, 1f);
                _turnTimerLabel.style.backgroundColor = new Color(0.08f, 0.06f, 0.05f, 0.78f);
                _turnTimerLabel.style.paddingLeft = 12;
                _turnTimerLabel.style.paddingRight = 12;
                _turnTimerLabel.style.paddingTop = 4;
                _turnTimerLabel.style.paddingBottom = 4;
                _turnTimerLabel.style.borderTopLeftRadius = 8;
                _turnTimerLabel.style.borderTopRightRadius = 8;
                _turnTimerLabel.style.borderBottomLeftRadius = 8;
                _turnTimerLabel.style.borderBottomRightRadius = 8;
                _turnTimerLabel.pickingMode = PickingMode.Ignore;
                _root.Add(_turnTimerLabel);
            }
            _turnTimerLabel.style.display = DisplayStyle.None;

            // 3. Strip de historial de mano (Mano, Truco, Envido, Flor)
            _handStatusLabel = _root.Q<Label>("hand-status-label");
            if (_handStatusLabel == null)
            {
                _handStatusLabel = new Label { name = "hand-status-label", text = "" };
                _handStatusLabel.style.position = Position.Absolute;
                _handStatusLabel.style.top = 72;
                _handStatusLabel.style.left = 16;
                _handStatusLabel.style.fontSize = 13;
                _handStatusLabel.style.color = new Color(0.95f, 0.90f, 0.76f, 0.95f);
                _handStatusLabel.style.backgroundColor = new Color(0.08f, 0.06f, 0.05f, 0.65f);
                _handStatusLabel.style.paddingLeft = 10;
                _handStatusLabel.style.paddingRight = 10;
                _handStatusLabel.style.paddingTop = 4;
                _handStatusLabel.style.paddingBottom = 4;
                _handStatusLabel.style.borderTopLeftRadius = 6;
                _handStatusLabel.style.borderTopRightRadius = 6;
                _handStatusLabel.style.borderBottomLeftRadius = 6;
                _handStatusLabel.style.borderBottomRightRadius = 6;
                _handStatusLabel.pickingMode = PickingMode.Ignore;
                _root.Add(_handStatusLabel);
            }
            _handStatusLabel.style.display = DisplayStyle.None;
        }

        private void OnFoldClicked()
        {
            if (GameManager.Instance != null && (GameManager.Instance.isAnnouncementPending || GameManager.Instance.isHandResolved))
                return;

            var localPl = GameManager.Instance != null ? GameManager.Instance.GetLocalHumanPlayer() : null;
            if (localPl == null || localPl.player == null || !localPl.player.canPlayCard) return;

            SetButtonVisible(_foldButton, false);

            if (NetworkClient.active && !NetworkServer.active)
            {
                localPl.GetComponent<Code.Networking.PlayerNetworkSync>()?.CmdFoldHand();
                return;
            }

            GameManager.Instance?.FoldHand(localPl.gameObject);
        }

        public void UpdateTurnTimer(int secondsRemaining)
        {
            if (_turnTimerLabel == null) return;
            if (secondsRemaining < 0)
            {
                _turnTimerLabel.style.display = DisplayStyle.None;
                return;
            }

            _turnTimerLabel.style.display = DisplayStyle.Flex;
            _turnTimerLabel.text = $"{secondsRemaining}s";
            _turnTimerLabel.style.color = secondsRemaining <= 5
                ? new Color(1f, 0.32f, 0.28f, 1f)
                : new Color(1f, 0.92f, 0.55f, 1f);
        }

        public void UpdateHandStatusStrip(string manoName, string trucoLabel, string trucoOwner, int envidoPoints, bool florActive)
        {
            if (_handStatusLabel == null) return;

            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(manoName)) parts.Add($"MANO: {manoName.ToUpper()}");
            if (!string.IsNullOrEmpty(trucoLabel))
            {
                string trucoText = string.IsNullOrEmpty(trucoOwner) ? trucoLabel : $"{trucoLabel} ({trucoOwner.ToUpper()})";
                parts.Add(trucoText);
            }
            if (envidoPoints > 0) parts.Add($"ENVIDO: {envidoPoints} PTS");
            if (florActive) parts.Add("FLOR ACTIVA");

            if (parts.Count == 0)
            {
                _handStatusLabel.style.display = DisplayStyle.None;
                return;
            }

            _handStatusLabel.text = string.Join(" | ", parts);
            _handStatusLabel.style.display = DisplayStyle.Flex;
        }

        private void OnDisable()
        {
            CleanupButton(_aleyButton, OnALeyClicked);
            CleanupButton(_envidoButton, OnEnvidoClicked);
            CleanupButton(_trucoButton, OnTrucoClicked);
            CleanupButton(_florButton, OnFlorClicked);
            CleanupButton(_pauseButton, OnPauseClicked);

            CleanupButton(_acceptButton, OnAcceptClicked);
            CleanupButton(_declineButton, OnDeclineClicked);
            CleanupButton(_envidoFirstButton, OnEnvidoFirstClicked);
            CleanupButton(_moreButton, OnMoreClicked);
            
            CleanupButton(_closeHierarchyButton, HideCardHierarchy);
            CleanupButton(_resumeButton, TogglePauseMenu);
            CleanupButton(_quitButton, ShowQuitConfirm);
            CleanupButton(_confirmYesButton, ConfirmQuitGame);
            CleanupButton(_confirmNoButton, CancelQuit);
            CleanupButton(_lookButton, ToggleHandView);
            CleanupButton(_matchEndRematchBtn, OnRematchClicked);
            CleanupButton(_matchEndExitBtn, ConfirmQuitGame);
            CleanupButton(_infoButton, ShowCardHierarchy);
            CleanupButton(_cameraButton, ToggleCamera);

            CleanupButton(_cardPlayBtn, OnCardPlayClicked);
            CleanupButton(_cardBurnBtn, OnCardBurnClicked);
            CleanupButton(_cardCancelBtn, OnCardCancelClicked);
            CleanupButton(_foldButton, OnFoldClicked);
            _stonesSlider?.UnregisterValueChangedCallback(OnStonesSliderChanged);

            GameManager.OnTurnStarted -= HandleTurnStarted;
            GameManager.OnScoreChanged -= UpdateScore;
            TrucoEvents.OnNotificationMessage -= NotifyEvent;
            TrucoEvents.OnScoresUpdated -= UpdateScore;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnStonesSliderChanged(ChangeEvent<int> evt)
        {
            if (_sliderLabel != null) _sliderLabel.text = $"+{evt.newValue} {(evt.newValue == 1 ? "PIEDRA" : "PIEDRAS")}";
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySFX("slider_tick_pop");
            }
        }

        private void HandleTurnStarted(int index, GameObject occupant)
        {
            UpdateLocalPlayerTeam();
            var localPlayer = occupant.GetComponent<PlayerLocal>();
            string playerName = "Unknown";

            if (localPlayer != null && localPlayer.player != null) playerName = localPlayer.player.playerName;
            else if (occupant.GetComponent<NPCPlayer>() != null) playerName = occupant.GetComponent<NPCPlayer>().playerName;
            else playerName = occupant.name;

            // En multiplayer todos los jugadores llevan PlayerLocal: hay que chequear
            // isLocalPlayer, no la mera presencia del componente.
            bool isMyTurn = localPlayer != null && localPlayer.isLocalPlayer;

            ShowWaitingResponse(false);
            UpdateTurnState(isMyTurn, playerName);

            // Mostrar aviso visual local del turno (no usar NotifyEvent para no reenviar
            // "¡TU TURNO!" del host a los clientes remotos; los clientes reciben su turno en RpcSetTurn).
            if (isMyTurn)
            {
                NotifyEventLocal("¡TU TURNO!", 2.2f);
            }
            else
            {
                NotifyEventLocal($"TURNO DE: {playerName.ToUpper()}", 2.2f);
            }
        }

        public void UpdateScore(int team1, int team2)
        {
            UpdateScore(team1, team2, 0, 0);
        }

        public void UpdateScore(int team1, int team2, int roundsTeam1, int roundsTeam2)
        {
            if (_scoreLabel != null)
            {
                _scoreLabel.text = $"{team1} | {team2}";
                JuicyUIHelper.Bump(_scoreLabel, 1.20f, 0.22f);
            }
            
            UpdateDots(_t1DotsContainer, roundsTeam1);
            UpdateDots(_t2DotsContainer, roundsTeam2);
        }

        private void UpdateDots(VisualElement container, int score)
        {
            if (container == null) return;
            
            int index = 0;
            foreach (var child in container.Children())
            {
                if (index < score) child.AddToClassList("filled");
                else child.RemoveFromClassList("filled");
                index++;
            }
        }

        /// <summary>Shows/hides the "envido points at stake" indicator (top center).</summary>
        public void ShowEnvidoStake(bool visible, int points = 0)
        {
            if (_envidoStakeLabel == null) return;
            _envidoStakeLabel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (visible)
            {
                _envidoStakeLabel.text = $"ENVIDO: {points} PTS";
                JuicyUIHelper.Bump(_envidoStakeLabel, 1.25f, 0.24f);
            }
        }

        public void UpdateTurnState(bool isYourTurn, string playerName = "")
        {
            var turnIndicator = _root?.Q<VisualElement>("hud-turn-indicator");
            if (turnIndicator != null)
            {
                turnIndicator.style.display = isYourTurn ? DisplayStyle.Flex : DisplayStyle.None;
                if (isYourTurn)
                {
                    JuicyUIHelper.Bump(turnIndicator, 1.15f, 0.22f);
                }
            }

            if (_turnLabel != null)
            {
                _turnLabel.style.display = isYourTurn ? DisplayStyle.Flex : DisplayStyle.None;
                if (isYourTurn)
                {
                    _turnLabel.text = "¡TU TURNO!";
                }
            }

            RefreshActionButtons(isYourTurn);
        }

        public void RefreshActionButtons(bool canPlay)
        {
            if (!canPlay)
            {
                SetButtonVisible(_aleyButton, false);
                SetButtonVisible(_envidoButton, false);
                SetButtonVisible(_trucoButton, false);
                SetButtonVisible(_florButton, false);
                SetButtonVisible(_foldButton, false);
                return;
            }

            bool announcementPending = GameManager.Instance != null && GameManager.Instance.isAnnouncementPending;
            SetButtonVisible(_foldButton, !announcementPending);

            // Restricción: Solo se puede cantar en la primera ronda (Round 0)
            bool isFirstRound = GameManager.Instance != null && GameManager.Instance.round == 0;
            var announceManager = FindAnyObjectByType<AnnouncementManager>();

            // Flor solo si el jugador realmente la tiene Y es la primera ronda Y no se cantó
            var allPlayers = FindObjectsByType<PlayerLocal>(FindObjectsSortMode.None);
            var playerLocal = allPlayers.FirstOrDefault(p => p.isLocalPlayer && p.gameObject.activeInHierarchy);
            bool hasFlor = playerLocal != null && playerLocal.player != null && playerLocal.player.haveFlower;

            // Lógica para visibilidad de botones durante tu turno
            bool isALeyPending = announceManager != null && announceManager._announceState == AnnounceState.ALey;
            SetButtonVisible(_aleyButton, isFirstRound && (!WasCalled(AnnounceState.ALey) || isALeyPending));

            // El botón queda siempre habilitado: al pulsarlo, AnnouncementManager notifica
            // por qué no se puede cantar ("NO TIENES ENVIDO"). Con flor propia el envido
            // sigue disponible pero QUEMA la flor (deja de valer). Con una flor YA
            // CANTADA (info pública) el envido directamente no existe.
            bool showEnvido = isFirstRound && !WasCalled(AnnounceState.Envido) && !WasCalled(AnnounceState.Flor);
            SetButtonVisible(_envidoButton, showEnvido);
            if (showEnvido && _envidoButton != null)
            {
                _envidoButton.SetEnabled(true);
                var envidoLabel = _envidoButton.Q<Label>();
                if (envidoLabel != null)
                {
                    envidoLabel.text = hasFlor ? "ENVIDO\n(QUEMAR)" : "ENVIDO";
                    if (hasFlor)
                    {
                        envidoLabel.AddToClassList("hud-btn__text--small");
                        envidoLabel.AddToClassList("hud-btn__text--multiline");
                    }
                    else
                    {
                        envidoLabel.RemoveFromClassList("hud-btn__text--small");
                        envidoLabel.RemoveFromClassList("hud-btn__text--multiline");
                    }
                }
            }

            // Lógica para visibilidad de Truco (puede llamarse en cualquier ronda si tienes el 'quiro')
            int myTeamIndex = (playerLocal != null && playerLocal.player != null && playerLocal.player.team != null) 
                ? (GameManager.Instance.teams.IndexOf(playerLocal.player.team) + 1) : 0;
            
            bool wasTrucoCalled = WasCalled(AnnounceState.Truco);
            bool hasQuiro = wasTrucoCalled && GameManager.Instance.lastTrucoTeamIndex != 0 && GameManager.Instance.lastTrucoTeamIndex != myTeamIndex;
            
            // Si el Truco ya llegó al límite (Vale Partida / Nivel 4), no se puede subir más
            var trucoAnnounce = announceManager != null ? announceManager.GetComponentInChildren<Code.GameLogic.Announcement.TrucoAnnouncement>() : null;
            bool isMaxTruco = trucoAnnounce != null && trucoAnnounce.acceptAmount >= 3;

            bool canCallTruco = !wasTrucoCalled || (hasQuiro && !isMaxTruco);
            SetButtonVisible(_trucoButton, canCallTruco);

            if (canCallTruco && _trucoButton != null)
            {
                // Actualizar texto del botón según el nivel actual
                int currentLevel = (trucoAnnounce != null) ? trucoAnnounce.acceptAmount : 0;
                string trucoText = currentLevel switch
                {
                    1 => "RETRUCO",
                    2 => "VALE 9",
                    3 => "VALE PARTIDA",
                    _ => "TRUCO"
                };
                if (!wasTrucoCalled) trucoText = "TRUCO";
                
                var trucoLabel = _trucoButton.Q<Label>();
                if (trucoLabel != null)
                {
                    trucoLabel.text = trucoText;
                    if (trucoText.Length > 8) trucoLabel.AddToClassList("hud-btn__text--small");
                    else trucoLabel.RemoveFromClassList("hud-btn__text--small");
                }
            }

            // FLOR: visible mientras tengas flor sin cantar. Si un rival ya cantó la suya,
            // el botón pasa a "FLOR (ENVIDO)" — contestás su flor con la tuya y la
            // contraflor se resuelve sola al cerrar la mano.
            bool localSangFlor = announceManager != null && announceManager.LocalFlorSung;
            bool florSungByRival = WasCalled(AnnounceState.Flor) && !localSangFlor;
            bool showFlor = hasFlor && isFirstRound && !localSangFlor;
            SetButtonVisible(_florButton, showFlor);
            if (showFlor && _florButton != null)
            {
                var florLabel = _florButton.Q<Label>();
                if (florLabel != null)
                {
                    florLabel.text = florSungByRival ? "FLOR\n(ENVIDO)" : "FLOR";
                    if (florSungByRival)
                    {
                        florLabel.AddToClassList("hud-btn__text--small");
                        florLabel.AddToClassList("hud-btn__text--multiline");
                    }
                    else
                    {
                        florLabel.RemoveFromClassList("hud-btn__text--small");
                        florLabel.RemoveFromClassList("hud-btn__text--multiline");
                    }
                }
            }

            bool WasCalled(AnnounceState state)
            {
                if (announceManager == null) return false;
                return announceManager.WasAnnouncementCalledThisHand(state);
            }
        }
        public void ShowResponseButtons(bool visible, string acceptText = "QUIERO", string declineText = "NO QUIERO", bool showMore = false, bool showSlider = false, string title = "", bool disableAccept = false, bool showDecline = true, string moreText = "RE-ENVIDAR", bool showEnvidoFirst = false)
        {
            if (_responseBar != null)
            {
                if (visible)
                {
                    JuicyUIHelper.PopIn(_responseBar, 0.2f, 0.9f);
                }
                else
                {
                    JuicyUIHelper.KillTweens(_responseBar);
                    _responseBar.style.display = DisplayStyle.None;
                }
            }

            if (visible)
            {
                ShowWaitingResponse(false);
                if (_acceptButton != null)
                {
                    var acceptLabel = _acceptButton.Q<Label>();
                    if (acceptLabel != null)
                    {
                        acceptLabel.text = acceptText;
                        if (acceptText.Length > 10) acceptLabel.AddToClassList("hud-btn__text--small");
                        else acceptLabel.RemoveFromClassList("hud-btn__text--small");
                    }
                    _acceptButton.SetEnabled(!disableAccept);
                }
                if (_declineButton != null)
                {
                    var declineLabel = _declineButton.Q<Label>();
                    if (declineLabel != null)
                    {
                        declineLabel.text = declineText;
                        if (declineText.Length > 10) declineLabel.AddToClassList("hud-btn__text--small");
                        else declineLabel.RemoveFromClassList("hud-btn__text--small");
                    }
                    _declineButton.style.display = showDecline ? DisplayStyle.Flex : DisplayStyle.None;
                }
                if (_envidoFirstButton != null)
                {
                    _envidoFirstButton.style.display = showEnvidoFirst ? DisplayStyle.Flex : DisplayStyle.None;
                }
                if (_moreButton != null)
                {
                    var moreLabel = _moreButton.Q<Label>();
                    if (moreLabel != null)
                    {
                        moreLabel.text = moreText;
                        if (moreText.Length > 10) moreLabel.AddToClassList("hud-btn__text--small");
                        else moreLabel.RemoveFromClassList("hud-btn__text--small");
                    }
                    _moreButton.style.display = showMore ? DisplayStyle.Flex : DisplayStyle.None;
                }
                
                if (_sliderContainer != null) _sliderContainer.style.display = showSlider ? DisplayStyle.Flex : DisplayStyle.None;

                if (_responseTitleLabel != null)
                {
                    if (string.IsNullOrEmpty(title))
                    {
                        _responseTitleLabel.style.display = DisplayStyle.None;
                    }
                    else
                    {
                        _responseTitleLabel.text = title.ToUpper();
                        _responseTitleLabel.style.display = DisplayStyle.Flex;
                    }
                }

                // Hide normal action buttons when responding (EXCEPT for A Ley which allows both)
                var announceManager = FindAnyObjectByType<AnnouncementManager>();
                if (announceManager != null && announceManager._announceState != AnnounceState.ALey)
                {
                    SetActionsVisible(false);

                    // Flor anula envido: si tenés flor, el botón FLOR sigue disponible
                    // como respuesta al envido del rival.
                    if (announceManager._announceState == AnnounceState.Envido)
                    {
                        var allP = FindObjectsByType<PlayerLocal>(FindObjectsSortMode.None);
                        var pl = allP.FirstOrDefault(p => p.isLocalPlayer && p.gameObject.activeInHierarchy);
                        if (pl != null && pl.player != null && pl.player.haveFlower)
                            SetButtonVisible(_florButton, true);
                    }
                }
                else
                {
                    // For A Ley, ensure Envido is visible if it hasn't been called
                    RefreshActionButtons(true);
                }
            }
        }

        public void ShowWaitingResponse(bool visible, string responderName = "", bool isTeammate = false)
        {
            if (_waitingIndicator == null || _waitingLabel == null) return;

            if (!visible)
            {
                _waitingIndicator.style.display = DisplayStyle.None;
                return;
            }

            string text;
            if (isTeammate)
            {
                text = string.IsNullOrEmpty(responderName)
                    ? "COMPAÑERO PENSANDO..."
                    : $"{responderName.ToUpper()} PENSANDO...";
            }
            else
            {
                text = string.IsNullOrEmpty(responderName)
                    ? "ESPERANDO RIVAL..."
                    : $"{responderName.ToUpper()} PENSANDO...";
            }

            _waitingLabel.text = text;
            _waitingIndicator.style.display = DisplayStyle.Flex;
            JuicyUIHelper.Bump(_waitingIndicator, 1.15f, 0.2f);
        }

        private void SetButtonVisible(Button button, bool visible)
        {
            if (button != null)
            {
                button.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void SetActionsVisible(bool visible) => RefreshActionButtons(visible);

        // Callbacks de los botones
        
        private void OnALeyClicked()
        {
            global::Code.Core.GameEventManager.EmitAnnounceButtonClicked("ALeyButton");
        }

        private void OnEnvidoClicked()
        {
            global::Code.Core.GameEventManager.EmitAnnounceButtonClicked("EnvidoButton");
        }

        private void OnTrucoClicked()
        {
            global::Code.Core.GameEventManager.EmitAnnounceButtonClicked("TrucoButton");
        }

        private void OnFlorClicked()
        {
            global::Code.Core.GameEventManager.EmitAnnounceButtonClicked("FlorButton");
        }

        private void OnAcceptClicked()
        {
            global::Code.Core.GameEventManager.EmitAcceptButtonClicked();
        }

        private void OnDeclineClicked()
        {
            global::Code.Core.GameEventManager.EmitDeclineButtonClicked();
        }

        private void OnEnvidoFirstClicked()
        {
            global::Code.Core.GameEventManager.EmitEnvidoFirstButtonClicked();
        }

        private void OnMoreClicked()
        {
            global::Code.Core.GameEventManager.EmitMoreButtonClicked();
        }

        private void OnPauseClicked()
        {
            if (PlayerHUD.Instance != null)
            {
                PlayerHUD.Instance.TogglePauseMenu();
            }
            else
            {
                TogglePauseMenu();
            }
        }

        public void TogglePauseMenu()
        {
            if (_pauseModal == null) 
            {
                Debug.LogError("[PlayerHUD] _pauseModal es nulo en TogglePauseMenu.");
                return;
            }
            
            bool isPauseVisible = _pauseModal.ClassListContains("visible");
            bool isConfirmVisible = _quitConfirmModal != null && _quitConfirmModal.ClassListContains("visible");
            bool isPaused = isPauseVisible || isConfirmVisible;


            if (isPaused)
            {
                _pauseModal.RemoveFromClassList("visible");
                if (_quitConfirmModal != null) _quitConfirmModal.RemoveFromClassList("visible");
                if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlaySFX("modal_close_whoosh");
                }
            }
            else
            {
                _pauseModal.AddToClassList("visible");
                if (_quitConfirmModal != null) _quitConfirmModal.RemoveFromClassList("visible");
                if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlaySFX("modal_open_whoosh");
                }
            }
        }

        private void ShowQuitConfirm()
        {
            if (_pauseModal != null) _pauseModal.RemoveFromClassList("visible");
            if (_quitConfirmModal != null) _quitConfirmModal.AddToClassList("visible");
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySFX("modal_open_whoosh");
            }
        }

        private void CancelQuit()
        {
            if (_quitConfirmModal != null) _quitConfirmModal.RemoveFromClassList("visible");
            if (_pauseModal != null) _pauseModal.AddToClassList("visible");
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySFX("modal_open_whoosh");
            }
        }

        private void ConfirmQuitGame()
        {
            Code.Persistence.MatchSessionTracker.ClearSession();

            // Multiplayer: hay que cortar la sesión de Mirror, NO destruir objetos a mano.
            // StopHost/StopClient dispara OnClientDisconnect (MyNetworkingManager), que
            // destruye el HUD, abandona el lobby de Unity Services y carga el MainMenu.
            // Sin esto la conexión y el lobby quedaban vivos: el host nunca se enteraba
            // de que el cliente se fue y el próximo host/join fallaba.
            if (NetworkServer.active)
            {
                NetworkManager.singleton.StopHost();
                return;
            }
            if (NetworkClient.active)
            {
                NetworkManager.singleton.StopClient();
                return;
            }

            // Destruir GameManager si existe para reiniciar la partida la próxima vez
            if (GameManager.Instance != null)
            {
                Destroy(GameManager.Instance.gameObject);
            }

            // Destruir el jugador local (PlayerLocal) si existe
            var localPlayer = FindAnyObjectByType<PlayerLocal>();
            if (localPlayer != null)
            {
                Destroy(localPlayer.gameObject);
            }

            // Destruir el DebugCommands si existe
            var debugCommands = FindAnyObjectByType<DebugCommands>();
            if (debugCommands != null)
            {
                Destroy(debugCommands.gameObject);
            }

            // Destruir también al jugador local / PlayerHUD que tiene DontDestroyOnLoad
            // para que no aparezca el HUD en el MainMenu.
            Destroy(gameObject);

            // Cargar MainMenu
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }

        public void ChangeScoreText()
        {
            if (GameManager.Instance != null && GameManager.Instance.teams.Count >= 2)
            {
                UpdateScore(GameManager.Instance.teams[0].teamScore, GameManager.Instance.teams[1].teamScore);
            }
        }

        public void PauseMenuButton() => TogglePauseMenu();

        public void ChangeCurrentTurnText(bool yourTurn)
        {
            // Handled via events
        }

        public void LeaveNetworkButton() => ConfirmQuitGame();

        private void UpdateLocalPlayerTeam() => RefreshTeamLabel();

        /// <summary>Refresca el marcador con los nombres reales de los equipos
        /// (editables en el lobby 2v2; nombres de los jugadores en 1v1).</summary>
        public void RefreshTeamLabel()
        {
            if (_teamLabel == null) return;

            string t1 = null, t2 = null;
            if (GameManager.Instance != null && GameManager.Instance.teams.Count >= 2)
            {
                t1 = GameManager.Instance.teams[0].teamName;
                t2 = GameManager.Instance.teams[1].teamName;
            }

            // Fallback a los nombres cacheados en PlayerNetworkSync si los del GameManager están vacíos o por defecto
            bool t1Default = string.IsNullOrWhiteSpace(t1) || t1.Equals("Team 1", System.StringComparison.OrdinalIgnoreCase) || t1.Equals("EQUIPO 1", System.StringComparison.OrdinalIgnoreCase);
            bool t2Default = string.IsNullOrWhiteSpace(t2) || t2.Equals("Team 2", System.StringComparison.OrdinalIgnoreCase) || t2.Equals("EQUIPO 2", System.StringComparison.OrdinalIgnoreCase);

            if (t1Default && !string.IsNullOrWhiteSpace(Code.Networking.PlayerNetworkSync.CachedTeam1Name))
            {
                t1 = Code.Networking.PlayerNetworkSync.CachedTeam1Name;
                t1Default = false;
            }

            if (t2Default && !string.IsNullOrWhiteSpace(Code.Networking.PlayerNetworkSync.CachedTeam2Name))
            {
                t2 = Code.Networking.PlayerNetworkSync.CachedTeam2Name;
                t2Default = false;
            }

            // Si aún siguen por defecto y estamos en partida 1v1 (2 jugadores conectados), resolver nombres de los jugadores directamente
            if (t1Default || t2Default)
            {
                var allSyncs = FindObjectsByType<Code.Networking.PlayerNetworkSync>(FindObjectsSortMode.None);
                if (allSyncs != null && allSyncs.Length == 2)
                {
                    var p0 = allSyncs.FirstOrDefault(s => s.teamIndex == 0);
                    var p1 = allSyncs.FirstOrDefault(s => s.teamIndex == 1);
                    if (p0 != null && !string.IsNullOrWhiteSpace(p0.playerName)) t1 = p0.playerName;
                    if (p1 != null && !string.IsNullOrWhiteSpace(p1.playerName)) t2 = p1.playerName;
                }
            }

            if (string.IsNullOrWhiteSpace(t1)) t1 = "EQUIPO 1";
            if (string.IsNullOrWhiteSpace(t2)) t2 = "EQUIPO 2";

            _teamLabel.text = $"{t1.ToUpper()}    -    {t2.ToUpper()}";
            _teamLabel.style.display = DisplayStyle.Flex;
        }

        public void ShowCardHierarchy()
        {
            if (_hierarchyModal != null)
            {
                _hierarchyModal.AddToClassList("visible");
                if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlaySFX("modal_open_whoosh");
                }
            }
        }

        private void HideCardHierarchy()
        {
            if (_hierarchyModal != null)
            {
                _hierarchyModal.RemoveFromClassList("visible");
                if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlaySFX("modal_close_whoosh");
                }
            }
        }

        private void ToggleCamera()
        {
            FindLocalCameraManager()?.ToggleAlternativeCamera();
        }

        private CameraManager FindLocalCameraManager()
        {
            if (NetworkClient.localPlayer != null)
            {
                var camManager = NetworkClient.localPlayer.GetComponentInChildren<CameraManager>(true);
                if (camManager != null) return camManager;
            }

            var camManagers = FindObjectsByType<CameraManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var cm in camManagers)
                if (cm.isLocalPlayer)
                    return cm;
            return null;
        }

        private void ToggleHandView()
        {
            var cm = FindLocalCameraManager();
            if (cm == null) return;
            cm.ToggleHandView();
            // V = mirar las cartas (abajo), ^ = volver a la mesa
            if (_lookButtonLabel != null)
                _lookButtonLabel.text = cm.IsLookingAtHand ? "^" : "V";
        }

        // ─────────────────────── Fin de partida multiplayer ────────────────

        /// <summary>Muestra el modal de revancha. El servidor lo dispara en todos
        /// (host vía GameManager, clientes vía RpcMatchEnded).</summary>
        public void ShowMatchEndModal(string winnerText)
        {
            if (_matchEndModal == null) return;

            if (_matchEndTitle != null) _matchEndTitle.text = winnerText;
            if (_matchEndStatus != null)
                _matchEndStatus.text = NetworkServer.active
                    ? "Sos el host: la revancha arranca para todos."
                    : "La revancha arranca cuando el host la acepte.";

            _matchEndRematchBtn?.SetEnabled(true);
            _matchEndModal.AddToClassList("visible");
        }

        private void OnRematchClicked()
        {
            if (NetworkServer.active)
            {
                // Host: recargar GameScene reinicia el GameManager (y los puntajes)
                // para todos; los player objects de Mirror sobreviven al cambio.
                var netMgr = NetworkManager.singleton as MyNetworkingManager;
                netMgr?.RestartMatch();
                return;
            }

            if (NetworkClient.active)
            {
                // Cliente: avisarle al host que queremos revancha.
                var sync = NetworkClient.localPlayer != null
                    ? NetworkClient.localPlayer.GetComponent<Code.Networking.PlayerNetworkSync>()
                    : null;
                sync?.CmdRequestRematch();

                if (_matchEndStatus != null) _matchEndStatus.text = "Revancha pedida. Esperando al host...";
                _matchEndRematchBtn?.SetEnabled(false);
            }
        }

        private void OnButtonHover(PointerEnterEvent evt)
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySFX("ui_button_hover_pop");
            }
        }

        private void SetupButton(Button button, System.Action onClickAction)
        {
            if (button == null) return;
            
            button.clicked -= onClickAction;
            button.clicked += onClickAction;
            
            button.clicked -= PlayClickSound;
            button.clicked += PlayClickSound;
            
            button.UnregisterCallback<PointerEnterEvent>(OnButtonHover);
            button.RegisterCallback<PointerEnterEvent>(OnButtonHover);

            JuicyUIHelper.EnhanceButton(button);
        }

        private void CleanupButton(Button button, System.Action onClickAction)
        {
            if (button == null) return;
            button.clicked -= onClickAction;
            button.clicked -= PlayClickSound;
            button.UnregisterCallback<PointerEnterEvent>(OnButtonHover);
        }

        private void PlayClickSound()
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySFX("ui_button_click_press");
            }
        }
    }
}
