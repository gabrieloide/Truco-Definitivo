using System;
using Code.Cards;
using Code.GameLogic;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

namespace Code.Player
{
    public class PlayerLocal : MonoBehaviour
    {
        // In singleplayer these are always true.
        // In multiplayer: PlayerNetworkSync (NetworkBehaviour) provides the authoritative values.
        public bool isLocalPlayer => (_netSync != null && (NetworkClient.active || NetworkServer.active)) ? _netSync.isLocalPlayer : true;
        public bool isServer      => !NetworkClient.active || NetworkServer.active;

        private Code.Networking.PlayerNetworkSync _netSync;
        public Player player;
        [HideInInspector] public CardsHandler cardsHandler;
        [HideInInspector] public PlayerControllers playerControllers;
        [FormerlySerializedAs("announcementSystem")] [HideInInspector] public AnnouncementManager announcementManager;
        [HideInInspector] public CardInteraction selectedCardInteraction;


        private void Awake()
        {
            _netSync = GetComponent<Code.Networking.PlayerNetworkSync>();

            if (cardsHandler == null)
                cardsHandler = GetComponent<CardsHandler>();

            if (playerControllers == null)
                playerControllers = gameObject.AddComponent<PlayerControllers>();
            
            // Ensure card interaction is added if missing
            if (GetComponent<PlayerInteract>() == null)
                gameObject.AddComponent<PlayerInteract>();

            if (player == null)
                player = GetComponent<Player>();
            
            // Teams and names are now assigned by GameManager.RunOnlyOnce in singleplayer.
            // In multiplayer, this might need further adjustment, but for now we prioritize stability.
            if (player.playerName == null || player.playerName == "")
            {
                player.playerName = $"Player_{UnityEngine.Random.Range(100, 999)}";
            }

            cardsHandler.enabled = false;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            if (!isLocalPlayer)
                return;

            StartCoroutine(RegisterWhenGameManagerReady());
        }

        // In the multiplayer lobby (MainMenu scene) GameManager doesn't exist yet —
        // it appears when GameScene loads, so registration is deferred, not an error.
        // AddPlayerToServer is idempotent, so a second registration from
        // MyNetworkingManager is harmless.
        private System.Collections.IEnumerator RegisterWhenGameManagerReady()
        {
            while (GameManager.Instance == null)
                yield return null;

            GameManager.Instance.localPlayer = this;
            GameManager.Instance.AddPlayerToServer(this);
        }


        private void Update()
        {
            if (!isLocalPlayer)
                return;

            InitializedHand();
        }

        private void InitializedHand()
        {
            var s = SceneManager.GetActiveScene();

            if (s.name != "GameScene") return;

            if (GameManager.Instance != null)
            {
                GameManager.Instance.isGameScene = true;
                if (GameManager.Instance.localPlayer == null)
                    GameManager.Instance.localPlayer = this;
            }
            if (cardsHandler != null)
                cardsHandler.enabled = true;
        }
    }
}
