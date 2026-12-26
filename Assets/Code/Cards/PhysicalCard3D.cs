using UnityEngine;
using Code.Player;
using Code.GameLogic;
using System.Linq;

namespace Code.Cards
{
    public class PhysicalCard3D : MonoBehaviour, IInteractable
    {
        [Header("Visual References")]
        public SpriteRenderer cardImageRenderer; // Opción A: Usar SpriteRenderer
        public MeshRenderer cardMeshRenderer;    // Opción B: Usar Material/MeshRenderer

        public int cardValue;
        public string cardSuit;
        public int cardDbId;
        public PlayerLocal owner;
        public Card cardReference;
        public JuicyCardAnimator animator { get; private set; }

        private static CardDatabase _cachedDatabase;
        private Material _instancedMaterial;
        private bool _visualsInitialized;

        private static CardDatabase GetDatabase()
        {
            if (_cachedDatabase == null)
            {
                _cachedDatabase = Resources.Load<CardDatabase>("CardDatabase");
                if (_cachedDatabase != null) _cachedDatabase.Initialize();
            }
            return _cachedDatabase;
        }

        private Material GetOrCreateCardMaterial()
        {
            if (cardMeshRenderer == null) return null;
            if (_instancedMaterial == null)
            {
                _instancedMaterial = cardMeshRenderer.material;
            }
            return _instancedMaterial;
        }

        private void OnDestroy()
        {
            if (_instancedMaterial != null)
            {
                Destroy(_instancedMaterial);
                _instancedMaterial = null;
            }
        }

        private void Awake()
        {
            animator = GetComponent<JuicyCardAnimator>();
            if (animator == null)
            {
                animator = gameObject.AddComponent<JuicyCardAnimator>();
            }

            var existingCollider = GetComponent<Collider>();
            if (existingCollider == null)
            {
                var col = gameObject.AddComponent<BoxCollider>();
                var renderer = GetComponentInChildren<Renderer>();
                if (renderer != null)
                {
                    // Convert world bounds to local size
                    col.size = transform.InverseTransformVector(renderer.bounds.size);
                    col.center = transform.InverseTransformPoint(renderer.bounds.center);
                    // Ensure a minimum thickness for the Z axis
                    if (Mathf.Abs(col.size.z) < 0.01f)
                    {
                        var size = col.size;
                        size.z = 0.01f;
                        col.size = size;
                    }
                }
                else
                {
                    col.size = new Vector3(1f, 1.5f, 0.01f);
                }
            }
            else if (existingCollider is MeshCollider meshCollider)
            {
                // Unity SILENTLY DISABLES MeshColliders that are triggers but not convex!
                if (meshCollider.isTrigger && !meshCollider.convex)
                {
                    meshCollider.convex = true;
                }
            }
        }

        private void Start()
        {
            if (!_visualsInitialized)
                UpdateVisuals();
        }

        private void UpdateVisuals()
        {
            _visualsInitialized = true;
            var db = GetDatabase();
            if (db != null)
            {
                var allCards = db.GetAllCards();

                if (string.IsNullOrEmpty(cardSuit) || cardValue == 0)
                {
                    ShowCardBack(allCards);
                    return;
                }

                // Buscar por valor y palo para que sea 100% robusto y no dependa de IDs
                var data = allCards.FirstOrDefault(c => c.suit.ToString() == cardSuit && c.value == cardValue);
                if (data != null)
                {
                    if (data.cardSprite != null)
                    {
                        // Opción A: Si usa SpriteRenderer
                        if (cardImageRenderer != null)
                        {
                            cardImageRenderer.sprite = data.cardSprite;
                        }

                        // Opción B: Si prefiere usar un Material (MeshRenderer)
                        Material mat = GetOrCreateCardMaterial();
                        if (mat != null)
                        {
                            Rect spriteRect = data.cardSprite.rect;
                            float texWidth = data.cardSprite.texture.width;
                            float texHeight = data.cardSprite.texture.height;

                            Vector2 scale = new Vector2(spriteRect.width / texWidth, spriteRect.height / texHeight);
                            Vector2 offset = new Vector2(spriteRect.x / texWidth, spriteRect.y / texHeight);

                            // Intentamos asignar a todas las propiedades de textura comunes (incluido MK Toon)
                            string[] targetProperties = { "_BaseMap", "_MainTex", "_AlbedoMap", "_AlbedoTex", "_BaseColorMap", "_Albedo" };
                            bool textureAssigned = false;
                            foreach (string prop in targetProperties)
                            {
                                if (mat.HasProperty(prop))
                                {
                                    mat.SetTexture(prop, data.cardSprite.texture);
                                    mat.SetTextureScale(prop, scale);
                                    mat.SetTextureOffset(prop, offset);
                                    textureAssigned = true;
                                }
                            }

                            if (textureAssigned)
                            {
                                // Para MK Toon, es necesario habilitar explícitamente el keyword de albedo map
                                mat.EnableKeyword("_MK_ALBEDO_MAP");
                            }

                            // Limpiamos los tintes de color en las propiedades de color comunes
                            string[] colorProperties = { "_BaseColor", "_Color", "_AlbedoColor", "_ColorTint" };
                            foreach (string prop in colorProperties)
                            {
                                if (mat.HasProperty(prop))
                                {
                                    mat.SetColor(prop, Color.white);
                                }
                            }
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"[PhysicalCard3D] El CardData para {cardValue} de {cardSuit} tiene cardSprite = NULL");
                    }
                }
                else
                {
                    Debug.LogWarning($"[PhysicalCard3D] No se encontró CardData para {cardValue} de {cardSuit} en la base de datos.");
                }
            }
            else
            {
                Debug.LogError("[PhysicalCard3D] No se pudo cargar CardDatabase desde Resources.");
            }
        }

