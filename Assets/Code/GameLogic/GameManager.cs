using System;
using System.Collections.Generic;
using System.Linq;
using Code.Cards;
using Code.Networking;
using Code.Player;
using Mirror;
using Unity.Collections;
using UnityEngine;
using TMPro;
using UnityEngine.Serialization;
using Code.Scripts.Audio;
using Code.Domain;

namespace Code.GameLogic
{
    public class GameManager : MonoBehaviour
    {
        public static event Action<int, GameObject> OnTurnStarted;
        public static event Action<int, int> OnScoreChanged;
        
        // True when this instance is authoritative (singleplayer OR multiplayer server/host)
        public bool isServer => !NetworkClient.active || NetworkServer.active;
        private static GameManager _instance;

        public static GameManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindAnyObjectByType<GameManager>();
                    // Ocultamos el log de error porque es normal que no exista GameManager 
                    // cuando estamos en el Main Menu o durante las transiciones de escena.
                }
                return _instance;
            }
        }

        [Header("Player Settings")]
        public PlayerLocal localPlayer; // Referencia al jugador local (asignada manual o dinámicamente)
        public int defaultLocalSeatIndex = 0; // Índice de la silla donde el jugador local debería empezar

        /// <summary>Devuelve el PlayerLocal que pertenece a esta máquina (filtrando isLocalPlayer en multiplayer).</summary>
        public PlayerLocal GetLocalHumanPlayer()
        {
            if (localPlayer != null && localPlayer.isLocalPlayer)
                return localPlayer;

            var all = FindObjectsByType<PlayerLocal>(FindObjectsSortMode.None);
            foreach (var p in all)
            {
                if (p != null && p.isLocalPlayer)
                {
                    localPlayer = p;
                    return p;
                }
            }
            return null;
        }

        [Header("Prefabs")]
        public GameObject deckPrefab;
        public GameObject playerPrefab;

        public List<PlayerLocal> serverPlayers = new List<PlayerLocal>();
        public List<Code.Player.Player> allPlayers = new List<Code.Player.Player>();

        public int currentPlayerTurn = 0;
        public int playerCount;
        public bool deckIsLocked;

        // Baza actual (0, 1, 2). Es autoritativa del server y los clientes la necesitan
        // para el HUD: "solo se canta en la primera" se evaluaba contra un round que en
        // el cliente valía 0 para siempre, así que Envido/Flor seguían clickeables en la
        // segunda y tercera baza. Se difunde en cada cambio.
        [SerializeField] private int _round;
        public int round
        {
            get => _round;
            set
            {
                if (_round == value) return;
                _round = value;
                if (NetworkServer.active)
                    (NetworkManager.singleton as MyNetworkingManager)?.BroadcastRound(_round);
            }
        }
        public int dealerIndex = 0; // The seat index of the player who is dealing
        public bool devMode;
        public bool isHandResolved = false; // Flag to stop trick resolution if hand already ended

        public bool isGameScene;
        [HideInInspector] public PlayerInput playerInput;
        [SerializeField] private bool _gameSceneStarted = false;
        public List<Team> teams = new List<Team>();
        public bool isAnnouncementPending = false; // Bloquea el flujo del juego para esperar respuesta
        public Code.GameLogic.States.GameStateMachine stateMachine { get; private set; }

        [Header("Match Scorer & Rules Domain")]
        private readonly TrucoMatchScorer _scorer = new TrucoMatchScorer();

        public int maxPoints
        {
            get => _scorer.MaxPoints;
            set => _scorer.MaxPoints = value;
        }

        public int currentHandValue
        {
            get => _scorer.CurrentHandValue;
            set => _scorer.CurrentHandValue = value;
        }

        public int lastTrucoTeamIndex
        {
            get => _scorer.LastTrucoTeamIndex;
            set => _scorer.LastTrucoTeamIndex = value;
        }

        public bool pendingEnvidoResolution
        {
            get => _scorer.PendingEnvidoResolution;
            set => _scorer.PendingEnvidoResolution = value;
        }

        public string pendingEnvidoWinnerTeam
        {
            get => _scorer.PendingEnvidoWinnerTeam;
            set => _scorer.PendingEnvidoWinnerTeam = value;
        }

        public int pendingEnvidoPoints
        {
            get => _scorer.PendingEnvidoPoints;
            set => _scorer.PendingEnvidoPoints = value;
        }

        public int pendingEnvidoScoreTeam1
        {
            get => _scorer.PendingEnvidoScoreTeam1;
            set => _scorer.PendingEnvidoScoreTeam1 = value;
        }

        public int pendingEnvidoScoreTeam2
        {
            get => _scorer.PendingEnvidoScoreTeam2;
            set => _scorer.PendingEnvidoScoreTeam2 = value;
        }

        public List<int> trickWinners => _scorer.TrickWinners;

        [Header("Pacing")]
        [Tooltip("Espera tras cada carta antes de pasar el turno, en mesa de 2.")]
        public float turnDelaySeconds = 2.5f;
        [Tooltip("La misma espera en mesa de 4: una baza tiene el doble de cartas, así que con 2.5s una mano entera se iba a ~40 segundos.")]
        public float turnDelaySeconds4P = 1.2f;
        [Tooltip("Espera tras resolver la baza para leer quién ganó, en mesa de 2.")]
        public float trickResultDelaySeconds = 2.2f;
        [Tooltip("La misma espera en mesa de 4.")]
        public float trickResultDelaySeconds4P = 1.6f;
        [Tooltip("Tiempo máximo por turno de carta en multijugador antes de jugada automática anti-AFK.")]
        public float turnTimeoutSeconds = 30f;
        [Tooltip("Tiempo máximo para responder un canto en multijugador antes de 'No quiero' automático.")]
        public float responseTimeoutSeconds = 25f;

        private Coroutine _actionTimerCoroutine;

        private bool IsFullTable => _totalPlayersCount >= 4;
        public float TurnDelay => IsFullTable ? turnDelaySeconds4P : turnDelaySeconds;
        public float TrickResultDelay => IsFullTable ? trickResultDelaySeconds4P : trickResultDelaySeconds;

        private void Awake()
        {
            Debug.Log($"[GameManager] Awake ejecutado. Escena activa: {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}. Escena de este objeto: {gameObject.scene.name}");
            if (_instance != null && _instance != this)
            {
                Debug.Log("[GameManager] Awake: Se detecto otra instancia. Destruyendo duplicado.");
                Destroy(gameObject);
                return;
            }
            
            _instance = this;

            // In multiplayer, disable NPCs immediately on Awake so they are never visible or active
            if (Mirror.NetworkServer.active || Mirror.NetworkClient.active)
            {
                DisableNpcsForMultiplayer();
            }

            // Cargar configuración elegida en el Menú Principal (12 o 24 puntos)
            maxPoints = Code.UI.MainMenuController.SingleplayerMaxPoints;
            Debug.Log($"[GameManager] Límite de puntos configurado a: {maxPoints}");

            UnityEngine.Random.InitState((int)System.DateTime.Now.Ticks);

            stateMachine = gameObject.AddComponent<Code.GameLogic.States.GameStateMachine>();

            playerInput = new PlayerInput();
            playerInput.Enable();

            teams.Add(new Team("Team 1"));
            teams.Add(new Team("Team 2"));
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }

            if (playerInput != null)
            {
                playerInput.Disable();
                playerInput.Dispose();
            }
        }

        // Las escuchas de TableManager.OnCardPlaced ahora están en PlayerTurnState

        public GameObject[] GetOpponentTeam(GameObject currentPlayer)
        {
            List<GameObject> opponents = new List<GameObject>();
            Team myTeam = null;

            var playerComp = currentPlayer.GetComponent<Code.Player.Player>();
            if (playerComp != null) myTeam = playerComp.team;
            
            if (myTeam == null)
            {
                var npcComp = currentPlayer.GetComponent<NPCPlayer>();
                if (npcComp != null) myTeam = npcComp.team;
            }

            if (myTeam == null) return new GameObject[0];

            // Buscar en NPCs
            foreach (var npc in npcs)
            {
                if (npc != null && npc.team != null && npc.team.teamName != myTeam.teamName)
                {
                    opponents.Add(npc.gameObject);
                }
            }

            // Buscar en jugadores humanos
            var allPlayers = this.allPlayers;
            foreach (var p in allPlayers)
            {
                if (p != null && p.gameObject != currentPlayer && p.team != null && p.team.teamName != myTeam.teamName)
                {
                    opponents.Add(p.gameObject);
                }
            }

            return opponents.ToArray();
        }

        public List<NPCPlayer> npcs = new List<NPCPlayer>();
        private int _totalPlayersCount = 0;
        private bool _isResolvingTrick = false;

        private void Update()
        {
            if (_instance != null && _instance != this) return; // Prevent ghost instances from running

            isGameScene = true;

            // Debug for PlayerHUD presence
            if (Time.frameCount % 300 == 0) // Every ~5 seconds at 60fps
            {
                var hud = FindAnyObjectByType<PlayerHUD>();
                if (hud == null)
                {
                }
            }

            if (_gameSceneStarted) return;

            RunOnlyOnce();
        }

        private void RunOnlyOnce()
        {
            // In multiplayer, pure clients only prepare the local scene (chairs, raycaster):
            // seating, dealing and turns are driven by the server via RPCs/SyncVars.
            if (NetworkClient.active && !NetworkServer.active)
            {
                _gameSceneStarted = true;

                if (Camera.main != null && Camera.main.GetComponent<UnityEngine.EventSystems.PhysicsRaycaster>() == null)
                    Camera.main.gameObject.AddComponent<UnityEngine.EventSystems.PhysicsRaycaster>();

                SeatManager.Instance?.InitializeLayout();
                // The deck visual is the DeckCreator's own GameObject, and the client
                // also needs DeckCreator.Instance to store the vira for envido checks.
                EnsureDeckCreator();
                DisableNpcsForMultiplayer();
                return;
            }

            // Multiplayer host: prepare the scene but let MyNetworkingManager seat the
            // connected players and call StartMultiplayerMatch() once everyone is ready.
            if (NetworkServer.active)
            {
                _gameSceneStarted = true;

                if (Camera.main != null && Camera.main.GetComponent<UnityEngine.EventSystems.PhysicsRaycaster>() == null)
                    Camera.main.gameObject.AddComponent<UnityEngine.EventSystems.PhysicsRaycaster>();

                DisableNpcsForMultiplayer();

                if (SeatManager.Instance == null || SeatManager.Instance.InitializeLayout() == 0)
                {
                    Debug.LogError("[GameManager] CRITICAL: Sin sillas disponibles en multiplayer.");
                    return;
                }

                EnsureDeckCreator();
                return;
            }

            Debug.Log("[GameManager] RunOnlyOnce: Iniciando configuracion de la escena de juego.");

            if (Camera.main != null && Camera.main.GetComponent<UnityEngine.EventSystems.PhysicsRaycaster>() == null)
            {
                Camera.main.gameObject.AddComponent<UnityEngine.EventSystems.PhysicsRaycaster>();
            }

            _gameSceneStarted = true;

            // 1. INICIALIZACIÓN DE SILLAS (CONTROL TOTAL)
            if (SeatManager.Instance != null)
            {
                int chairCount = SeatManager.Instance.InitializeLayout();
                if (chairCount == 0)
                {
                    Debug.LogError("[GameManager] CRITICAL: El SeatManager no pudo encontrar ni crear ninguna silla. Abortando inicio.");
                    return;
                }
            }
            else
            {
                Debug.LogError("[GameManager] CRITICAL: No se encontró SeatManager en la escena.");
                return;
            }
            
            // Ensure only one DeckCreator exists in the scene to prevent Vira or shuffle desyncs
            DeckCreator deckCreator = EnsureDeckCreator();

            localPlayer = FindAnyObjectByType<PlayerLocal>();
            Debug.Log($"[GameManager] localPlayer inicial buscado en escena = {(localPlayer != null ? localPlayer.name : "NULL")}");
            
            if (localPlayer == null)
            {
                var p = FindAnyObjectByType<Code.Player.Player>();
                if (p != null) localPlayer = p.GetComponent<PlayerLocal>();
            }

            if (localPlayer == null && playerPrefab == null)
            {
                playerPrefab = Resources.Load<GameObject>("Player");
                if (playerPrefab == null)
                {
                    Debug.LogError("[GameManager] CRITICAL ERROR: No se encontró 'Player' en la carpeta Resources ni en el Inspector. ¡Asegúrate de mover el prefab a una carpeta Resources!");
                }
                else
                {
                    Debug.Log("[GameManager] Cargado playerPrefab desde Resources.");
                }
            }

            if (localPlayer == null && playerPrefab != null)
            {
                var playerObj = Instantiate(playerPrefab);
                localPlayer = playerObj.GetComponent<PlayerLocal>();
                Debug.Log($"[GameManager] Instanciado playerPrefab: {playerObj.name}. Componente PlayerLocal = {(localPlayer != null ? "SI" : "NO")}");
            }
            else if (localPlayer == null)
            {
                Debug.LogError("[GameManager] CRITICAL ERROR: playerPrefab is not assigned in the Inspector! The game will not start in the browser build.");
            }

            npcs = FindObjectsByType<NPCPlayer>(FindObjectsSortMode.None).ToList();
            allPlayers = FindObjectsByType<Code.Player.Player>(FindObjectsSortMode.None).ToList();
            localPlayer = GetLocalHumanPlayer();
            Debug.Log($"[GameManager] NPCs encontrados = {npcs.Count}, Players encontrados = {allPlayers.Count}");

            if (deckCreator != null && (localPlayer != null || FindAnyObjectByType<Code.Player.Player>() != null))
            {
                var mainPlayerComponent = localPlayer != null ? localPlayer.player : FindAnyObjectByType<Code.Player.Player>();
                var mainCardsHandler = localPlayer != null ? localPlayer.cardsHandler : FindAnyObjectByType<CardsHandler>();
                var playerGameObject = localPlayer != null ? localPlayer.gameObject : mainPlayerComponent.gameObject;

                Debug.Log($"[GameManager] Jugador a sentar: {playerGameObject.name}. CardsHandler = {(mainCardsHandler != null ? "SI" : "NO")}");

                if (SeatManager.Instance != null)
                {
                    Debug.Log($"[GameManager] SeatManager.Instance allChairs.Count = {SeatManager.Instance.allChairs.Count}");
                    if (SeatManager.Instance.allChairs.Count > defaultLocalSeatIndex)
                    {
                        var chair = SeatManager.Instance.allChairs[defaultLocalSeatIndex];
                        Debug.Log($"[GameManager] Requesting seat {defaultLocalSeatIndex} for {playerGameObject.name}.");
                        SeatManager.Instance.RequestSeat(playerGameObject, chair);
                    }
                    else if (SeatManager.Instance.allChairs.Count > 0)
                    {
                        Debug.Log($"[GameManager] Falling back to AutoSeatLocalPlayer for {playerGameObject.name}");
                        SeatManager.Instance.AutoSeatLocalPlayer(playerGameObject);
                    }
                }
                else
                {
                    Debug.LogError("[GameManager] SeatManager.Instance es NULL al intentar sentar al jugador!");
                }
                
                foreach (var npc in npcs)
                {
                    if (SeatManager.Instance != null && SeatManager.Instance.GetPlayerSeatIndex(npc.gameObject) == -1)
                    {
                        foreach (var chair in SeatManager.Instance.allChairs)
                        {
                            if (!chair.isOccupied)
                            {
                                SeatManager.Instance.RequestSeat(npc.gameObject, chair);
                                break;
                            }
                        }
                    }
                }

                foreach (var chair in SeatManager.Instance.allChairs)
                {
                    if (chair.occupant != null)
                    {
                        int seatIndex = SeatManager.Instance.allChairs.IndexOf(chair);
                        Team team = teams[seatIndex % 2];
                        
                        var pComp = chair.occupant.GetComponent<Code.Player.Player>();
                        if (pComp != null) pComp.team = team;
                        
                        var npcComp = chair.occupant.GetComponent<NPCPlayer>();
                        if (npcComp != null) npcComp.team = team;
                    }
                }

                if (SeatManager.Instance.allChairs.Count == 0)
                {
                    Debug.LogError("[GameManager] CRITICAL: SeatManager.allChairs está vacía. No se puede iniciar la partida.");
                    return;
                }

                int occupiedCount = 0;
                foreach (var chair in SeatManager.Instance.allChairs)
                {
                    if (chair.occupant != null) occupiedCount++;
                }
                _totalPlayersCount = occupiedCount;
                
                int startingDealer = (SeatManager.Instance.allChairs.Count - 1);
                dealerIndex = startingDealer;
                // Move to a valid dealer if startingDealer is empty
                while (SeatManager.Instance.allChairs[dealerIndex].occupant == null)
                {
                    dealerIndex = (dealerIndex + 1) % SeatManager.Instance.allChairs.Count;
                }

                currentManoSeatIndex = (dealerIndex + 1) % SeatManager.Instance.allChairs.Count;
                while (SeatManager.Instance.allChairs[currentManoSeatIndex].occupant == null)
                {
                    currentManoSeatIndex = (currentManoSeatIndex + 1) % SeatManager.Instance.allChairs.Count;
                }
                currentTrickStartSeatIndex = currentManoSeatIndex;
                UpdateManoTeamIndex(currentManoSeatIndex);


                // Start the State Machine directly with DealingState!
                // DealingState will now handle shuffling, dealing, updating vira, and starting the turn.
                stateMachine.ChangeState(new Code.GameLogic.States.DealingState());
            }
            else
            {
            }

            OnStartGame();
        }
        private DeckCreator EnsureDeckCreator()
        {
            DeckCreator deckCreator = DeckCreator.Instance;
            Debug.Log($"[GameManager] DeckCreator.Instance = {(deckCreator != null ? deckCreator.name : "NULL")}");

            if (deckCreator == null)
            {
                if (deckPrefab != null)
                {
                    GameObject go = Instantiate(deckPrefab);
                    go.name = "DeckCreator_Generated";
                    deckCreator = go.GetComponent<DeckCreator>();
                    if (deckCreator == null) deckCreator = go.AddComponent<DeckCreator>();
                }
                else
                {
                    GameObject go = new GameObject("DeckCreator_Generated");
                    deckCreator = go.AddComponent<DeckCreator>();
                }
                Debug.Log($"[GameManager] Creado nuevo DeckCreator: {deckCreator.name}");
            }
            return deckCreator;
        }

        private void DisableNpcsForMultiplayer()
        {
            // Online matches are humans-only: scene NPCs would steal seats and turns.
            foreach (var npc in FindObjectsByType<NPCPlayer>(FindObjectsSortMode.None))
                npc.gameObject.SetActive(false);
            npcs = new List<NPCPlayer>();
        }

        /// <summary>
        /// Server-side match start for multiplayer. Called by MyNetworkingManager once
        /// every connected player is ready and seated. Mirrors the singleplayer tail of
        /// RunOnlyOnce: teams by seat parity, dealer/mano selection, then DealingState.
        /// </summary>
        public void StartMultiplayerMatch()
        {
            if (!NetworkServer.active) return;

            var seatMgr = SeatManager.Instance;
            if (seatMgr == null || seatMgr.allChairs.Count == 0)
            {
                Debug.LogError("[GameManager] StartMultiplayerMatch: sin sillas.");
                return;
            }

            allPlayers = FindObjectsByType<Code.Player.Player>(FindObjectsSortMode.None).ToList();
            localPlayer = GetLocalHumanPlayer();

            int occupiedCount = 0;
            for (int i = 0; i < seatMgr.allChairs.Count; i++)
            {
                var occupant = seatMgr.allChairs[i].occupant;
                if (occupant == null) continue;
                occupiedCount++;

                var pComp = occupant.GetComponent<Code.Player.Player>();
                if (pComp != null)
                {
                    // The lobby team wins over chair parity: in 1v1 the players sit on
                    // facing chairs (0 and 2, both even), so parity would put them on
                    // the same team.
                    var occupantSync = occupant.GetComponent<Code.Networking.PlayerNetworkSync>();
                    int teamIdx = (occupantSync != null && occupantSync.teamIndex >= 0)
                        ? Mathf.Clamp(occupantSync.teamIndex, 0, 1)
                        : i % 2;
                    pComp.team = teams[teamIdx];
                }
            }

            if (occupiedCount < 2)
            {
                Debug.LogError($"[GameManager] StartMultiplayerMatch: solo {occupiedCount} jugador(es) sentado(s).");
                return;
            }

            _totalPlayersCount = occupiedCount;

            dealerIndex = seatMgr.allChairs.Count - 1;
            while (seatMgr.allChairs[dealerIndex].occupant == null)
                dealerIndex = (dealerIndex + 1) % seatMgr.allChairs.Count;

            currentManoSeatIndex = (dealerIndex + 1) % seatMgr.allChairs.Count;
            while (seatMgr.allChairs[currentManoSeatIndex].occupant == null)
                currentManoSeatIndex = (currentManoSeatIndex + 1) % seatMgr.allChairs.Count;
            currentTrickStartSeatIndex = currentManoSeatIndex;
            UpdateManoTeamIndex(currentManoSeatIndex);

            // Send each remote client its name + team index and match maxPoints
            (NetworkManager.singleton as MyNetworkingManager)?.BroadcastMaxPoints(maxPoints);
            foreach (var conn in NetworkServer.connections.Values)
            {
                if (conn.identity == null || conn is LocalConnectionToClient) continue;
                var netSync = conn.identity.GetComponent<Code.Networking.PlayerNetworkSync>();
                var pLocal = conn.identity.GetComponent<PlayerLocal>();
                if (netSync == null || pLocal == null || pLocal.player == null) continue;

                int teamIdx = pLocal.player.team != null ? teams.IndexOf(pLocal.player.team) : 0;
                string t1Name = teams.Count > 0 ? teams[0].teamName : "";
                string t2Name = teams.Count > 1 ? teams[1].teamName : "";
                netSync.TargetSyncPlayerInfo(conn, pLocal.player.playerName, Mathf.Max(teamIdx, 0), t1Name, t2Name);
            }

            Debug.Log($"[GameManager] StartMultiplayerMatch: {occupiedCount} jugadores. Dealer={dealerIndex}, Mano={currentManoSeatIndex}.");
            stateMachine.ChangeState(new Code.GameLogic.States.DealingState());
        }

        /// <summary>Locks the turn flag on every client (multiplayer only).</summary>
        public void BroadcastTurnLock()
        {
            if (!NetworkServer.active) return;
            foreach (var conn in NetworkServer.connections.Values)
                conn.identity?.GetComponent<Code.Networking.PlayerNetworkSync>()?.RpcSetTurn(false);
        }

        public void StartTurn(int index)
        {
            StartTurnRecursive(index, 0);
        }

        private void StartTurnRecursive(int index, int depth)
        {
            if (depth > SeatManager.Instance.allChairs.Count)
            {
                Debug.LogError("[GameManager] CRITICAL: All chairs are empty! Stopping turn assignment.");
                return;
            }

            currentPlayerTurn = (index + SeatManager.Instance.allChairs.Count) % SeatManager.Instance.allChairs.Count;
            ChairInteractable targetChair = SeatManager.Instance.allChairs[currentPlayerTurn];

            if (targetChair.occupant == null)
            {
                // Mover en sentido ANTIHORARIO (incrementando) para saltar la silla vacía
                StartTurnRecursive(currentPlayerTurn + 1, depth + 1);
                return;
            }

            GameObject occupant = targetChair.occupant;

            if (occupant.GetComponent<PlayerLocal>() != null)
            {
                Code.Core.TrucoAudioService.PlayTurnAlert();
            }

            var playerComp = occupant.GetComponent<Code.Player.Player>();
            if (playerComp != null)
            {
                playerComp.canPlayCard = true;
                // In multiplayer, the owning client needs the flag too (it gates clicks)
                if (NetworkServer.active)
                {
                    occupant.GetComponent<Code.Networking.PlayerNetworkSync>()?.RpcSetTurn(true);
                    StartActionTimer(turnTimeoutSeconds, isResponseTimer: false);
                }
            }
            else
            {
                StopActionTimer();
                var npc = occupant.GetComponent<NPCPlayer>();
                if (npc != null) npc.StartTurn();
            }

            if (NetworkServer.active)
                (NetworkManager.singleton as MyNetworkingManager)?.BroadcastActiveTurnSeat(currentPlayerTurn);
            else
                UpdateTurnSeatVisuals(currentPlayerTurn);

            OnTurnStarted?.Invoke(currentPlayerTurn, occupant);
            TrucoEvents.EmitTurnChanged(currentPlayerTurn, occupant);
        }

        // ─────────────────────── Turn Timer (Anti-AFK) & Fold ────────────────────────

        public void StartActionTimer(float durationSeconds, bool isResponseTimer)
        {
            if (!NetworkServer.active) return;
            StopActionTimer();
            _actionTimerCoroutine = StartCoroutine(ActionTimerRoutine(durationSeconds, isResponseTimer));
        }

        public void StopActionTimer()
        {
            if (_actionTimerCoroutine != null)
            {
                StopCoroutine(_actionTimerCoroutine);
                _actionTimerCoroutine = null;
            }
            PlayerHUD.Instance?.UpdateTurnTimer(-1);
            if (NetworkServer.active)
                (NetworkManager.singleton as MyNetworkingManager)?.BroadcastTurnTimer(-1);
        }

        private System.Collections.IEnumerator ActionTimerRoutine(float durationSeconds, bool isResponseTimer)
        {
            int remaining = Mathf.CeilToInt(durationSeconds);
            var netMgr = NetworkManager.singleton as MyNetworkingManager;

            while (remaining > 0)
            {
                if (isHandResolved)
                {
                    StopActionTimer();
                    yield break;
                }
                if (isResponseTimer && !isAnnouncementPending)
                {
                    StopActionTimer();
                    yield break;
                }
                if (!isResponseTimer && isAnnouncementPending)
                {
                    // Pausar conteo de carta mientras se resuelve un canto
                    yield return new WaitForSeconds(0.5f);
                    continue;
                }

                PlayerHUD.Instance?.UpdateTurnTimer(remaining);
                netMgr?.BroadcastTurnTimer(remaining);

                yield return new WaitForSeconds(1f);
                remaining--;
            }

            _actionTimerCoroutine = null;
            PlayerHUD.Instance?.UpdateTurnTimer(-1);
            netMgr?.BroadcastTurnTimer(-1);

            if (isHandResolved) yield break;

            if (isResponseTimer && isAnnouncementPending)
            {
                var am = FindAnyObjectByType<AnnouncementManager>();
                if (am != null)
                {
                    am.AutoDeclineOnTimeout();
                }
                yield break;
            }

            if (!isResponseTimer && !isAnnouncementPending && SeatManager.Instance != null
                && currentPlayerTurn >= 0 && currentPlayerTurn < SeatManager.Instance.allChairs.Count)
            {
                var occupant = SeatManager.Instance.allChairs[currentPlayerTurn]?.occupant;
                if (occupant == null) yield break;

                var pComp = occupant.GetComponent<Code.Player.Player>();
                var ch = occupant.GetComponent<CardsHandler>();
                if (pComp != null && pComp.canPlayCard && ch != null && TableManager.Instance != null)
                {
                    var hand = ch.GetCurrentCardsInHand();
                    if (hand != null && hand.Count > 0)
                    {
                        var vira = DeckCreator.Instance != null ? DeckCreator.Instance.cardVira : null;
                        Card lowest = hand.OrderBy(c => TrucoRules.GetCardRealValue(c, vira)).First();
                        lowest.isBurned = true;
                        PlayerHUD.Instance?.NotifyEvent($"TIEMPO AGOTADO: {pComp.playerName.ToUpper()} QUEMA CARTA", 2.5f);
                        TableManager.Instance.PlaceCard(lowest, occupant);
                    }
                }
            }
        }

        /// <summary>Autortativo (SP o Servidor): el jugador se va al mazo y cede la mano actual al rival.</summary>
        public void FoldHand(GameObject playerObj)
        {
            if (!isServer || playerObj == null || isHandResolved || isAnnouncementPending) return;
            if (teams == null || teams.Count < 2) return;

            var pComp = playerObj.GetComponent<Code.Player.Player>();
            if (pComp == null || !pComp.canPlayCard) return;

            int myTeamIdx = GetTeamIndex(pComp.team);
            if (myTeamIdx < 0) return;

            StopActionTimer();
            int rivalTeamIdx = 1 - myTeamIdx;
            string rivalTeamName = teams[rivalTeamIdx].teamName;
            string folderName = !string.IsNullOrWhiteSpace(pComp.playerName) ? pComp.playerName : "JUGADOR";

            if (PlayerHUD.Instance != null)
                PlayerHUD.Instance.NotifyEvent($"{folderName.ToUpper()} SE FUE AL MAZO", 2.8f);

            ResolveHandWinner(rivalTeamName, currentHandValue);
        }

        public void UpdateTurnSeatVisuals(int activeSeatIndex)
        {
            currentPlayerTurn = activeSeatIndex;
            if (SeatManager.Instance != null)
                SeatManager.Instance.HighlightActiveSeat(activeSeatIndex);
        }

        // [ClientRpc]
        private void OnStartGame()
        {
        }

        public void UpdateDeckAndVira()
        {
            if (SeatManager.Instance == null || TableManager.Instance == null) return;

            var deckCreator = DeckCreator.Instance;
            
            if (deckCreator != null)
            {
                // Pasamos el índice del repartidor para que TableManager calcule el offset desde su posición de carta
                TableManager.Instance.SpawnVira3D(deckCreator.cardVira, dealerIndex);
            }
        }

        // [Server]
        public void AddPlayerToServer(PlayerLocal player)
        {
            if (!isServer)
                return;
            
            if (!serverPlayers.Contains(player))
            {
                serverPlayers.Add(player);
                playerCount++;
            }
        }

        public int lastTrickWinnerSeatIndex { get; set; } = -1;
        public int currentManoSeatIndex { get; set; } = 0; // The seat that starts every trick in the hand
        public int currentTrickStartSeatIndex { get; set; } = 0; // The seat that starts the current baza

        public void EndTurn()
        {
            if (isHandResolved || !_gameSceneStarted || _isResolvingTrick) return;

            StopActionTimer();

            // Bloqueamos el turno actual para todos antes de evaluar
            var players = UnityEngine.Object.FindObjectsByType<Code.Player.Player>(UnityEngine.FindObjectsSortMode.None);
            foreach (var p in players) p.canPlayCard = false;
            BroadcastTurnLock();

            // Usamos ResetTurnState para asegurar que los NPCs detengan cualquier acción pendiente
            foreach (var npc in npcs) npc.ResetTurnState();

            int cardsPlayed = TableManager.Instance.CardsInTable.Count;
            int activeOccupants = 0;
            if (SeatManager.Instance != null)
            {
                foreach (var chair in SeatManager.Instance.allChairs)
                    if (chair != null && chair.occupant != null) activeOccupants++;
            }
            int totalExpectedCards = activeOccupants > 0 ? Mathf.Min(_totalPlayersCount, activeOccupants) : _totalPlayersCount;

            if (cardsPlayed >= totalExpectedCards)
            {
                _isResolvingTrick = true;
                StartCoroutine(DelayedTrickResolution());
                return;
            }

            // Turno normal dentro de una baza: Siguiente silla en sentido ANTIHORARIO (incrementando índice)
            int nextIndex = (currentPlayerTurn + 1) % SeatManager.Instance.allChairs.Count;
            
            StartTurn(nextIndex);
        }

        private System.Collections.IEnumerator DelayedTrickResolution()
        {
            // Esperar 1.2 segundos para apreciar la última carta jugada
            yield return new WaitForSeconds(1.2f);

            if (isHandResolved)
            {
                _isResolvingTrick = false;
                yield break;
            }

            // Determinar el ganador de la baza (esto dispara HandleTrickResult)
            TableManager.Instance.DetermineHighestCard();

            // Esperar para asimilar quién ganó y ver las cartas en mesa
            yield return new WaitForSeconds(TrickResultDelay);

            _isResolvingTrick = false;

            // Si la mano ya fue resuelta (alguien ganó), abortamos la transición
            if (isHandResolved)
            {
                yield break;
            }

            TableManager.Instance.CardsInTable.Clear();
            round++;

            if (round >= 3)
            {
                StartNewHand();
            }
            else
            {
                if (lastTrickWinnerSeatIndex != -1)
                {
                    currentTrickStartSeatIndex = lastTrickWinnerSeatIndex;
                }
                StartTurn(currentTrickStartSeatIndex);
            }
        }

        private int _manoTeamIndex = 1; // Team index (1 or 2) that is "Mano" in current hand
        public int ManoTeamIndex => _manoTeamIndex;

        /// <summary>Fija qué EQUIPO es Mano a partir de la silla que abre la mano.
        /// Desempata pardas y envidos empatados, así que tiene que estar bien desde la
        /// PRIMERA mano: antes solo se calculaba en StartNewHand y la mano inicial
        /// asumía siempre "Team 1", que con 4 jugadores (y en 1v1 cruzado) es falso.</summary>
        private void UpdateManoTeamIndex(int manoSeatIndex)
        {
            _manoTeamIndex = 1;
            if (SeatManager.Instance == null) return;
            if (manoSeatIndex < 0 || manoSeatIndex >= SeatManager.Instance.allChairs.Count) return;

            var occupant = SeatManager.Instance.allChairs[manoSeatIndex].occupant;
            if (occupant == null) return;

            var pComp = occupant.GetComponent<Code.Player.Player>();
            var npcComp = occupant.GetComponent<NPCPlayer>();
            Team manoTeam = (pComp != null && pComp.team != null) ? pComp.team : (npcComp != null ? npcComp.team : null);

            int idx = GetTeamIndex(manoTeam);
            if (idx >= 0) _manoTeamIndex = idx + 1;
        }
        public void HandleTrickResult(GameObject winnerObj, int fallbackTeamIndex = -1, int fallbackSeatIndex = -1)
        {
            int winnerTeam = 0; // Tie
            lastTrickWinnerSeatIndex = -1;

            Team team = null;
            if (winnerObj != null)
            {
                lastTrickWinnerSeatIndex = SeatManager.Instance.GetPlayerSeatIndex(winnerObj);
                
                var pComp = winnerObj.GetComponent<Code.Player.Player>();
                var npcComp = winnerObj.GetComponent<NPCPlayer>();
                team = pComp != null ? pComp.team : (npcComp != null ? npcComp.team : null);
            }
            else if (fallbackTeamIndex >= 0 && fallbackTeamIndex < teams.Count)
            {
                // El jugador ganador se desconectó durante los 1.2s de resolución:
                // usar el equipo capturado al jugar la carta para no convertir la baza en empate.
                team = teams[fallbackTeamIndex];
                lastTrickWinnerSeatIndex = fallbackSeatIndex;
            }

            if (team != null || winnerObj != null)
            {
                if (team != null)
                {
                    winnerTeam = GetTeamIndex(team) + 1;
                    team.roundsWon++;
                }

                string teamNameResult = (team != null) ? team.teamName : (winnerObj != null ? winnerObj.name : "EQUIPO " + winnerTeam);
                string resultMsg = (winnerTeam == 0) ? "¡EMPATE!" : $"GANADOR: {teamNameResult.ToUpper()}";
                if (PlayerHUD.Instance != null) PlayerHUD.Instance.NotifyEvent(resultMsg, 2.8f);

                if (winnerTeam == 0)
                {
                    Code.Core.TrucoAudioService.PlayParda();
                }
                else
                {
                    var localPl = GetLocalHumanPlayer();
                    if (localPl != null && localPl.player != null && localPl.player.team == team)
                    {
                        Code.Core.TrucoAudioService.PlayTrickWon();
                    }
                }
            }
            else
            {
                string resultMsg = "¡EMPATE!";
                if (PlayerHUD.Instance != null) PlayerHUD.Instance.NotifyEvent(resultMsg, 2.8f);
                Code.Core.TrucoAudioService.PlayParda();
            }

            trickWinners.Add(winnerTeam);

            // Parda en la primera vuelta: entra muerte súbita — cada jugador elige UNA
            // sola carta y esa define la mano entera (la tercera no se juega).
            if (trickWinners.Count == 1 && winnerTeam == 0)
            {
                const string suddenDeathMsg = "¡PARDA! LA PRÓXIMA DEFINE LA MANO";
                if (PlayerHUD.Instance != null) PlayerHUD.Instance.NotifyEvent(suddenDeathMsg, 3.5f);
                else if (NetworkServer.active)
                    (NetworkManager.singleton as MyNetworkingManager)?.BroadcastHudEvent(suddenDeathMsg, 3.5f);
            }

            // Notificamos al HUD
            RpcUpdateScores(teams[0].teamScore, teams[1].teamScore, teams[0].roundsWon, teams[1].roundsWon);

            EvaluateHandResolution();
        }

        private void EvaluateHandResolution()
        {
            int handWinner = _scorer.EvaluateHandWinner(_manoTeamIndex, teams);
            if (handWinner != 0)
            {
                ResolveHandWinner(teams[handWinner - 1].teamName, currentHandValue);
            }
        }

        /// <summary>Índice (0/1) de un equipo dentro de la lista oficial. Compara por
        /// referencia y, como red de seguridad, por nombre: en multiplayer los equipos
        /// se renombran en el lobby, así que comparar contra "Team 1"/"Team 2" no sirve.</summary>
        public int GetTeamIndex(Team team)
        {
            if (team == null) return -1;
            int idx = teams.IndexOf(team);
            if (idx >= 0) return idx;
            for (int i = 0; i < teams.Count; i++)
                if (teams[i].teamName == team.teamName) return i;
            return -1;
        }

        public void AddAnnouncementPoints(string teamName, int points)
        {
            _scorer.AddPoints(teamName, points, teams);
            if (PlayerHUD.Instance != null) PlayerHUD.Instance.NotifyEvent($"¡{teamName.ToUpper()} GANA {points} PIEDRAS!");
            Code.Core.TrucoAudioService.PlayScoreChalk();
            RpcUpdateScores(teams[0].teamScore, teams[1].teamScore, teams[0].roundsWon, teams[1].roundsWon);
            CheckForMatchWinner();
        }

        public void ResolveHandWinner(string teamName, int points)
        {
            isHandResolved = true;
            StopActionTimer();

            // Stop all pending turns immediately
            foreach (var npc in npcs) npc.ResetTurnState();
            var players = UnityEngine.Object.FindObjectsByType<Code.Player.Player>(UnityEngine.FindObjectsSortMode.None);
            foreach (var p in players) p.canPlayCard = false;
            BroadcastTurnLock();

            StartCoroutine(ResolveHandWinnerCoroutine(teamName, points));
        }

        private System.Collections.IEnumerator ResolveHandWinnerCoroutine(string teamName, int points)
        {
            // 0. Resolver Flor primero (si se cantó)
            var announceManager = FindAnyObjectByType<AnnouncementManager>();
            if (announceManager != null && (announceManager.WasAnnouncementCalledThisHand(AnnounceState.Flor)
                || announceManager.WasAnnouncementCalledThisHand(AnnounceState.ALey)))
            {
                var flor = announceManager.GetComponentInChildren<Code.GameLogic.Announcement.FlorAnnouncement>();
                if (flor != null)
                {
                    flor.UpdateTotalScore();
                    yield return new WaitForSeconds(3.0f); // Tiempo para ver las cartas de la Flor
                    if (CheckForMatchWinner()) yield break;
                }
            }

            // 1. Resolver Envido pendiente primero
            if (_scorer.PendingEnvidoResolution)
            {
                string envidoTeam = _scorer.PendingEnvidoWinnerTeam;
                int envidoPts = _scorer.PendingEnvidoPoints;
                int envidoS1 = _scorer.PendingEnvidoScoreTeam1;
                int envidoS2 = _scorer.PendingEnvidoScoreTeam2;
                _scorer.ClearPendingEnvido();

                if (PlayerHUD.Instance != null)
                {
                    PlayerHUD.Instance.NotifyEvent($"ENVIDO: {teams[0].teamName.ToUpper()} ({envidoS1}) vs {teams[1].teamName.ToUpper()} ({envidoS2})", 3.5f);
                }

                _scorer.AddPoints(envidoTeam, envidoPts, teams);
                Code.Core.TrucoAudioService.PlayScoreChalk();
                RpcUpdateScores(teams[0].teamScore, teams[1].teamScore, teams[0].roundsWon, teams[1].roundsWon);

                yield return new WaitForSeconds(3.5f);

                if (CheckForMatchWinner()) yield break;
            }

            // 2. Resolver los puntos de la mano (Truco)
            Team winningTeam = _scorer.AddPoints(teamName, points, teams);
            if (PlayerHUD.Instance != null) PlayerHUD.Instance.NotifyEvent($"¡{teamName.ToUpper()} GANA LA MANO (+{points})!", 3.2f);
            Code.Core.TrucoAudioService.PlayScoreChalk();
            RpcUpdateScores(teams[0].teamScore, teams[1].teamScore, teams[0].roundsWon, teams[1].roundsWon);

            yield return new WaitForSeconds(2.8f);

            if (CheckForMatchWinner()) yield break;

            var localPl = GetLocalHumanPlayer();
            Team humanTeam = (localPl != null && localPl.player != null) ? localPl.player.team : null;

            if (humanTeam != null && winningTeam == humanTeam)
            {
                Code.Core.TrucoAudioService.PlayBuenasFanfare();
            }
            StartCoroutine(DelayedNewHand());
        }

        public bool CheckForMatchWinner()
        {
            if (_scorer.CheckForMatchWinner(teams, out Team matchWinner))
            {
                if (matchWinner == null) return true;

                isHandResolved = true;
                isAnnouncementPending = false;
                _isResolvingTrick = false;
                StopActionTimer();

                // Stop all pending turns immediately
                foreach (var npc in npcs) npc.ResetTurnState();
                var players = UnityEngine.Object.FindObjectsByType<Code.Player.Player>(UnityEngine.FindObjectsSortMode.None);
                foreach (var p in players) p.canPlayCard = false;
                BroadcastTurnLock();

                var localPl = GetLocalHumanPlayer();
                Team humanTeam = (localPl != null && localPl.player != null) ? localPl.player.team : null;

                Debug.Log($"[GameManager] ¡PARTIDA FINALIZADA! Ganador: {matchWinner.teamName} con {matchWinner.teamScore} puntos.");

                if (PlayerHUD.Instance != null)
                {
                    PlayerHUD.Instance.ShowResponseButtons(false);
                    PlayerHUD.Instance.ShowWaitingResponse(false);
                    PlayerHUD.Instance.NotifyEvent($"¡{matchWinner.teamName.ToUpper()} GANA LA PARTIDA!", 5f);
                }

                bool isHumanVictory = (humanTeam != null && matchWinner == humanTeam);
                Code.Core.TrucoAudioService.PlayMatchResult(isHumanVictory);
                Code.Persistence.CloudAuthManager.Instance?.RecordMatchEnd(isHumanVictory);
                Code.Persistence.MatchSessionTracker.ClearSession();

                string winnerText = $"¡{matchWinner.teamName.ToUpper()} GANA LA PARTIDA!";
                int winningTeamIndex = GetTeamIndex(matchWinner);

                if (Mirror.NetworkServer.active)
                {
                    (Mirror.NetworkManager.singleton as MyNetworkingManager)?.BroadcastMatchEnded(winnerText, winningTeamIndex);
                    StartCoroutine(ShowMatchEndModalAfterDelay(winnerText));
                    return true;
                }

                StartCoroutine(DelayedQuitToMainMenu());
                return true;
            }
            return false;
        }

        /// <summary>
        /// Host only: llamado cuando expira el tiempo de gracia de un jugador desconectado.
        /// Se otorga la victoria por abandono (W.O.) al equipo rival.
        /// </summary>
        public void HandlePlayerAbandoned(int abandonedSeatIndex, int abandonedTeamIndex)
        {
            if (teams == null || teams.Count < 2) return;

            isHandResolved = true;
            isAnnouncementPending = false;
            _isResolvingTrick = false;
            StopActionTimer();
            StopAllCoroutines();

            foreach (var npc in npcs) npc.ResetTurnState();
            var players = UnityEngine.Object.FindObjectsByType<Code.Player.Player>(UnityEngine.FindObjectsSortMode.None);
            foreach (var p in players) p.canPlayCard = false;
            BroadcastTurnLock();

            int winningTeamIndex = (abandonedTeamIndex == 0) ? 1 : 0;
            string winningTeamName = teams[winningTeamIndex].teamName;
            string forfeitMsg = $"PARTIDA TERMINADA: {winningTeamName.ToUpper()} GANA POR ABANDONO";

            var netMgr = Mirror.NetworkManager.singleton as MyNetworkingManager;
            if (PlayerHUD.Instance != null)
            {
                PlayerHUD.Instance.ShowResponseButtons(false);
                PlayerHUD.Instance.ShowWaitingResponse(false);
                PlayerHUD.Instance.NotifyEvent(forfeitMsg, 5f);
            }
            else
            {
                netMgr?.BroadcastHudEvent(forfeitMsg, 5f);
            }

            teams[winningTeamIndex].teamScore = maxPoints;
            RpcUpdateScores(teams[0].teamScore, teams[1].teamScore, teams[0].roundsWon, teams[1].roundsWon);

            string winnerText = $"¡{winningTeamName.ToUpper()} GANA POR ABANDONO!";
            netMgr?.BroadcastMatchEnded(winnerText, winningTeamIndex);

            Code.Persistence.MatchSessionTracker.ClearSession();
            StartCoroutine(ShowMatchEndModalAfterDelay(winnerText));
        }

        private System.Collections.IEnumerator ShowMatchEndModalAfterDelay(string winnerText)
        {
            // Mismo delay que usan los clientes: ver el banner y las cartas primero.
            yield return new WaitForSeconds(3.0f);
            PlayerHUD.Instance?.ShowMatchEndModal(winnerText);
        }

        private System.Collections.IEnumerator DelayedQuitToMainMenu()
        {
            yield return new WaitForSeconds(6.0f);

            if (PlayerHUD.Instance != null)
            {
                Destroy(PlayerHUD.Instance.gameObject);
            }
            var debugCommands = FindAnyObjectByType<DebugCommands>();
            if (debugCommands != null)
            {
                Destroy(debugCommands.gameObject);
            }

            // Multiplayer: stopping the session is enough — Mirror destroys the spawned
            // player objects (a manual Destroy on a spawned identity corrupts its state)
            // and OnClientDisconnect performs the single scene change back to the menu.
            if (NetworkServer.active)
            {
                NetworkManager.singleton.StopHost();
                yield break;
            }
            if (NetworkClient.active)
            {
                NetworkManager.singleton.StopClient();
                yield break;
            }

            // Singleplayer: the player object is ours (DontDestroyOnLoad), clean it up
            // manually along with this GameManager before going back.
            var playerLocal = FindAnyObjectByType<PlayerLocal>();
            if (playerLocal != null)
            {
                Destroy(playerLocal.gameObject);
            }
            Destroy(gameObject);
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }

        private System.Collections.IEnumerator DelayedNewHand()
        {
            yield return new WaitForSeconds(2.8f);

            bool animationFinished = false;
            if (TableManager.Instance != null)
            {
                TableManager.Instance.AnimateCardsToDeck(() => { animationFinished = true; });
            }
            else
            {
                animationFinished = true;
            }
            
            float waitTimer = 0f;
            while (!animationFinished && waitTimer < 2.0f)
            {
                waitTimer += Time.deltaTime;
                yield return null;
            }
            if (!animationFinished)
            {
                Debug.LogWarning("[GameManager] DelayedNewHand: Animación de cartas al mazo excedió tiempo límite, forzando limpieza.");
                TableManager.Instance?.ClearTable();
            }
            yield return new WaitForSeconds(0.2f);

            StartNewHand();
        }

        private void StartNewHand()
        {
            isHandResolved = false;
            _isResolvingTrick = false;
            round = 0;
            _scorer.ResetForNewHand(teams);
            lastTrickWinnerSeatIndex = -1;

            // Limpiar estados de turno de todos los NPCs y jugadores
            foreach (var npc in npcs) npc.ResetTurnState();
            var players = UnityEngine.Object.FindObjectsByType<Code.Player.Player>(UnityEngine.FindObjectsSortMode.None);
            foreach (var p in players) p.canPlayCard = false;
            BroadcastTurnLock();

            // Reset announcements state for the new hand
            var announceManager = FindAnyObjectByType<AnnouncementManager>();
            if (announceManager != null) announceManager.ResetState();

            int startingDealer = dealerIndex;
            do
            {
                dealerIndex = (dealerIndex + 1) % SeatManager.Instance.allChairs.Count;
            } while (SeatManager.Instance.allChairs[dealerIndex].occupant == null && dealerIndex != startingDealer);

            int manoSeatIndex = dealerIndex;
            do
            {
                manoSeatIndex = (manoSeatIndex + 1) % SeatManager.Instance.allChairs.Count;
            } while (SeatManager.Instance.allChairs[manoSeatIndex].occupant == null && manoSeatIndex != dealerIndex);

            // Determinar el equipo basándose en el ocupante de la silla
            UpdateManoTeamIndex(manoSeatIndex);

            currentManoSeatIndex = manoSeatIndex;
            currentTrickStartSeatIndex = manoSeatIndex;
            
            
            // Notificamos puntaje final y reseteo de bazas
            RpcUpdateScores(teams[0].teamScore, teams[1].teamScore, 0, 0);
            OnScoreChanged?.Invoke(teams[0].teamScore, teams[1].teamScore);

            var stateMachine = GetComponent<Code.GameLogic.States.GameStateMachine>();
            if (stateMachine != null)
            {
                stateMachine.ChangeState(new Code.GameLogic.States.DealingState());
            }
        }

        // [Server]
        public void AddScoreToTeam(string teamName, int pointsToIncrease)
        {
            // Redirect based on context (mostly used for Truco/Hand end)
            ResolveHandWinner(teamName, pointsToIncrease);
        }

        // [Server]
        private void ResetTeamsRoundsWon()
        {
            foreach (var team in teams) team.roundsWon = 0;
        }

        private void RpcUpdateScores(int scoreTeam1, int scoreTeam2, int roundsTeam1 = 0, int roundsTeam2 = 0)
        {
            teams[0].teamScore = scoreTeam1;
            teams[1].teamScore = scoreTeam2;
            teams[0].roundsWon = roundsTeam1;
            teams[1].roundsWon = roundsTeam2;

            if (PlayerHUD.Instance != null)
                PlayerHUD.Instance.UpdateScore(scoreTeam1, scoreTeam2, roundsTeam1, roundsTeam2);

            TrucoEvents.EmitScoresUpdated(scoreTeam1, scoreTeam2, roundsTeam1, roundsTeam2);

            // Broadcast to all clients in multiplayer
            if (NetworkServer.active)
            {
                var netMgr = NetworkManager.singleton as MyNetworkingManager;
                netMgr?.BroadcastScores(scoreTeam1, scoreTeam2, roundsTeam1, roundsTeam2);
            }
        }
    }
}
