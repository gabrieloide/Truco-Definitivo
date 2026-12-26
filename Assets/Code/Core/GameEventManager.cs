using System;

namespace Code.Core
{
    public static class GameEventManager
    {
        // Eventos de la Interfaz de Usuario (UI -> Lógica)
        public static event Action<string> OnAnnounceButtonClicked;
        public static event Action OnAcceptButtonClicked;
        public static event Action OnDeclineButtonClicked;
        public static event Action OnMoreButtonClicked;
        public static event Action OnEnvidoFirstButtonClicked;

        // Eventos Fuertemente Tipados (UI -> Lógica)
        public static event Action<AnnounceState> OnAnnounceStateClicked;
        public static event Action<Code.Domain.ResponseType> OnResponseButtonClicked;

        // Métodos para emitir eventos desde la UI
        public static void EmitAnnounceButtonClicked(string announceType)
        {
            OnAnnounceButtonClicked?.Invoke(announceType);
            if (!string.IsNullOrEmpty(announceType))
            {
                string normalized = announceType.EndsWith("Button", StringComparison.OrdinalIgnoreCase)
                    ? announceType.Substring(0, announceType.Length - "Button".Length)
                    : announceType;
                if (Enum.TryParse<AnnounceState>(normalized, true, out var parsed))
                {
                    OnAnnounceStateClicked?.Invoke(parsed);
                }
            }
        }

        public static void ClearAll()
        {
            OnAnnounceButtonClicked = null;
            OnAcceptButtonClicked = null;
            OnDeclineButtonClicked = null;
            OnMoreButtonClicked = null;
            OnEnvidoFirstButtonClicked = null;
            OnAnnounceStateClicked = null;
            OnResponseButtonClicked = null;
        }

        public static void EmitAnnounceStateClicked(AnnounceState state)
        {
            OnAnnounceStateClicked?.Invoke(state);
            OnAnnounceButtonClicked?.Invoke(state.ToString());
        }

        public static void EmitAcceptButtonClicked()
        {
            OnAcceptButtonClicked?.Invoke();
            OnResponseButtonClicked?.Invoke(Code.Domain.ResponseType.Quiero);
        }

        public static void EmitDeclineButtonClicked()
        {
            OnDeclineButtonClicked?.Invoke();
            OnResponseButtonClicked?.Invoke(Code.Domain.ResponseType.NoQuiero);
        }

        public static void EmitMoreButtonClicked()
        {
            OnMoreButtonClicked?.Invoke();
            OnResponseButtonClicked?.Invoke(Code.Domain.ResponseType.Mas);
        }

        public static void EmitEnvidoFirstButtonClicked()
        {
            OnEnvidoFirstButtonClicked?.Invoke();
        }
    }
}
