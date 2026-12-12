// LethalSemei: тёплый «ламповый» фонарик с лампой накаливания.
//  • ПКМ или F — вкл/выкл. F срабатывает, только если под прицелом нет записки, компьютера и т.п.
//  • Нить накаливания: при включении свет разгорается из оранжевого за ~0.15 с, при выключении быстро гаснет.
//  • Батарейка садится, пока фонарь горит. Ниже 20 % свет желтеет, тускнеет и мерцает. На нуле гаснет;
//    если щёлкать выключателем, лампа может ненадолго вспыхнуть («встряхнуть»).
//  • Рядом с монстром (NavMeshAgent в радиусе) лампа нервно мигает.
//  • Луч мягко догоняет взгляд камеры, а не дёргается вместе с анимацией руки.
//  • Если сменить слот, фонарь гаснет, а когда достаёшь его снова, включается обратно.
//    Выброшенный фонарь продолжает гореть, им можно отмечать путь.
//  • Батарейка рисуется в правом нижнем углу, пока фонарь в руке.
using UnityEngine;
using UnityEngine.AI;

namespace ItemSystem
{
    public class FlashlightItem : Item
    {
        public Light flashlight;
        public KeyCode toggleKey = KeyCode.Mouse1;
        [Tooltip("Вторая клавиша. Срабатывает, только когда под прицелом нет ничего, с чем можно взаимодействовать, и не открыта записка")]
        public KeyCode altToggleKey = KeyCode.F;
        public float interactCheckDistance = 3f;
        [SerializeField] private AudioSource flashlightSound;

        [Header("Лампа накаливания")]
        [Tooltip("При старте выставить тёплый пресет: цвет, дальность, угол, тени")] public bool applyLampPreset = true;
        public Color filamentColor = new Color(1f, 0.80f, 0.55f);      // ~2900 K
        public Color dimColor = new Color(1f, 0.55f, 0.25f);           // почти разряжена
        public float intensity = 50f;
        public float range = 35f;
        [Range(20, 120)] public float spotAngle = 62f;
        [Range(5, 100)] public float innerSpotAngle = 26f;
        public float warmUpTime = 0.15f;
        public float coolDownTime = 0.07f;

        [Header("Батарейка")]
        [Tooltip("Секунд непрерывной работы на полном заряде")] public float batterySeconds = 360f;
        [Range(0, 1)] public float charge = 1f;
        [Range(0, 1)] public float lowThreshold = 0.2f;
        [Tooltip("Шанс, что разряженная лампа вспыхнет от щелчка")] [Range(0, 1)] public float shakeChance = 0.35f;
        public bool showBatteryHud = true;

        [Header("Реакция на монстров")]
        public bool flickerNearMonsters = true;
        public float monsterRadius = 11f;

        [Header("Плавное наведение луча")]
        public bool followCamera = true;
        [Range(1, 30)] public float followSharpness = 12f;

        [Header("Звук")]
        public AudioClip clickOn, clickOff;

        Vector3 homeLocalPos; Quaternion homeLocalRot; bool detachedPose;
        bool isOn;                 // желаемое состояние выключателя
        bool held;                 // в руке у игрока
        float level;               // текущая яркость 0..1 (нить разогревается/остывает)
        float flickerTimer, flickerMul = 1f, burstUntil, monsterCheckAt, monsterNear;
        Light bulbGlow;
        Renderer[] lensRenderers;
        MaterialPropertyBlock mpb;
        static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

        public FlashlightItem(ItemSO itemSO, Rigidbody rb, CharacterAnimController characterAnimController, bool isIntreactable, Light flashlight, KeyCode toggleKey)
            : base(itemSO, rb, characterAnimController, isIntreactable)
        {
            this.flashlight = flashlight;
            this.toggleKey = toggleKey;
        }

