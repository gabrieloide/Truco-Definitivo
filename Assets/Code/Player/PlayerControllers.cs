using System.Collections;
using Code.GameLogic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Code.Player
{
    public class PlayerControllers : MonoBehaviour
    {
        private PlayerLocal _playerLocal;
        private PlayerInput _boundInput;
        private Coroutine _bindRoutine;

        private void Awake()
        {
            _playerLocal = GetComponent<PlayerLocal>();
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            StartBindRoutine();
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            UnbindInput();
        }

        private void OnDestroy()
        {
            UnbindInput();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "GameScene")
            {
                StartBindRoutine();
            }
        }

        private void StartBindRoutine()
        {
            if (_bindRoutine != null) StopCoroutine(_bindRoutine);
            _bindRoutine = StartCoroutine(BindWhenReady());
        }

        // Coroutine: in the multiplayer lobby GameManager doesn't exist until
        // GameScene loads, and on rematch a new GameManager/PlayerInput is created.
        private IEnumerator BindWhenReady()
        {
            // Wait one frame so Mirror finishes setting isLocalPlayer on spawn.
            yield return null;

            if (_playerLocal != null && !_playerLocal.isLocalPlayer)
                yield break;

            while (GameManager.Instance == null || GameManager.Instance.playerInput == null)
                yield return null;

            if (_playerLocal != null && !_playerLocal.isLocalPlayer)
                yield break;

            UnbindInput();
            _boundInput = GameManager.Instance.playerInput;
            _boundInput.Player.Pause.performed += PauseMenu;
        }

        private void UnbindInput()
        {
            if (_bindRoutine != null)
            {
                StopCoroutine(_bindRoutine);
                _bindRoutine = null;
            }
            if (_boundInput != null)
            {
                _boundInput.Player.Pause.performed -= PauseMenu;
                _boundInput = null;
            }
        }

        public void PauseMenu(InputAction.CallbackContext context)
        {
            if (_playerLocal != null && !_playerLocal.isLocalPlayer) return;

            if (PlayerHUD.Instance != null)
            {
                PlayerHUD.Instance.TogglePauseMenu();
            }
        }
    }
}