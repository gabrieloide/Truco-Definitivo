using System.Collections.Generic;
using Code.Cards;
using Code.GameLogic;
using Code.Player;
using Mirror;
using UnityEngine;

namespace Code.Networking
{
    /// <summary>
    /// NetworkBehaviour companion to PlayerLocal.
    /// Must be on the same prefab as PlayerLocal.
    /// Handles Commands (client→server) and TargetRpcs/ClientRpcs (server→client).
    /// </summary>
    public class PlayerNetworkSync : NetworkBehaviour
    {
        private PlayerLocal _playerLocal;
        private CardsHandler _cardsHandler;

        // Seat assignment is state (SyncVar), not an event: late-joining or still-loading
        // clients receive it with the spawn payload instead of missing a dropped RPC.
        [SyncVar(hook = nameof(OnSeatIndexChanged))]
        public int seatIndex = -1;

        // Lobby identity: nickname chosen in the menu and team slot (0 or 1).
        // SyncVars so every client can render the lobby roster.
        [SyncVar(hook = nameof(OnPlayerNameChanged))]
        public string playerName = "";

        [SyncVar]
        public int teamIndex = -1;

        [SyncVar]
        public string playerId = "";

        [SyncVar]
        public bool isReady = false;

        private static string _cachedTeam1Name;
        private static string _cachedTeam2Name;
        public static string CachedTeam1Name => _cachedTeam1Name;
        public static string CachedTeam2Name => _cachedTeam2Name;

        private void Awake()
        {
            _playerLocal  = GetComponent<PlayerLocal>();
            _cardsHandler = GetComponent<CardsHandler>();
        }

        private void OnEnable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDisable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        private void HandleSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            if (scene.name == "GameScene" && !NetworkServer.active)
            {
                if (seatIndex >= 0)
                    ApplySeatOnClient(seatIndex);
                if (isLocalPlayer)
                    StartCoroutine(NotifyGameSceneReadyWhenChairsExist());
            }
        }

        private System.Collections.IEnumerator NotifyGameSceneReadyWhenChairsExist()
        {
            float deadline = Time.time + 10f;
            while (Time.time < deadline && (SeatManager.Instance == null || SeatManager.Instance.allChairs.Count == 0 || GameManager.Instance == null))
                yield return null;

            if (isLocalPlayer && !NetworkServer.active && NetworkClient.ready)
                CmdNotifyGameSceneReady();
        }

        [Command]
        public void CmdNotifyGameSceneReady()
        {
            if (!isServer) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "GameScene") return;

