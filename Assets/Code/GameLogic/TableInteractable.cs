using Code.Player;
using UnityEngine;

namespace Code.GameLogic
{
    public class TableInteractable : MonoBehaviour, IInteractable
    {
        public string GetInteractText()
        {
            return "Play Card";
        }

        public void Interact(GameObject interactor)
        {
            if (interactor == null) return;
            var playerLocal = interactor.GetComponent<PlayerLocal>();
            if (playerLocal == null || !playerLocal.isLocalPlayer) return;
            if (playerLocal.player == null || !playerLocal.player.canPlayCard) return;
            if (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending) return;

            if (playerLocal.selectedCardInteraction != null)
            {
                playerLocal.selectedCardInteraction.PlayCardToTable();
                playerLocal.selectedCardInteraction = null; // Clear selection
            }
        }
    }
}