        private void ShowCardBack(System.Collections.Generic.List<CardData> allCards)
        {
            if (allCards != null && allCards.Count > 0 && allCards[0].cardSprite != null)
            {
                Material mat = GetOrCreateCardMaterial();
                if (mat != null)
                {
                    Texture2D tex = allCards[0].cardSprite.texture;

                    // El reverso con diseño (Back_1) está en la posición x: 80, y: 0, w: 80, h: 122 en un sheet de 960x610
                    Vector2 scale = new Vector2(80f / 960f, 122f / 610f);
                    Vector2 offset = new Vector2(80f / 960f, 0f);

                    string[] targetProperties = { "_BaseMap", "_MainTex", "_AlbedoMap", "_AlbedoTex", "_BaseColorMap", "_Albedo" };
                    bool textureAssigned = false;
                    foreach (string prop in targetProperties)
                    {
                        if (mat.HasProperty(prop))
                        {
                            mat.SetTexture(prop, tex);
                            mat.SetTextureScale(prop, scale);
                            mat.SetTextureOffset(prop, offset);
                            textureAssigned = true;
                        }
                    }

                    if (textureAssigned)
                    {
                        mat.EnableKeyword("_MK_ALBEDO_MAP");
                    }

                    int backIdx = Code.Persistence.CloudAuthManager.Instance?.CurrentPlayer?.selectedCardBack ?? 0;
                    Color backTint = backIdx switch
                    {
                        1 => new Color(1f, 0.88f, 0.52f, 1f),
                        2 => new Color(0.70f, 0.86f, 1f, 1f),
                        _ => Color.white
                    };

                    string[] colorProperties = { "_BaseColor", "_Color", "_AlbedoColor", "_ColorTint" };
                    foreach (string prop in colorProperties)
                    {
                        if (mat.HasProperty(prop))
                        {
                            mat.SetColor(prop, backTint);
                        }
                    }
                }
            }
            else
            {
                Debug.LogWarning("[PhysicalCard3D] No se pudo cargar la textura para el reverso porque la base de datos está vacía.");
            }
        }

        // [Server]
        public void SetupCard(Card card, int value, string suit, int dbId = 0)
        {
            cardReference = card;
            cardValue = value;
            cardSuit = suit;
            cardDbId = dbId;
            UpdateVisuals();
        }

        // [Server]
        public void SetupCard(int value, string suit, int dbId = 0)
        {
            SetupCard(null, value, suit, dbId);
        }

        public string GetInteractText()
        {
            var deckCreator = FindAnyObjectByType<Code.GameLogic.DeckCreator>();
            if (deckCreator != null && deckCreator.cardVira != null)
            {
                int realValue = Code.GameLogic.TrucoRules.GetCardRealValue(cardReference, deckCreator.cardVira);
                if (realValue == 100) return $"Jugar Perico ({cardValue} de {cardSuit})";
                if (realValue == 99) return $"Jugar Perica ({cardValue} de {cardSuit})";
            }
            return $"Jugar {cardValue} de {cardSuit}";
        }

        public void Interact(GameObject interactor)
        {
            var cardInteraction = GetComponent<CardInteraction>();
            if (cardInteraction != null)
            {
                cardInteraction.HandleClick();
                return;
            }

            PlayerLocal interactorPlayer = interactor != null ? interactor.GetComponentInParent<PlayerLocal>() : null;
            if (interactorPlayer == null || !interactorPlayer.isLocalPlayer)
                return;

            if (owner != null && interactorPlayer == owner)
            {
                if (GameManager.Instance != null && GameManager.Instance.isAnnouncementPending)
                    return;

                if (owner.player == null || !owner.player.canPlayCard)
                    return;

                Card cardToPlay = cardReference;
                if (cardToPlay == null)
                {
                    cardToPlay = new Code.GameLogic.Card(cardValue, cardSuit) { dbId = cardDbId };
                }

                owner.player.canPlayCard = false;
                if (owner.cardsHandler != null)
                    owner.cardsHandler.Cards.Remove(gameObject);

                // In multiplayer pure client: route through server Command
                if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
                {
                    var netSync = owner.GetComponent<Code.Networking.PlayerNetworkSync>();
                    if (netSync == null) return;
                    netSync.CmdPlayCard(cardToPlay.dbId, cardToPlay.value, cardToPlay.suit, false);
                    gameObject.SetActive(false);
                    return;
                }

                Code.GameLogic.Architecture.ICommand playCommand = new Code.GameLogic.Architecture.PlayCardCommand(cardToPlay, owner.gameObject, transform.position);
                playCommand.Execute();
                
                Destroy(gameObject);
            }
        }
    }
}
