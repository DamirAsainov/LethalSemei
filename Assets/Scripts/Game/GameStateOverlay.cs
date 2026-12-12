using Mirror;
using UnityEngine;

namespace MangilikDays.Core
{
    /// <summary>
    /// Временная отладочная плашка: день, фаза, число игроков и кнопка «следующая фаза» для хоста.
    /// Показывается только в редакторе и Development-сборках. Нужна, чтобы проверить сеть вчетвером
    /// без настройки интерфейса; позже заменяется настоящим UI.
    /// </summary>
    public class GameStateOverlay : MonoBehaviour
    {
        [SerializeField] private bool visible = true;

        private void OnGUI()
        {
            if (!visible || !(Application.isEditor || Debug.isDebugBuild)) return;
            if (!NetworkClient.active) return;

            GameState state = GameState.Instance;
            GUILayout.BeginArea(new Rect(10, 10, 260, 180), GUI.skin.box);

            if (state == null)
            {
                GUILayout.Label("GameState не найден в сцене");
            }
            else
            {
                GUILayout.Label($"День {state.Day}  |  Фаза: {state.Phase}");
                GUILayout.Label($"Зона: {state.Zone}  |  Игроки: {state.PlayerCount}/{state.MaxPlayers}");

                GUILayout.Label($"Бак: {state.Fuel} л  |  Тенге: {state.Money}");
                GUILayout.Label($"Квота: {state.QuotaCollected} / {state.QuotaNeeded}");

                if (NetworkServer.activeHost)
                {
                    if (GUILayout.Button("Следующая фаза (хост)"))
                        state.CmdHostAdvancePhase();
                }
                else
                {
                    GUILayout.Label("Фазы двигает хост");
                }
            }

            GUILayout.EndArea();
        }
    }
}
