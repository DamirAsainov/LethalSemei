// LethalSemei: the scene's note controller. One per map scene (the map builder adds it).
//  • F on a note (through PlayerInteraction or the built-in fallback ray) opens it
//  • J opens the journal of found notes; the final reveal appears there when enough notes are read
//  • in multiplayer every find is shared through NoteNetworkRelay, with a toast "X нашёл записку"
using System.Collections.Generic;
using UnityEngine;

namespace LethalSemei.Notes
{
    public class NoteSystem : MonoBehaviour
    {
        public static NoteSystem Instance { get; private set; }

        public NoteDatabase database;
        [Tooltip("Помнить найденные записки между запусками (PlayerPrefs)")] public bool keepProgress = false;
        public KeyCode readKey = KeyCode.F;
        public KeyCode journalKey = KeyCode.J;
        [Tooltip("Свой луч к запискам, если PlayerInteraction игрока их не видит")] public bool fallbackInteractor = true;
        public float interactDistance = 3f;
        public AudioClip pickupSound;

        NoteNetworkRelay relay;
        AudioSource audioSource;
        NotePickup hovered;
        PlayerInteraction projectInteraction;

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            NoteJournal.Init(database, keepProgress);
            relay = GetComponentInChildren<NoteNetworkRelay>(true);
            if (relay == null) relay = FindFirstObjectByType<NoteNetworkRelay>(FindObjectsInactive.Include);
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 0f; audioSource.playOnAwake = false;
            NoteJournal.OnNoteFound += Toast;
            NoteJournal.OnRevealUnlocked += OnReveal;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            NoteJournal.OnNoteFound -= Toast;
            NoteJournal.OnRevealUnlocked -= OnReveal;
        }

        public static void ReadNote(NotePickup p)
        {
            if (p == null || p.note == null || NoteReaderUI.IsOpen) return;
            var sys = Instance;
            NoteReaderUI.Open(p.note);
            if (sys != null && sys.pickupSound != null) sys.audioSource.PlayOneShot(sys.pickupSound);
            if (p.note.voice != null && sys != null) sys.audioSource.PlayOneShot(p.note.voice);
            if (NoteJournal.IsFound(p.note.id)) return;
            if (sys != null && sys.relay != null && sys.relay.IsOnline) sys.relay.Share(p.note.id);
            else NoteJournal.MarkFound(p.note.id, "");
        }

        void Update()
        {
            if (NoteReaderUI.IsOpen) return;   // the reader UI handles its own keys
            if (Input.GetKeyDown(journalKey)) { NoteReaderUI.OpenJournal(database); return; }
            if (!fallbackInteractor) return;

            // fallback: only when the project's PlayerInteraction is not already handling this note
            var cam = Camera.main;
            hovered = null;
            if (cam != null && Physics.Raycast(cam.transform.position, cam.transform.forward, out var hit, interactDistance, ~0, QueryTriggerInteraction.Collide))
                hovered = hit.collider.GetComponentInParent<NotePickup>();
            if (projectInteraction == null) projectInteraction = cam != null ? cam.GetComponentInParent<PlayerInteraction>() : null;
            bool projectSees = projectInteraction != null && projectInteraction.isActiveAndEnabled && projectInteraction.interactionText != null && projectInteraction.interactionText.gameObject.activeInHierarchy;
            NoteReaderUI.SetPrompt(hovered != null && !projectSees ? hovered.GetTextInteraction() : null);
            if (hovered != null && !projectSees && Input.GetKeyDown(readKey)) ReadNote(hovered);
        }

        void Toast(NoteData n, string finder)
        {
            if (n == null) return;
            int total = database != null ? database.notes.Count : 0;
            string who = string.IsNullOrEmpty(finder) ? "Вы нашли" : $"{finder} нашёл";
            NoteReaderUI.Toast($"{who} записку «{n.title}»   {NoteJournal.FoundCount}/{total}   (J — журнал)");
        }

        void OnReveal(NoteDatabase db)
        {
            if (db == null || string.IsNullOrEmpty(db.revealTitle)) return;
            NoteReaderUI.Toast($"Открыто: «{db.revealTitle}» — загляни в журнал (J)", 7f);
        }
    }
}