        void Awake()
        {
            if (toggleKey == KeyCode.F) toggleKey = KeyCode.Mouse1;   // F осталась второй клавишей (altToggleKey)
            if (flashlight == null) flashlight = GetComponentInChildren<Light>(true);
            if (flashlight != null && applyLampPreset)
            {
                flashlight.type = LightType.Spot;
                flashlight.useColorTemperature = false;
                flashlight.color = filamentColor;
                flashlight.range = range;
                flashlight.spotAngle = spotAngle;
                flashlight.innerSpotAngle = Mathf.Min(innerSpotAngle, spotAngle - 1f);
                flashlight.shadows = LightShadows.Soft;
                flashlight.shadowStrength = 0.85f;
                flashlight.shadowNearPlane = 0.5f;   // hand, arm and the torch body must not shadow the beam
                flashlight.renderMode = LightRenderMode.ForcePixel;
            }
            if (flashlight != null) { homeLocalPos = flashlight.transform.localPosition; homeLocalRot = flashlight.transform.localRotation; }
            if (flashlight != null) flashlight.enabled = false;
            // no extra point light for the bulb: in URP Forward every light competes for the 4–8 per-object slots
            var all = GetComponentsInChildren<Renderer>(true);
            lensRenderers = System.Array.FindAll(all, r => r.sharedMaterial != null &&
                (r.sharedMaterial.name.Contains("Lens") || r.sharedMaterial.name.Contains("Bulb") || r.name.Contains("Lens") || r.name.Contains("Bulb")));
            mpb = new MaterialPropertyBlock();
        }

        void OnEnable() { level = 0f; }   // re-shown after a slot switch: warm up again

        public override void SetActive(bool state)
        {
            // вызывается инвентарём при выборе/смене слота
            held = state;
            isIntreactable = false;   // предмет в инвентаре, подбирать его нельзя
        }

        public override void OnDropItem()
        {
            base.OnDropItem();
            held = false;   // stays on if it was on: a dropped torch marks the way
        }

        public void Recharge(float amount01 = 1f) => charge = Mathf.Clamp01(charge + amount01);

        public override void Update()
        {
            if (flashlight == null) return;

            // input only while the torch is in the player's hand
            if (held && !isIntreactable && (Input.GetKeyDown(toggleKey) || (Input.GetKeyDown(altToggleKey) && AltKeyFree()))) Toggle();

            // battery
            if (isOn && charge > 0f)
            {
                charge = Mathf.Max(0f, charge - Time.deltaTime / Mathf.Max(1f, batterySeconds));
                if (charge <= 0f) { isOn = false; PlayClick(false, 0.7f); }
            }

            // filament warm-up / cool-down
            bool wantLight = (isOn && charge > 0f) || Time.time < burstUntil;
            float target = wantLight ? 1f : 0f;
            float speed = 1f / Mathf.Max(0.01f, wantLight ? warmUpTime : coolDownTime);
            level = Mathf.MoveTowards(level, target, speed * Time.deltaTime);

            UpdateFlicker();
            float low = charge < lowThreshold ? Mathf.InverseLerp(0f, lowThreshold, charge) : 1f;   // 0 = empty
            float k = level * flickerMul * Mathf.Lerp(0.35f, 1f, low);
            flashlight.enabled = k > 0.01f;
            flashlight.intensity = intensity * k;
            // a cold filament glows orange, a hot one warm-white; weak batteries never get hot
            flashlight.color = Color.Lerp(dimColor, filamentColor, Mathf.Min(level, low));
            if (bulbGlow != null) { bulbGlow.intensity = 1.6f * k; bulbGlow.color = flashlight.color; }
            if (lensRenderers != null)
                foreach (var r in lensRenderers)
                {
                    r.GetPropertyBlock(mpb); mpb.SetColor(EmissionColor, flashlight.color * (2.5f * k)); r.SetPropertyBlock(mpb);
                }
        }

        void LateUpdate()
        {
            if (flashlight == null) return;
            var cam = Camera.main;
            bool follow = followCamera && held && cam != null && transform.IsChildOf(cam.transform.root);
            if (!follow)
            {
                if (detachedPose) { flashlight.transform.localPosition = homeLocalPos; flashlight.transform.localRotation = homeLocalRot; detachedPose = false; }
                return;
            }
            // the beam starts just in front of the camera, to the right and a bit low (where the torch is held),
            // so the player's own body and the torch model never block it; it trails the view slightly
            var c = cam.transform;
            Vector3 targetPos = c.position + c.right * 0.22f - c.up * 0.18f + c.forward * 0.35f;
            var targetRot = Quaternion.LookRotation(c.forward, c.up);
            if (!detachedPose) { flashlight.transform.SetPositionAndRotation(targetPos, targetRot); detachedPose = true; }
            float a = 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
            flashlight.transform.SetPositionAndRotation(targetPos, Quaternion.Slerp(flashlight.transform.rotation, targetRot, a));
        }

