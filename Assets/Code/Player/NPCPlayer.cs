using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Code.GameLogic;
using Code.Cards;

namespace Code.Player
{
    public class NPCPlayer : MonoBehaviour
    {
        public string playerName;
        public Team team;
        public GameObject card3DPrefab;
        public Transform handTransform;
        
        public List<Card> hand = new List<Card>();
        public List<Card> initialHand = new List<Card>();
        private List<GameObject> _visualCards = new List<GameObject>();
        public bool isMyTurn = false;
        public bool haveFlower = false;

        private Coroutine _turnCoroutine;
        private Coroutine _respondCoroutine;

        public void ClearCards()
        {
            hand.Clear();
            initialHand.Clear();
            haveFlower = false;
            isMyTurn = false;
            if (_turnCoroutine != null) StopCoroutine(_turnCoroutine);
            _turnCoroutine = null;
            if (_respondCoroutine != null) StopCoroutine(_respondCoroutine);
            _respondCoroutine = null;
            foreach (var v in _visualCards) if (v != null) Destroy(v);
            _visualCards.Clear();
        }

        public void ReceiveSingleCard(Card card)
        {
            hand.Add(card);
            initialHand.Add(card);

            int i = _visualCards.Count;
            Transform parent = handTransform != null ? handTransform : transform;
            Vector3 localPos;
            Quaternion localRot;

            ChairInteractable chair = null;
            if (SeatManager.Instance != null)
            {
                int seatIndex = SeatManager.Instance.GetPlayerSeatIndex(gameObject);
                if (seatIndex != -1 && SeatManager.Instance.allChairs.Count > seatIndex)
                {
                    chair = SeatManager.Instance.allChairs[seatIndex];
                }
            }

            if (chair != null && chair.handAnchor != null)
            {
                float spacing = chair.cardSpacing != 0 ? chair.cardSpacing : 0.2f;
                Vector3 worldPos = chair.handAnchor.position + chair.handAnchor.right * ((i - 1) * spacing);
                localPos = parent.InverseTransformPoint(worldPos);
                Quaternion worldRot = chair.handAnchor.rotation * Quaternion.Euler((i - 1) * chair.cardRotationOffset.x, (i - 1) * chair.cardRotationOffset.y, (i - 1) * chair.cardRotationOffset.z);
                localRot = Quaternion.Inverse(parent.rotation) * worldRot;
            }
            else
            {
                localPos = new Vector3((i - 1) * 0.2f, 0, 0);
                localRot = Quaternion.Euler(0, 0, 180); // Boca abajo para nosotros
            }

            GameObject c = Instantiate(card3DPrefab, parent);
            _visualCards.Add(c);

            var juicyAnimator = c.GetComponent<JuicyCardAnimator>();
            if (juicyAnimator == null) juicyAnimator = c.AddComponent<JuicyCardAnimator>();

            Vector3 startWorldPos;
            if (TableManager.Instance != null)
            {
                startWorldPos = TableManager.Instance.CurrentDeckPosition;
                startWorldPos.y -= 0.015f; // Animación sale desde debajo del mazo
            }
            else
            {
                startWorldPos = parent.position;
            }

            juicyAnimator.AnimateToHand(startWorldPos, localPos, localRot, 0.5f, 0f);
        }

        public void ReceiveCards(List<Card> cards)
        {
            ClearCards();
            for (int i = 0; i < cards.Count; i++)
            {
                ReceiveSingleCard(cards[i]);
            }
        }

        public void StartTurn()
        {
            if (_turnCoroutine != null) StopCoroutine(_turnCoroutine);
            isMyTurn = true;
            _turnCoroutine = StartCoroutine(NPCLifeCycle());
        }

        private IEnumerator NPCLifeCycle()
        {
            yield return new WaitForSeconds(Random.Range(0.5f, 1.5f));
            if (GameManager.Instance == null || DeckCreator.Instance == null || GameManager.Instance.isHandResolved)
                yield break;

            bool announcementOccurred = false;

            if (GameManager.Instance.isAnnouncementPending)
            {
                announcementOccurred = true;
                while (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending) yield return new WaitForSeconds(0.5f);
            }

            if (GameManager.Instance == null || DeckCreator.Instance == null || GameManager.Instance.isHandResolved)
                yield break;

            var am = FindAnyObjectByType<AnnouncementManager>();

            // 1. Canto en primera ronda
            if (GameManager.Instance.round == 0)
            {
                var vira = DeckCreator.Instance.cardVira;
                if (NPCDecisionMaker.ShouldAnnounceFlor(hand, vira))
                {
                    Announce(AnnounceState.ALey);
                    announcementOccurred = true;
                    while (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending) yield return new WaitForSeconds(0.5f);
                }
                else if (NPCDecisionMaker.ShouldAnnounceEnvido(hand, vira))
                {
                    // Solo evitar Envido si ya se cantó Flor/A Ley en la mesa (sin leer manos ocultas)
                    bool florAlreadySung = am != null && (am.WasAnnouncementCalledThisHand(AnnounceState.Flor)
                        || am.WasAnnouncementCalledThisHand(AnnounceState.ALey));
                    if (!florAlreadySung)
                    {
                        Announce(AnnounceState.Envido);
                        announcementOccurred = true;
                        while (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending) yield return new WaitForSeconds(0.5f);
                    }
                }
            }

            if (GameManager.Instance == null || DeckCreator.Instance == null || GameManager.Instance.isHandResolved)
                yield break;

            // 2. Truco
            var trucoAnnounce = FindAnyObjectByType<Code.GameLogic.Announcement.TrucoAnnouncement>();
            int trucoLevel = trucoAnnounce != null ? trucoAnnounce.acceptAmount : 0;
            if (NPCDecisionMaker.ShouldAnnounceTruco(hand, DeckCreator.Instance.cardVira) && trucoLevel == 0)
            {
                Announce(AnnounceState.Truco);
                announcementOccurred = true;
                while (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending) yield return new WaitForSeconds(0.5f);
            }

            if (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending)
            {
                announcementOccurred = true;
                while (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending) yield return new WaitForSeconds(0.5f);
            }

            if (announcementOccurred)
            {
                yield return new WaitForSeconds(1.5f);
            }

            // 3. Jugar carta
            if (isMyTurn && GameManager.Instance != null && !GameManager.Instance.isHandResolved)
                yield return PlayCard();
        }

