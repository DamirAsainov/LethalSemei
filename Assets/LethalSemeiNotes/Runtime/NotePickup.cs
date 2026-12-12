// LethalSemei: a note lying in the world. Works with the project's PlayerInteraction (F) through IInteractable,
// and with NoteInteractor as a fallback when the player prefab's interaction mask does not cover the note's layer.
using UnityEngine;

namespace LethalSemei.Notes
{
    [RequireComponent(typeof(Collider))]
    public class NotePickup : MonoBehaviour, IInteractable
    {
        public NoteData note;
        [Tooltip("После прочтения записка исчезает у всех (иначе остаётся, но гаснет подсветка)")]
        public bool takeOnRead = false;

        [Header("Подсветка, чтобы записку можно было найти ночью")]
        public Light glow;
        public float glowIntensity = 0.6f;
        public float pulseSpeed = 1.6f;
        public Renderer paperRenderer;

        float seed;
        static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        MaterialPropertyBlock mpb;

        void Awake()
        {
            seed = Random.value * 10f;
            if (glow == null) glow = GetComponentInChildren<Light>();
            if (paperRenderer == null) paperRenderer = GetComponentInChildren<Renderer>();
            mpb = new MaterialPropertyBlock();
        }

        void OnEnable() { NoteJournal.OnNoteFound += OnFound; Refresh(); }
        void OnDisable() { NoteJournal.OnNoteFound -= OnFound; }

        void OnFound(NoteData n, string finder)
        {
            if (n == null || note == null || n.id != note.id) return;
            if (takeOnRead) gameObject.SetActive(false); else Refresh();
        }

        bool Read => note != null && NoteJournal.IsFound(note.id);

        void Refresh()
        {
            if (glow != null) glow.enabled = !Read;
        }

        void Update()
        {
            if (Read || glow == null) return;
            float k = 0.65f + 0.35f * Mathf.Sin((Time.time + seed) * pulseSpeed);
            glow.intensity = glowIntensity * k;
            if (paperRenderer != null)
            {
                paperRenderer.GetPropertyBlock(mpb);
                mpb.SetColor(EmissionColor, new Color(0.35f, 0.32f, 0.22f) * k);
                paperRenderer.SetPropertyBlock(mpb);
            }
        }

        // ---- IInteractable (project's PlayerInteraction)
        public string GetTextInteraction() =>
            note == null ? "F — записка" : (Read ? $"F — перечитать «{note.title}»" : $"F — прочитать «{note.title}»");

        public bool isInteractable() => note != null && !NoteReaderUI.IsOpen;

        public void Interact(Camera camera) => NoteSystem.ReadNote(this);
    }
}