        // F is shared with interaction: only toggle when the player is not aiming at something usable
        bool AltKeyFree()
        {
            if (LethalSemei.Notes.NoteReaderUI.IsOpen) return false;
            var cam = Camera.main; if (cam == null) return true;
            foreach (var hit in Physics.RaycastAll(cam.transform.position, cam.transform.forward, interactCheckDistance, ~0, QueryTriggerInteraction.Collide))
            {
                if (hit.transform.IsChildOf(transform) || hit.transform.IsChildOf(cam.transform.root)) continue;
                var it = hit.collider.GetComponentInParent<IInteractable>();
                if (it != null && !(it is Item) && it.isInteractable()) return false;
            }
            return true;
        }

        void Toggle()
        {
            if (charge <= 0f)
            {
                // dead battery: a click may squeeze a short sputter out of it
                PlayClick(true, 1.15f);
                Debug.Log("[Фонарь] батарейка села");
                if (Random.value < shakeChance) burstUntil = Time.time + Random.Range(0.15f, 0.6f);
                return;
            }
            isOn = !isOn;
            PlayClick(isOn, 1f);
            Debug.Log($"[Фонарь] {(isOn ? "включён" : "выключен")}, заряд {Mathf.RoundToInt(charge * 100)}%, свет: {(flashlight != null ? flashlight.name : "НЕТ")}, слой {gameObject.layer}");
        }

        void UpdateFlicker()
        {
            // monsters nearby (checked twice a second)
            if (flickerNearMonsters && Time.time >= monsterCheckAt)
            {
                monsterCheckAt = Time.time + 0.5f;
                monsterNear = 0f;
                foreach (var a in FindObjectsByType<NavMeshAgent>(FindObjectsSortMode.None))
                {
                    if (a == null || !a.isActiveAndEnabled) continue;
                    float d = Vector3.Distance(a.transform.position, transform.position);
                    if (d < monsterRadius) monsterNear = Mathf.Max(monsterNear, 1f - d / monsterRadius);
                }
            }
            float lowAmt = charge < lowThreshold ? 1f - charge / lowThreshold : 0f;
            float nervous = Mathf.Max(lowAmt * 0.8f, monsterNear);
            flickerTimer -= Time.deltaTime;
            if (flickerTimer <= 0f)
            {
                if (nervous > 0f && Random.value < nervous * 0.6f)
                {
                    flickerMul = Random.Range(0.05f, 0.6f);               // dip
                    flickerTimer = Random.Range(0.03f, 0.12f);
                }
                else
                {
                    flickerMul = 1f - Random.Range(0f, 0.04f);            // tiny filament wobble
                    flickerTimer = Random.Range(0.08f, 0.3f) * (nervous > 0 ? 0.5f : 1f);
                }
            }
        }

        void PlayClick(bool on, float pitch)
        {
            if (flashlightSound == null) return;
            var clip = on ? (clickOn != null ? clickOn : flashlightSound.clip) : (clickOff != null ? clickOff : flashlightSound.clip);
            if (clip == null) return;
            flashlightSound.pitch = pitch * Random.Range(0.95f, 1.05f);
            flashlightSound.PlayOneShot(clip);
        }

        void OnGUI()
        {
            if (!showBatteryHud || !held || flashlight == null) return;
            const float w = 120, h = 14;
            float x = Screen.width - w - 30, y = Screen.height - h - 30;
            var old = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.55f); GUI.DrawTexture(new Rect(x - 3, y - 3, w + 6 + 6, h + 6), Texture2D.whiteTexture);
            GUI.color = new Color(0.8f, 0.75f, 0.6f, 0.9f); GUI.DrawTexture(new Rect(x + w + 1, y + 3, 4, h - 6), Texture2D.whiteTexture);   // battery nub
            Color fill = charge < lowThreshold ? new Color(0.9f, 0.3f, 0.15f) : Color.Lerp(new Color(1f, 0.75f, 0.3f), new Color(1f, 0.9f, 0.7f), charge);
            if (charge < lowThreshold && Mathf.Repeat(Time.time, 0.8f) < 0.25f) fill.a = 0.4f;
            GUI.color = fill; GUI.DrawTexture(new Rect(x, y, w * charge, h), Texture2D.whiteTexture);
            GUI.color = new Color(1, 0.95f, 0.85f, 0.9f);
            GUI.Label(new Rect(x - 130, y - 4, 125, 22), isOn ? $"фонарь  {Mathf.CeilToInt(charge * 100)}%" : $"ПКМ / F — фонарь  {Mathf.CeilToInt(charge * 100)}%",
                new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, fontSize = 13 });
            GUI.color = old;
        }
    }
}
