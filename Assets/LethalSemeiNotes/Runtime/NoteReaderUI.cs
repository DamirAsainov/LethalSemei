// LethalSemei: reading screen, journal, prompt and toasts. Built in code at runtime: no UI prefab to wire up.
// Uses the legacy UI Text with the built-in font, so Cyrillic renders without a TMP font asset.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LethalSemei.Notes
{
    public static class NoteReaderUI
    {
        public static bool IsOpen { get; private set; }

        static GameObject root, readerPanel, journalPanel, promptGo, toastGo;
        static Text heading, body, signature, pageLabel, promptText, toastText, journalTitle, journalReveal;
        static Image picture;
        static Button prevB, nextB;
        static RectTransform journalList;
        static Font font;
        static NoteData current;
        static string[] pages;
        static int page, openedFrame, tickedFrame = -1;
        static float toastUntil;
        static readonly List<Behaviour> locked = new List<Behaviour>();
        static CursorLockMode prevLock; static bool prevVisible;

        static readonly Color Paper = new Color(0.86f, 0.81f, 0.68f, 0.98f);
        static readonly Color Ink = new Color(0.16f, 0.13f, 0.1f);

        // ------------------------------------------------------------------ public API
        public static void Open(NoteData note)
        {
            Ensure();
            current = note; pages = note.Pages(); if (pages.Length == 0) pages = new[] { "" };
            page = 0;
            journalPanel.SetActive(false);
            readerPanel.SetActive(true);
            ShowPage();
            SetOpen(true);
        }

        public static void OpenJournal(NoteDatabase db)
        {
            Ensure();
            readerPanel.SetActive(false);
            journalPanel.SetActive(true);
            foreach (Transform c in journalList) Object.Destroy(c.gameObject);
            int total = db != null ? db.notes.Count : 0;
            journalTitle.text = $"{(db != null ? db.mapTitle : "Записки")}\nнайдено {NoteJournal.FoundCount} из {total}";
            if (db != null)
            {
                var sorted = new List<NoteData>(db.notes); sorted.Sort((a, b) => a.order.CompareTo(b.order));
                foreach (var n in sorted)
                {
                    if (n == null) continue;
                    bool got = NoteJournal.IsFound(n.id);
                    string who = NoteJournal.FinderOf(n.id);
                    string label = got ? $"{n.order}. {n.title}" + (string.IsNullOrEmpty(n.hint) ? "" : $"\n     <i>{n.hint}</i>") + (string.IsNullOrEmpty(who) ? "" : $"   <size=13>— нашёл {who}</size>")
                                       : $"{n.order}. ? ? ?";
                    var b = MakeButton(journalList, label, got);
                    if (got) { var nn = n; b.onClick.AddListener(() => Open(nn)); }
                }
                journalReveal.text = NoteJournal.Revealed && !string.IsNullOrEmpty(db.revealTitle)
                    ? $"<b>{db.revealTitle}</b>\n{db.revealBody}"
                    : (db.notes.Count > 0 ? $"<i>Прочитайте ещё {Mathf.Max(0, db.Required - NoteJournal.FoundCount)} записок, чтобы понять, что здесь произошло.</i>" : "");
            }
            SetOpen(true);
        }

        public static void Close()
        {
            if (root == null) return;
            readerPanel.SetActive(false); journalPanel.SetActive(false);
            SetOpen(false);
        }

        /// called by NoteSystem every frame while open
        public static void Tick(KeyCode readKey)
        {
            if (Time.frameCount == openedFrame || root == null || tickedFrame == Time.frameCount) return;
            tickedFrame = Time.frameCount;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(readKey) || Input.GetKeyDown(KeyCode.J)) { Close(); return; }
            if (readerPanel.activeSelf)
            {
                if ((Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) && page < pages.Length - 1) { page++; ShowPage(); }
                if ((Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow)) && page > 0) { page--; ShowPage(); }
            }
        }

        public static void SetPrompt(string text)
        {
            if (string.IsNullOrEmpty(text)) { if (promptGo != null) promptGo.SetActive(false); return; }
            Ensure(); promptText.text = text; promptGo.SetActive(true);
        }

        public static void Toast(string text, float seconds = 4.5f)
        {
            Ensure(); toastText.text = text; toastGo.SetActive(true); toastUntil = Time.unscaledTime + seconds;
            var tk = root.GetComponent<ToastTicker>(); if (tk == null) tk = root.AddComponent<ToastTicker>();
            tk.enabled = true;
        }

        // ------------------------------------------------------------------ internals
        static void ShowPage()
        {
            heading.text = page == 0 ? $"<b>{current.title}</b>\n<size=17><i>{current.heading}</i></size>" : $"<b>{current.title}</b>";
            body.text = pages[page].Trim();
            bool last = page == pages.Length - 1;
            signature.text = last ? current.signature : "";
            pageLabel.text = pages.Length > 1 ? $"стр. {page + 1}/{pages.Length}    A / D или < > — листать    F / Esc / X — закрыть" : "F / Esc / X — закрыть    J — журнал";
            picture.gameObject.SetActive(page == 0 && current.picture != null);
            if (prevB != null) prevB.gameObject.SetActive(page > 0);
            if (nextB != null) nextB.gameObject.SetActive(page < pages.Length - 1);
            if (current.picture != null) picture.sprite = current.picture;
        }

        static void SetOpen(bool open)
        {
            if (open == IsOpen) { if (open) openedFrame = Time.frameCount; return; }
            IsOpen = open; openedFrame = Time.frameCount;
            if (promptGo != null) promptGo.SetActive(false);
            if (open)
            {
                prevLock = Cursor.lockState; prevVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
                LockPlayer();
            }
            else
            {
                Cursor.lockState = prevLock; Cursor.visible = prevVisible;
                foreach (var b in locked) if (b != null) b.enabled = true;
                locked.Clear();
            }
        }

        // freeze the local player's movement, look, inventory and interaction while reading
        static void LockPlayer()
        {
            locked.Clear();
            var cam = Camera.main; if (cam == null) return;
            var player = cam.transform.root;
            foreach (var b in player.GetComponentsInChildren<Behaviour>())
            {
                if (b == null || !b.enabled) continue;
                string n = b.GetType().Name;
                if (n == "FirstPersonController" || n == "NetworkFirstPersonController" || n == "PlayerInventory" || n == "PlayerInteraction"
                    || n == "CinemachineBrain" || n == "CinemachineInputAxisController" || n == "NetworkPlayerInteraction")
                { b.enabled = false; locked.Add(b); }
            }
        }

        static void Ensure()
        {
            if (root != null) return;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            root = new GameObject("LethalSemei Notes UI");
            Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 500;
            var scaler = root.AddComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            root.AddComponent<UiTicker>();
            if (Object.FindFirstObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem"); es.AddComponent<EventSystem>(); es.AddComponent<StandaloneInputModule>();
                Object.DontDestroyOnLoad(es);
            }

            // reader
            readerPanel = Panel(root.transform, "Reader", new Color(0, 0, 0, 0.72f), Vector2.zero, Vector2.one);
            var paper = Panel(readerPanel.transform, "Paper", Paper, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            var prt = paper.GetComponent<RectTransform>(); prt.sizeDelta = new Vector2(820, 940); prt.localRotation = Quaternion.Euler(0, 0, -1.2f);
            var shadow = paper.AddComponent<Shadow>(); shadow.effectDistance = new Vector2(10, -10); shadow.effectColor = new Color(0, 0, 0, 0.6f);
            heading = Label(paper.transform, "Heading", 26, TextAnchor.UpperCenter, new Vector2(60, -50), new Vector2(-60, -50), 110, true);
            picture = new GameObject("Picture", typeof(RectTransform)).AddComponent<Image>(); picture.transform.SetParent(paper.transform, false);
            var pic = picture.rectTransform; pic.anchorMin = pic.anchorMax = new Vector2(0.5f, 1); pic.sizeDelta = new Vector2(420, 260); pic.anchoredPosition = new Vector2(0, -300); picture.preserveAspect = true;
            body = Label(paper.transform, "Body", 21, TextAnchor.UpperLeft, new Vector2(70, -175), new Vector2(-70, -110), 0, false);
            body.lineSpacing = 1.15f;
            signature = Label(paper.transform, "Signature", 20, TextAnchor.LowerRight, new Vector2(70, 80), new Vector2(-70, 80), 40, true);
            signature.fontStyle = FontStyle.Italic;
            pageLabel = Label(paper.transform, "Pages", 15, TextAnchor.LowerCenter, new Vector2(40, 28), new Vector2(-40, 28), 30, true);
            pageLabel.color = new Color(0.3f, 0.26f, 0.2f);
            var closeB = SmallButton(paper.transform, "X", new Vector2(1, 1), new Vector2(-34, -34), Close);
            prevB = SmallButton(paper.transform, "<", new Vector2(0, 0), new Vector2(40, 40), () => { if (page > 0) { page--; ShowPage(); } });
            nextB = SmallButton(paper.transform, ">", new Vector2(1, 0), new Vector2(-40, 40), () => { if (page < pages.Length - 1) { page++; ShowPage(); } });
            readerPanel.SetActive(false);

            // journal
            journalPanel = Panel(root.transform, "Journal", new Color(0, 0, 0, 0.78f), Vector2.zero, Vector2.one);
            var book = Panel(journalPanel.transform, "Book", new Color(0.2f, 0.17f, 0.13f, 0.97f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            book.GetComponent<RectTransform>().sizeDelta = new Vector2(1100, 860);
            journalTitle = Label(book.transform, "Title", 30, TextAnchor.UpperCenter, new Vector2(40, -30), new Vector2(-40, -30), 90, true);
            journalTitle.color = Paper;
            var listGo = new GameObject("List", typeof(RectTransform)); listGo.transform.SetParent(book.transform, false);
            journalList = listGo.GetComponent<RectTransform>();
            journalList.anchorMin = new Vector2(0, 0.3f); journalList.anchorMax = new Vector2(1, 1); journalList.offsetMin = new Vector2(60, 0); journalList.offsetMax = new Vector2(-60, -135);
            var vl = listGo.AddComponent<VerticalLayoutGroup>(); vl.spacing = 8; vl.childForceExpandHeight = false; vl.childControlHeight = true; vl.childControlWidth = true;
            journalReveal = Label(book.transform, "Reveal", 19, TextAnchor.UpperLeft, new Vector2(60, 40), new Vector2(-60, 40), 0, false);
            var rr = journalReveal.rectTransform; rr.anchorMin = new Vector2(0, 0); rr.anchorMax = new Vector2(1, 0.3f); rr.offsetMin = new Vector2(60, 50); rr.offsetMax = new Vector2(-60, -10);
            journalReveal.color = new Color(0.93f, 0.85f, 0.62f);
            var hint = Label(book.transform, "Hint", 15, TextAnchor.LowerCenter, new Vector2(40, 16), new Vector2(-40, 16), 30, true);
            hint.text = "Клик — перечитать    J / Esc — закрыть"; hint.color = new Color(0.7f, 0.65f, 0.55f);
            journalPanel.SetActive(false);

            // prompt + toast
            promptGo = Panel(root.transform, "Prompt", new Color(0, 0, 0, 0.45f), new Vector2(0.5f, 0.38f), new Vector2(0.5f, 0.38f));
            promptGo.GetComponent<RectTransform>().sizeDelta = new Vector2(620, 46);
            promptText = Label(promptGo.transform, "Text", 20, TextAnchor.MiddleCenter, new Vector2(10, 0), new Vector2(-10, 0), 0, false);
            promptText.color = Color.white; promptGo.SetActive(false);
            toastGo = Panel(root.transform, "Toast", new Color(0.08f, 0.07f, 0.05f, 0.8f), new Vector2(0.5f, 0.9f), new Vector2(0.5f, 0.9f));
            toastGo.GetComponent<RectTransform>().sizeDelta = new Vector2(980, 54);
            toastText = Label(toastGo.transform, "Text", 21, TextAnchor.MiddleCenter, new Vector2(14, 0), new Vector2(-14, 0), 0, false);
            toastText.color = new Color(0.95f, 0.88f, 0.66f); toastGo.SetActive(false);
        }

        static GameObject Panel(Transform parent, string name, Color c, Vector2 aMin, Vector2 aMax)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>(); rt.anchorMin = aMin; rt.anchorMax = aMax; rt.offsetMin = rt.offsetMax = Vector2.zero;
            go.AddComponent<Image>().color = c;
            return go;
        }

        // offsets: left/top inset as (x = left, y = top from top) and right inset; height 0 = stretch to bottom inset
        static Text Label(Transform parent, string name, int size, TextAnchor anchor, Vector2 leftTop, Vector2 rightBottom, float height, bool fixedHeight)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>(); t.font = font; t.fontSize = size; t.alignment = anchor; t.color = Ink; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
            var rt = t.rectTransform;
            if (anchor == TextAnchor.LowerCenter || anchor == TextAnchor.LowerRight)
            { rt.anchorMin = new Vector2(0, 0); rt.anchorMax = new Vector2(1, 0); rt.pivot = new Vector2(0.5f, 0); rt.sizeDelta = new Vector2(-(leftTop.x - rightBottom.x), height); rt.anchoredPosition = new Vector2(0, leftTop.y); }
            else if (fixedHeight)
            { rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1); rt.sizeDelta = new Vector2(-(leftTop.x - rightBottom.x), height); rt.anchoredPosition = new Vector2(0, leftTop.y); }
            else
            { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = new Vector2(leftTop.x, -rightBottom.y); rt.offsetMax = new Vector2(rightBottom.x, leftTop.y); }
            return t;
        }

        static Button SmallButton(Transform parent, string label, Vector2 anchor, Vector2 pos, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Btn " + label, typeof(RectTransform)); go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>(); rt.anchorMin = rt.anchorMax = anchor; rt.sizeDelta = new Vector2(52, 52); rt.anchoredPosition = pos;
            var img = go.AddComponent<Image>(); img.color = new Color(0.25f, 0.2f, 0.14f, 0.85f);
            var b = go.AddComponent<Button>(); b.targetGraphic = img; b.onClick.AddListener(onClick);
            var t = Label(go.transform, "Text", 30, TextAnchor.MiddleCenter, Vector2.zero, Vector2.zero, 0, false);
            t.text = label; t.color = Paper;
            return b;
        }

        static Button MakeButton(Transform parent, string label, bool active)
        {
            var go = new GameObject("Entry", typeof(RectTransform)); go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>(); img.color = active ? new Color(0.86f, 0.81f, 0.68f, 0.12f) : new Color(1, 1, 1, 0.03f);
            var le = go.AddComponent<LayoutElement>(); le.minHeight = 46; le.flexibleWidth = 1;
            var b = go.AddComponent<Button>(); b.interactable = active; b.targetGraphic = img;
            var t = Label(go.transform, "Text", 20, TextAnchor.MiddleLeft, new Vector2(14, 0), new Vector2(-14, 0), 0, false);
            t.text = label; t.color = active ? Paper : new Color(0.55f, 0.5f, 0.42f); t.verticalOverflow = VerticalWrapMode.Overflow;
            var cs = go.AddComponent<ContentSizeFitter>(); cs.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return b;
        }

        // the UI reads its own keys, so a note can always be closed even if the scene's NoteSystem is inactive
        class UiTicker : MonoBehaviour
        {
            void Update()
            {
                if (!IsOpen) return;
                var sys = NoteSystem.Instance;
                Tick(sys != null ? sys.readKey : KeyCode.F);
                if (Cursor.lockState != CursorLockMode.None) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }   // player scripts may re-lock it
            }
        }

        class ToastTicker : MonoBehaviour
        {
            void Update()
            {
                if (toastGo == null) { enabled = false; return; }
                float left = toastUntil - Time.unscaledTime;
                var cg = toastGo.GetComponent<CanvasGroup>(); if (cg == null) cg = toastGo.AddComponent<CanvasGroup>();
                cg.alpha = Mathf.Clamp01(left / 0.8f);
                if (left <= 0) { toastGo.SetActive(false); enabled = false; }
            }
        }
    }
}