            var netMgr = NetworkManager.singleton as MyNetworkingManager;
            netMgr?.CheckAndHandleReconnectingPlayer(connectionToClient, this, playerId, playerName);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (seatIndex >= 0) ApplySeatOnClient(seatIndex);
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();
            string nick = UnityServicesManager.Instance != null ? UnityServicesManager.Instance.PlayerName : null;
            string pId = UnityServicesManager.Instance != null ? UnityServicesManager.Instance.PlayerId : null;
            if (!string.IsNullOrWhiteSpace(nick))
                CmdSetPlayerIdentity(nick, pId ?? "");
        }

        private void OnPlayerNameChanged(string _, string newName) => ApplyPlayerName(newName);

        private void ApplyPlayerName(string newName)
        {
            if (_playerLocal != null && _playerLocal.player != null && !string.IsNullOrEmpty(newName))
                _playerLocal.player.playerName = newName;
        }

        [Command]
        public void CmdSetPlayerName(string newName)
        {
            ApplyPlayerIdentityServer(newName, playerId);
        }

        [Command]
        public void CmdSetPlayerIdentity(string newName, string newPlayerId)
        {
            ApplyPlayerIdentityServer(newName, newPlayerId);
        }

        [Server]
        private void ApplyPlayerIdentityServer(string newName, string newPlayerId)
        {
            if (string.IsNullOrWhiteSpace(newName)) return;
            playerName = newName.Trim();
            playerId = newPlayerId ?? "";
            ApplyPlayerName(playerName);

            // Si el cliente se conecta en plena partida, verificar si es una reconexión
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "GameScene")
            {
                var netMgr = NetworkManager.singleton as MyNetworkingManager;
                netMgr?.CheckAndHandleReconnectingPlayer(connectionToClient, this, playerId, playerName);
            }
        }

        /// <summary>Client→server: toggle ready state in the lobby.</summary>
        [Command]
        public void CmdToggleReady()
        {
            isReady = !isReady;
        }

        /// <summary>Client→server: fold (irse al mazo) during this player's turn.</summary>
        [Command]
        public void CmdFoldHand()
        {
            if (!isServer) return;
            GameManager.Instance?.FoldHand(gameObject);
        }

        /// <summary>Client→server: rename this player's own lobby team (2v2).</summary>
        [Command]
        public void CmdSetTeamName(string newName)
        {
            if (teamIndex < 0 || teamIndex > 1) return;
            var netMgr = NetworkManager.singleton as MyNetworkingManager;
            netMgr?.SetTeamName(teamIndex, newName);
        }

        /// <summary>Server→clients: current team names. Updates the lobby UI and,
        /// when the match is running, the in-game scoreboard. Runs on the host's
        /// client too (no NetworkServer guard) so its lobby fields stay in sync.</summary>
        [ClientRpc]
        public void RpcSyncTeamNames(string team1, string team2)
        {
            _cachedTeam1Name = team1;
            _cachedTeam2Name = team2;

            if (!NetworkServer.active && GameManager.Instance != null && GameManager.Instance.teams.Count >= 2)
            {
                if (!string.IsNullOrEmpty(team1)) GameManager.Instance.teams[0].teamName = team1;
                if (!string.IsNullOrEmpty(team2)) GameManager.Instance.teams[1].teamName = team2;
                PlayerHUD.Instance?.RefreshTeamLabel();
            }

            Code.UI.MainMenuController.Instance?.ApplyTeamNames(team1, team2);
        }

        private void OnSeatIndexChanged(int _, int newSeat)
        {
            if (newSeat >= 0) ApplySeatOnClient(newSeat);
        }

        private void ApplySeatOnClient(int idx)
        {
            // Host already seated this player through the server path.
            if (NetworkServer.active) return;
            StartCoroutine(ApplySeatWhenReady(idx));
        }

        private System.Collections.IEnumerator ApplySeatWhenReady(int idx)
        {
            // SeatManager/chairs may not exist yet right after scene load.
            float deadline = Time.time + 15f;
            while (Time.time < deadline)
            {
                var seatMgr = SeatManager.Instance;
                if (seatMgr != null && idx < seatMgr.allChairs.Count && seatMgr.allChairs.Count > 0)
                {
                    if (seatMgr.allChairs[idx].occupant != gameObject)
                        seatMgr.RequestSeat(gameObject, seatMgr.allChairs[idx]);
                    yield break;
                }
                yield return null;
            }
            Debug.LogWarning($"[PlayerNetworkSync] Could not apply seat {idx}: SeatManager/chairs never became available.");
        }

        // ──────────────────────── SERVER → all clients ────────────────────

        [ClientRpc]
        public void RpcSetTurn(bool canPlay)
        {
            if (_playerLocal == null || _playerLocal.player == null) return;
            _playerLocal.player.canPlayCard = canPlay;

            // Pure clients never receive GameManager.OnTurnStarted (server-only event),
            // so the turn label and HUD action buttons (Envido/Truco/Flor) are driven
            // from here. UpdateTurnState hides the label when it is not your turn.
            if (!NetworkServer.active && isLocalPlayer)
            {
                PlayerHUD.Instance?.UpdateTurnState(canPlay);
                if (canPlay)
                    PlayerHUD.Instance?.NotifyEventLocal("¡TU TURNO!", 2.2f);
            }
        }

        [ClientRpc]
        public void RpcSyncTurnTimer(int secondsRemaining)
        {
            if (NetworkServer.active) return;
            PlayerHUD.Instance?.UpdateTurnTimer(secondsRemaining);
        }

        [ClientRpc]
        public void RpcSyncActiveTurnSeat(int activeSeatIndex)
        {
            GameManager.Instance?.UpdateTurnSeatVisuals(activeSeatIndex);
        }

        [ClientRpc]
        public void RpcSyncHandStatus(string manoName, string trucoLabel, string trucoOwner, int envidoPoints, bool florActive)
        {
            PlayerHUD.Instance?.UpdateHandStatusStrip(manoName, trucoLabel, trucoOwner, envidoPoints, florActive);
        }

        [ClientRpc]
        public void RpcSyncMaxPoints(int maxPoints)
        {
            if (NetworkServer.active) return;
            if (GameManager.Instance != null && maxPoints > 0)
                GameManager.Instance.maxPoints = maxPoints;
        }

        [ClientRpc]
        public void RpcSyncScores(int s1, int s2, int r1, int r2)
        {
            if (NetworkServer.active) return; // host already applied them
            if (GameManager.Instance == null || GameManager.Instance.teams.Count < 2) return;
            GameManager.Instance.teams[0].teamScore = s1;
            GameManager.Instance.teams[1].teamScore = s2;
            GameManager.Instance.teams[0].roundsWon = r1;
            GameManager.Instance.teams[1].roundsWon = r2;
            PlayerHUD.Instance?.UpdateScore(s1, s2, r1, r2);
        }

        [ClientRpc]
        public void RpcBroadcastCardOnTable(int cardDbId, int cardValue, string cardSuit, int seatIndex, bool isBurned)
        {
            if (NetworkServer.active) return;
            if (TableManager.Instance == null || SeatManager.Instance == null) return;
            if (seatIndex < 0 || seatIndex >= SeatManager.Instance.allChairs.Count) return;
            // Burned cards arrive scrubbed (value 0, no suit): SpawnCard3D lays them
            // face-down and shows the card back.
            var card = new Card { dbId = cardDbId, value = cardValue, suit = cardSuit, isBurned = isBurned };
            var chair = SeatManager.Instance.allChairs[seatIndex];
            if (chair?.occupant != null)
            {
                TableManager.Instance.SpawnCard3D(card, chair.occupant);

                // A remote player's placeholder hand loses one card back; the local
                // player's own card was already hidden by PlayCardToTable.
                var occupantLocal = chair.occupant.GetComponent<PlayerLocal>();
                if (occupantLocal == null || !occupantLocal.isLocalPlayer)
                    chair.occupant.GetComponent<CardsHandler>()?.RemoveRenderedCard(cardDbId, fallbackToLast: true);
            }
        }

        /// <summary>Server→clients: vira card + deck position so pure clients can render them
        /// and compute their local envido score.</summary>
        [ClientRpc]
        public void RpcSyncVira(int value, string suit, int dbId, int dealerSeatIndex)
        {
            if (NetworkServer.active) return;
            var vira = new Card { value = value, suit = suit, dbId = dbId };
            vira.realValue = TrucoRules.GetCardRealValue(vira, vira);

            if (DeckCreator.Instance != null)
                DeckCreator.Instance.cardVira = vira;

            if (TableManager.Instance != null)
            {
                TableManager.Instance.SpawnDeck3D(dealerSeatIndex);
                TableManager.Instance.SpawnVira3D(vira, dealerSeatIndex);
            }

            // Con mano y vira conocidas, el cliente ya puede evaluar su propia Flor —
            // el server solo lo hace en su máquina, así que haveFlower quedaba en false
            // acá y nunca aparecían las opciones de Flor.
            Object.FindAnyObjectByType<Code.GameLogic.Announcement.FlorAnnouncement>()?.CanDeclareFlower();
        }

        /// <summary>Server→clients: clear this player's rendered hand before a new deal.</summary>
        [ClientRpc]
        public void RpcClearHand()
        {
            if (NetworkServer.active) return; // the server already cleared the authoritative hand
            _cardsHandler?.ClearCards();
        }

        /// <summary>Server→clients: this player was dealt a card. Remote viewers render a
        /// hidden placeholder (value 0, no suit) so opponents' hands are visible as card
        /// backs without leaking their values. The owner gets the real hand via TargetRpc.</summary>
        [ClientRpc]
        public void RpcDealHiddenCard()
        {
            if (NetworkServer.active) return; // host renders the real cards server-side
            if (isLocalPlayer) return;        // own hand arrives via TargetReceiveHand
            _cardsHandler?.ReceiveSingleCard(new Card { value = 0, suit = "", dbId = -1 });
        }

        /// <summary>Server→clients: an announcement was sung — mirror the "called this
        /// hand" flag so HUD buttons hide (e.g. envido is unavailable once flor is sung).</summary>
        [ClientRpc]
        public void RpcAnnouncementCalled(int announceStateInt)
        {
            if (NetworkServer.active) return; // the server already marked it
            var manager = Object.FindAnyObjectByType<AnnouncementManager>();
            manager?.MarkAnnouncementCalled((AnnounceState)announceStateInt);
        }

        /// <summary>Server→this client only: HUD notification (e.g. a rejected action).</summary>
        [TargetRpc]
        public void TargetHudNotify(NetworkConnectionToClient target, string message, float duration)
        {
            PlayerHUD.Instance?.NotifyEventLocal(message, duration);
        }

        /// <summary>Server→clients: baza actual. El HUD del cliente la necesita para
        /// ocultar Envido/Flor fuera de la primera baza (antes su round quedaba en 0).</summary>
        [ClientRpc]
        public void RpcSyncRound(int round)
        {
            if (NetworkServer.active) return; // el host ya la tiene
            if (GameManager.Instance == null) return;
            GameManager.Instance.round = round;

            var pl = _playerLocal;
            if (isLocalPlayer && pl != null && pl.player != null)
                PlayerHUD.Instance?.RefreshActionButtons(pl.player.canPlayCard);
        }

        /// <summary>Server→clients: new hand started — reset local announcement state
        /// (called-this-hand flags, truco level) so HUD buttons reappear.</summary>
        [ClientRpc]
        public void RpcResetAnnouncements()
        {
            if (NetworkServer.active) return; // the server already ran ResetState
            if (GameManager.Instance != null) GameManager.Instance.lastTrucoTeamIndex = 0;
            Object.FindAnyObjectByType<AnnouncementManager>()?.ResetState();
        }

        /// <summary>Server→clients: a truco was accepted — sync owner team and level.</summary>
        [ClientRpc]
        public void RpcSyncTrucoState(int lastTrucoTeamIndex, int trucoLevel, bool trucoCalled)
        {
            if (NetworkServer.active) return;
            if (GameManager.Instance != null) GameManager.Instance.lastTrucoTeamIndex = lastTrucoTeamIndex;
            Object.FindAnyObjectByType<AnnouncementManager>()?.ApplyTrucoStateFromServer(trucoCalled, trucoLevel);
        }

        /// <summary>Server→clients: update the "envido points at stake" HUD indicator.</summary>
        [ClientRpc]
        public void RpcEnvidoStake(int points, bool visible)
        {
            if (NetworkServer.active) return; // host updates its HUD directly
            PlayerHUD.Instance?.ShowEnvidoStake(visible, points);
        }

        /// <summary>Server→clients: sync who is thinking/responding to an announcement.</summary>
        [ClientRpc]
        public void RpcSyncWaitingResponse(int responderSeat, string responderName)
        {
            if (NetworkServer.active) return; // host already updated directly
            if (PlayerHUD.Instance == null) return;

            if (responderSeat < 0)
            {
                PlayerHUD.Instance.ShowWaitingResponse(false);
                return;
            }

            var localPl = GameManager.Instance?.localPlayer;
            int localSeat = (localPl != null && SeatManager.Instance != null)
                ? SeatManager.Instance.GetPlayerSeatIndex(localPl.gameObject)
                : -1;

            if (localSeat == responderSeat)
            {
                PlayerHUD.Instance.ShowWaitingResponse(false);
                return;
            }

            bool isTeammate = false;
            if (SeatManager.Instance != null && responderSeat >= 0 && responderSeat < SeatManager.Instance.allChairs.Count)
            {
                var respOccupant = SeatManager.Instance.allChairs[responderSeat].occupant;
                if (respOccupant != null && localPl != null && localPl.player != null && localPl.player.team != null && GameManager.Instance != null)
                {
                    var p = respOccupant.GetComponent<Code.Player.Player>();
                    var npc = respOccupant.GetComponent<NPCPlayer>();
                    var team = p != null ? p.team : npc?.team;
                    if (team != null)
                    {
                        isTeammate = (GameManager.Instance.GetTeamIndex(team) == GameManager.Instance.GetTeamIndex(localPl.player.team));
                    }
                }
            }

            PlayerHUD.Instance.ShowWaitingResponse(true, responderName, isTeammate);
        }

        /// <summary>Server→clients: end of hand — sweep table cards and vira into the deck.</summary>
        [ClientRpc]
        public void RpcAnimateCardsToDeck()
        {
            if (NetworkServer.active) return; // the host runs the original animation
            TableManager.Instance?.AnimateCardsToDeck();
        }

        /// <summary>Server→clients: mirror of host-side PlayerHUD.NotifyEvent.</summary>
        [ClientRpc]
        public void RpcHudNotify(string message, float duration)
        {
            if (NetworkServer.active) return; // host already displayed it
            PlayerHUD.Instance?.NotifyEventLocal(message, duration);
        }

        /// <summary>Server→clients: the match is over. Each pure client shows the
        /// rematch/exit modal locally instead of waiting for the host's disconnect.</summary>
        [ClientRpc]
        public void RpcMatchEnded(string winnerText, int winningTeamIndex)
        {
            if (NetworkServer.active) return; // the host shows the modal via GameManager

            Code.Persistence.MatchSessionTracker.ClearSession();

            var localPl = GameManager.Instance != null ? GameManager.Instance.GetLocalHumanPlayer() : null;
            if (localPl != null && winningTeamIndex >= 0)
            {
                var localSync = localPl.GetComponent<PlayerNetworkSync>();
                int myTeam = localSync != null ? localSync.teamIndex : -1;
                if (myTeam >= 0)
                {
                    bool isVictory = (myTeam == winningTeamIndex);
                    Code.Core.TrucoAudioService.PlayMatchResult(isVictory);
                    Code.Persistence.CloudAuthManager.Instance?.RecordMatchEnd(isVictory);
                }
            }

            StartCoroutine(ShowMatchEndModalDelayed(winnerText));
        }

        private System.Collections.IEnumerator ShowMatchEndModalDelayed(string winnerText)
        {
            // Dejar ver el banner de victoria y las cartas antes de tapar con el modal.
            yield return new WaitForSeconds(3.0f);
            PlayerHUD.Instance?.ShowMatchEndModal(winnerText);
        }

        /// <summary>Client→server: this player wants a rematch. The host sees the
        /// request through the mirrored HUD notification and decides.</summary>
        [Command]
        public void CmdRequestRematch()
        {
            string requester = string.IsNullOrWhiteSpace(playerName) ? "Un jugador" : playerName;
            PlayerHUD.Instance?.NotifyEvent($"¡{requester.ToUpper()} QUIERE REVANCHA!", 4f);
        }

        // ──────────────────────── SERVER → this client only ───────────────

        [TargetRpc]
        public void TargetReceiveHand(NetworkConnectionToClient target, List<CardNetData> cards)
        {
            if (NetworkServer.active) return; // host hand is dealt by the server loop itself
            if (_cardsHandler == null) return;
            _pendingPlays.Clear();
            _cardsHandler.ClearCards();
            foreach (var nd in cards)
            {
                var card = nd.ToCard();
                _cardsHandler.ReceiveSingleCard(card);
            }
        }

        [TargetRpc]
        public void TargetSyncPlayerInfo(NetworkConnectionToClient target, string playerName, int teamIndex, string team1Name, string team2Name)
        {
            if (NetworkServer.active) return;
            if (_playerLocal == null || _playerLocal.player == null) return;
            _playerLocal.player.playerName = playerName;
            if (!string.IsNullOrEmpty(team1Name)) _cachedTeam1Name = team1Name;
            if (!string.IsNullOrEmpty(team2Name)) _cachedTeam2Name = team2Name;

            if (GameManager.Instance != null && GameManager.Instance.teams.Count >= 2)
            {
                if (teamIndex >= 0 && teamIndex < GameManager.Instance.teams.Count)
                    _playerLocal.player.team = GameManager.Instance.teams[teamIndex];

                if (!string.IsNullOrEmpty(team1Name)) GameManager.Instance.teams[0].teamName = team1Name;
                if (!string.IsNullOrEmpty(team2Name)) GameManager.Instance.teams[1].teamName = team2Name;
            }
            PlayerHUD.Instance?.RefreshTeamLabel();
        }

        /// <summary>Server→this client: an opponent announced; show the response UI.</summary>
        [TargetRpc]
        public void TargetShowResponseButtons(NetworkConnectionToClient target, int announceStateInt, string announcerName)
        {
            if (NetworkServer.active) return;
            var manager = Object.FindAnyObjectByType<AnnouncementManager>();
            if (manager == null) return;
            manager.ShowResponseButtonsFromServer((AnnounceState)announceStateInt, announcerName);
        }

        /// <summary>
        /// Server→this client: sincroniza el estado completo de la partida en curso
        /// cuando el jugador se reconecta tras una desconexión accidental.
        /// </summary>
        [TargetRpc]
        public void TargetSyncReconnectedState(
            NetworkConnectionToClient target,
            int mySeat,
            int currentRound,
            int scoreTeam1,
            int scoreTeam2,
            int roundsWonTeam1,
            int roundsWonTeam2,
            int activeTurnSeat,
            int viraValue,
            string viraSuit,
            int viraDbId,
            int dealerSeat)
        {
            if (NetworkServer.active) return;
            Debug.Log($"[PlayerNetworkSync] Sincronizando estado reconectado: Silla {mySeat}, Ronda {currentRound}, Puntos {scoreTeam1}-{scoreTeam2}, Turno Silla {activeTurnSeat}");

            if (GameManager.Instance != null && GameManager.Instance.teams.Count >= 2)
            {
                GameManager.Instance.round = currentRound;
                GameManager.Instance.teams[0].teamScore = scoreTeam1;
                GameManager.Instance.teams[1].teamScore = scoreTeam2;
                GameManager.Instance.teams[0].roundsWon = roundsWonTeam1;
                GameManager.Instance.teams[1].roundsWon = roundsWonTeam2;
                PlayerHUD.Instance?.UpdateScore(scoreTeam1, scoreTeam2, roundsWonTeam1, roundsWonTeam2);
            }

            if (DeckCreator.Instance != null && !string.IsNullOrEmpty(viraSuit))
            {
                var vira = new Card { value = viraValue, suit = viraSuit, dbId = viraDbId };
                vira.realValue = TrucoRules.GetCardRealValue(vira, vira);
                DeckCreator.Instance.cardVira = vira;

                if (TableManager.Instance != null)
                {
                    TableManager.Instance.SpawnDeck3D(dealerSeat);
                    TableManager.Instance.SpawnVira3D(vira, dealerSeat);
                }

                Object.FindAnyObjectByType<Code.GameLogic.Announcement.FlorAnnouncement>()?.CanDeclareFlower();
            }

            int resolvedSeat = mySeat >= 0 ? mySeat : seatIndex;
            bool isMyTurn = (resolvedSeat >= 0 && activeTurnSeat == resolvedSeat);
            if (_playerLocal != null && _playerLocal.player != null)
            {
                _playerLocal.player.canPlayCard = isMyTurn;
                if (isLocalPlayer)
                    PlayerHUD.Instance?.UpdateTurnState(isMyTurn);
            }

            if (isLocalPlayer)
                PlayerHUD.Instance?.NotifyEventLocal("¡TE HAS RECONECTADO CON ÉXITO!", 4f);
        }

        /// <summary>Server→this client: muestra en la mesa una carta que ya fue jugada en esta baza.</summary>
        [TargetRpc]
        public void TargetSyncCardOnTable(NetworkConnectionToClient target, int cardDbId, int cardValue, string cardSuit, int cardSeatIndex, bool isBurned)
        {
            if (NetworkServer.active) return;
            StartCoroutine(SyncCardOnTableWhenReady(cardDbId, cardValue, cardSuit, cardSeatIndex, isBurned));
        }

        private System.Collections.IEnumerator SyncCardOnTableWhenReady(int cardDbId, int cardValue, string cardSuit, int cardSeatIndex, bool isBurned)
        {
            float deadline = Time.time + 5f;
            while (Time.time < deadline)
            {
                if (TableManager.Instance != null && SeatManager.Instance != null &&
                    cardSeatIndex >= 0 && cardSeatIndex < SeatManager.Instance.allChairs.Count &&
                    SeatManager.Instance.allChairs[cardSeatIndex]?.occupant != null)
                {
                    var card = new Card { dbId = cardDbId, value = cardValue, suit = cardSuit, isBurned = isBurned };
                    TableManager.Instance.SpawnCard3D(card, SeatManager.Instance.allChairs[cardSeatIndex].occupant);
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>Server→this client: renderiza los dorsos de las cartas que aún tienen los demás jugadores al reconectar.</summary>
        [TargetRpc]
        public void TargetSyncOpponentHiddenCards(NetworkConnectionToClient target, int opponentSeatIndex, int cardCount)
        {
            if (NetworkServer.active) return;
            StartCoroutine(SyncOpponentHiddenCardsWhenReady(opponentSeatIndex, cardCount));
        }

        private System.Collections.IEnumerator SyncOpponentHiddenCardsWhenReady(int opponentSeatIndex, int cardCount)
        {
            float deadline = Time.time + 5f;
            while (Time.time < deadline)
            {
                if (SeatManager.Instance != null && opponentSeatIndex >= 0 && opponentSeatIndex < SeatManager.Instance.allChairs.Count)
                {
                    var occ = SeatManager.Instance.allChairs[opponentSeatIndex]?.occupant;
                    if (occ != null)
                    {
                        var ch = occ.GetComponent<CardsHandler>();
                        if (ch != null)
                        {
                            ch.ClearCards();
                            for (int i = 0; i < cardCount; i++)
                                ch.ReceiveSingleCard(new Card { value = 0, suit = "", dbId = -1 });
                        }
                        yield break;
                    }
                }
                yield return null;
            }
        }

        // ──────────────────────── CLIENT → server ─────────────────────────

        [Command]
        public void CmdPlayCard(int cardDbId, int cardValue, string cardSuit, bool isBurned)
        {
            if (!isServer) return;

            var playerComp = GetComponent<Code.Player.Player>();
            bool handResolved = GameManager.Instance != null && GameManager.Instance.isHandResolved;
            bool announcementPending = GameManager.Instance != null && GameManager.Instance.isAnnouncementPending;
            if (playerComp == null || !playerComp.canPlayCard || announcementPending || handResolved)
            {
                RejectPlay(cardDbId, playerComp != null && playerComp.canPlayCard && !announcementPending && !handResolved);
                return;
            }

            // La carta tiene que seguir en la mano real de este jugador (la mano que el
            // servidor renderiza). Antes, si no aparecía, se inventaba una carta nueva
            // con los datos del cliente: se podía jugar una carta repetida o ajena.
            Card card = null;
            if (_cardsHandler != null)
            {
                foreach (var c in _cardsHandler.GetCurrentCardsInHand())
                {
                    if (c != null && c.dbId == cardDbId) { card = c; break; }
                }
            }

            if (card == null || TableManager.Instance == null)
            {
                Debug.LogWarning($"[PlayerNetworkSync] CmdPlayCard rechazado: carta={cardDbId}, tableReady={TableManager.Instance != null} para {playerName}.");
                RejectPlay(cardDbId, playerComp.canPlayCard);
                return;
            }

            card.isBurned = isBurned;
            TableManager.Instance.PlaceCard(card, gameObject);
        }

        [Server]
        private void RejectPlay(int cardDbId, bool canPlay)
        {
            if (connectionToClient == null || connectionToClient is LocalConnectionToClient) return;
            TargetRejectPlayCard(connectionToClient, cardDbId, canPlay);
        }

        // ──────────────────────── Pending play (pure client) ───────────────

        private readonly Dictionary<int, CardInteraction> _pendingPlays = new Dictionary<int, CardInteraction>();

        /// <summary>Client: remember a card sent to the server so it can be restored if rejected.</summary>
        public void RegisterPendingPlay(CardInteraction interaction)
        {
            if (interaction == null || interaction.Card == null) return;
            _pendingPlays[interaction.Card.dbId] = interaction;
        }

        /// <summary>Server→this client: the play was rejected; put the card back in the hand
        /// and resync the turn flag with the server's real value.</summary>
        [TargetRpc]
        public void TargetRejectPlayCard(NetworkConnectionToClient target, int cardDbId, bool canPlay)
        {
            if (_pendingPlays.TryGetValue(cardDbId, out var interaction))
            {
                _pendingPlays.Remove(cardDbId);
                if (interaction != null) interaction.RestoreToHand();
            }

            if (_playerLocal != null && _playerLocal.player != null)
            {
                _playerLocal.player.canPlayCard = canPlay;
                if (isLocalPlayer) PlayerHUD.Instance?.UpdateTurnState(canPlay);
            }

            JuiceVFXManager.Instance?.DenyActionFeedback();
        }

        [Command]
        public void CmdSendAnnouncement(int announceStateInt)
        {
            if (!isServer) return;
            var manager = Object.FindAnyObjectByType<AnnouncementManager>();
            if (manager == null) return;

            var state = (AnnounceState)announceStateInt;
            manager.ReceiveAnnounceFromHumanPlayer(state, gameObject);
        }

        /// <summary>Client→server: response to an announcement (Quiero / No quiero / re-raise).
        /// extraStones: slider value when re-raising envido (ignored otherwise).</summary>
        [Command]
        public void CmdRespondAnnouncement(string buttonName, int extraStones)
        {
            if (!isServer) return;
            var manager = Object.FindAnyObjectByType<AnnouncementManager>();
            if (manager == null) return;
            manager.ReceiveResponseFromHumanPlayer(buttonName, gameObject, Mathf.Max(0, extraStones));
        }
    }

    /// <summary>
    /// Serializable card representation for TargetRpc (Card has non-serializable fields).
    /// </summary>
    public struct CardNetData
    {
        public int    DbId;
        public int    Value;
        public string Suit;

        public Card ToCard() => new Card { dbId = DbId, value = Value, suit = Suit };

        public static CardNetData From(Card c) => new CardNetData { DbId = c.dbId, Value = c.value, Suit = c.suit };
    }
}
