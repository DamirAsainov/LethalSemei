// LethalSemei: one lore note. Created by the editor builder from <map>/notes.json, or by hand (Create → LethalSemei → Записка).
using UnityEngine;

namespace LethalSemei.Notes
{
    public enum NoteKind { Lore, Hint, Clue }

    [CreateAssetMenu(menuName = "LethalSemei/Записка", fileName = "Note")]
    public class NoteData : ScriptableObject
    {
        [Tooltip("Уникальный id внутри карты, например mine_03")] public string id;
        public int order;
        public string title;
        [TextArea(2, 4)] public string heading;     // строка над текстом: «Журнал проходчика, смена третья»
        [TextArea(6, 30)] public string body;        // сам текст; пустая строка = новый абзац, '---' = новая страница
        public string signature;                     // подпись внизу
        public NoteKind kind = NoteKind.Lore;
        [Tooltip("Короткая подсказка, которая попадёт в журнал после прочтения")] public string hint;
        public Sprite picture;                        // необязательная картинка (рисунок, фото)
        public AudioClip voice;                      // необязательная озвучка

        public string[] Pages()
        {
            var text = (body ?? "").Replace("\r", "");
            return text.Split(new[] { "\n---\n", "\n---", "---\n" }, System.StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
