// LethalSemei: all notes of one map + what is revealed when the team has read enough of them.
using System.Collections.Generic;
using UnityEngine;

namespace LethalSemei.Notes
{
    [CreateAssetMenu(menuName = "LethalSemei/База записок карты", fileName = "NoteDatabase")]
    public class NoteDatabase : ScriptableObject
    {
        public string mapId;
        public string mapTitle;
        public List<NoteData> notes = new List<NoteData>();

        [Header("Финал: открывается, когда команда прочитала нужное число записок")]
        public int requiredForReveal = 0;            // 0 = все записки
        public string revealTitle;
        [TextArea(4, 20)] public string revealBody;

        public NoteData Find(string id) => notes.Find(n => n != null && n.id == id);
        public int Required => requiredForReveal > 0 ? Mathf.Min(requiredForReveal, notes.Count) : notes.Count;
    }
}