        private void Announce(AnnounceState state)
        {
            var am = FindAnyObjectByType<AnnouncementManager>();
            if (am != null) am.ReceiveAnnounceFromNPC(state, gameObject);
        }

        public void HandleOpponentAnnounce(AnnounceState state, GameObject opponent)
        {
            if (_respondCoroutine != null) StopCoroutine(_respondCoroutine);
            _respondCoroutine = StartCoroutine(RespondToAnnounce(state));
        }

        private IEnumerator RespondToAnnounce(AnnounceState state)
        {
            // Si es un canto informativo (Flor o A Ley), no hay "Quiero/No Quiero"
            if (state == AnnounceState.ALey || state == AnnounceState.Flor)
            {
                _respondCoroutine = null;
                yield break;
            }

            yield return new WaitForSeconds(Random.Range(1f, 2.5f));
            _respondCoroutine = null;

            if (GameManager.Instance == null || DeckCreator.Instance == null || GameManager.Instance.isHandResolved)
                yield break;

            var vira = DeckCreator.Instance.cardVira;
            var am = FindAnyObjectByType<AnnouncementManager>();
            if (am == null) yield break;

            if (state == AnnounceState.Envido && NPCDecisionMaker.ShouldAnnounceFlor(hand, vira)
                && !am.WasAnnouncementCalledThisHand(AnnounceState.ALey))
            {
                am.ReceiveAnnounceFromNPC(AnnounceState.ALey, gameObject);
                yield break;
            }

            if (state == AnnounceState.Truco && GameManager.Instance.round == 0
                && !am.WasAnnouncementCalledThisHand(AnnounceState.Envido)
                && !am.WasAnnouncementCalledThisHand(AnnounceState.Flor)
                && !am.WasAnnouncementCalledThisHand(AnnounceState.ALey)
                && NPCDecisionMaker.ShouldAnnounceEnvido(hand, vira))
            {
                am.EnvidoFirstFromNPC(gameObject);
                yield break;
            }

            bool accept = NPCDecisionMaker.ShouldAcceptAnnounce(state.ToString(), hand, vira);
            if (accept)
            {
                am.AcceptFromNPC(gameObject);
            }
            else
            {
                am.DeclineFromNPC(gameObject);
            }
        }

        public void ResetTurnState()
        {
            isMyTurn = false;
            if (_turnCoroutine != null) StopCoroutine(_turnCoroutine);
            _turnCoroutine = null;
            if (_respondCoroutine != null) StopCoroutine(_respondCoroutine);
            _respondCoroutine = null;
        }

        private IEnumerator PlayCard()
        {
            if (hand.Count > 0)
            {
                while (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending)
                {
                    yield return new WaitForSeconds(0.5f);
                }

                if (!isMyTurn || GameManager.Instance == null || GameManager.Instance.isHandResolved)
                {
                    isMyTurn = false;
                    _turnCoroutine = null;
                    yield break;
                }

                Card cardToPlay = NPCDecisionMaker.SelectCardToPlay(hand, TableManager.Instance.CardsInTable, DeckCreator.Instance.cardVira, gameObject);
                if (cardToPlay == null) cardToPlay = hand[0];
                
                hand.Remove(cardToPlay);

                GameObject visualCard = _visualCards.Count > 0 ? _visualCards[0] : null;
                if (_visualCards.Count > 0) _visualCards.RemoveAt(0);
                Vector3? startPos = null;
                if (visualCard != null) 
                {
                    startPos = visualCard.transform.position;
                    Destroy(visualCard);
                }

                // IMPORTANTE: Liberar el turno ANTES de ejecutar el comando que avanza el juego
                isMyTurn = false;
                _turnCoroutine = null;

                var playCommand = new Code.GameLogic.Architecture.PlayCardCommand(cardToPlay, gameObject, startPos);
                playCommand.Execute();
            }
            else
            {
                isMyTurn = false;
                _turnCoroutine = null;
                GameManager.Instance.EndTurn();
            }
            yield return null;
        }
    }
}
