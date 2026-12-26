using UnityEngine;

namespace Code.GameLogic.States
{
    public class PlayerTurnState : GameState
    {
        public override void EnterState()
        {
            TableManager.OnCardPlaced += HandleCardPlaced;
            global::Code.Core.GameEventManager.OnAnnounceButtonClicked += HandleAnnounce;
        }

        public override void UpdateState()
        {
        }

        public override void ExitState()
        {
            TableManager.OnCardPlaced -= HandleCardPlaced;
            global::Code.Core.GameEventManager.OnAnnounceButtonClicked -= HandleAnnounce;
        }

        private void HandleCardPlaced(Card card, GameObject player)
        {
            GameManager.Instance.StartCoroutine(DelayedEndTurn());
        }

        private System.Collections.IEnumerator DelayedEndTurn()
        {
            if (GameManager.Instance == null) yield break;

            // El GameManager escala la espera según cuánta gente hay en la mesa.
            yield return new WaitForSeconds(GameManager.Instance.TurnDelay);

            // Si hay un canto pendiente (Envido/Truco/Flor) esperando respuesta, no pasar turno aún.
            while (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending && !GameManager.Instance.isHandResolved)
                yield return null;

            if (GameManager.Instance == null || GameManager.Instance.isHandResolved) yield break;

            // Delega a GameManager para chequear si la baza terminó
            GameManager.Instance.EndTurn();
        }

        private void HandleAnnounce(string announceType)
        {
            var announceManager = UnityEngine.Object.FindAnyObjectByType<global::Code.Player.AnnouncementManager>();
            if (announceManager != null)
            {
                announceManager.SendAnnounceToClient(announceType);
            }
            else
            {
                Debug.LogError("[PlayerTurnState] ERROR: AnnouncementManager no encontrado en la escena al cantar.");
            }
        }
    }
}
