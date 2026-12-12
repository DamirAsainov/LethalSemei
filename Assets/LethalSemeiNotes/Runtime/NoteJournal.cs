// LethalSemei: which notes the team has found. Static, so any script can ask or listen.
// In multiplayer the NoteNetworkRelay keeps every client's journal in sync; offline it just works locally.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace LethalSemei.Notes
{
    public static class NoteJournal
    {
        public static NoteDatabase Database { get; private set; }
        static readonly List<string> found = new List<string>();
        static readonly Dictionary<string, string> finders = new Dictionary<string, string>();
        static bool revealed;

        /// <summary>note id, finder name (empty = you)</summary>
        public static event Action<NoteData, string> OnNoteFound;
        public static event Action<NoteDatabase> OnRevealUnlocked;

        public static IReadOnlyList<string> Found => found;
        public static int FoundCount => found.Count;
        public static bool Revealed => revealed;

        public static void Init(NoteDatabase db, bool keepProgress)
        {
            Database = db; found.Clear(); finders.Clear(); revealed = false;
            if (keepProgress && db != null)
            {
                var saved = PlayerPrefs.GetString(Key(db), "");
                foreach (var id in saved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    if (db.Find(id) != null && !found.Contains(id)) found.Add(id);
                revealed = db.notes.Count > 0 && found.Count >= db.Required;
            }
        }

        public static bool IsFound(string id) => found.Contains(id);
        public static string FinderOf(string id) => finders.TryGetValue(id, out var n) ? n : "";

        /// <returns>true if this note was new</returns>
        public static bool MarkFound(string id, string finder)
        {
            if (string.IsNullOrEmpty(id) || found.Contains(id)) return false;
            found.Add(id); finders[id] = finder ?? "";
            var note = Database != null ? Database.Find(id) : null;
            if (Database != null) { PlayerPrefs.SetString(Key(Database), string.Join(",", found)); PlayerPrefs.Save(); }
            OnNoteFound?.Invoke(note, finder ?? "");
            if (!revealed && Database != null && Database.notes.Count > 0 && found.Count >= Database.Required)
            {
                revealed = true;
                OnRevealUnlocked?.Invoke(Database);
            }
            return true;
        }

        public static void ResetProgress()
        {
            if (Database != null) PlayerPrefs.DeleteKey(Key(Database));
            found.Clear(); finders.Clear(); revealed = false;
        }

        static string Key(NoteDatabase db) => "LethalSemei.Notes." + db.mapId;
    }
}
