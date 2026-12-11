using System.Collections;
using ItemSystem;
using UnityEngine;
using UnityEngine.Animations.Rigging;

/// <summary>
/// АК-47: подбираемый предмет. ЛКМ (зажать) — автоматический огонь с сильной отдачей, R — перезарядка.
/// Все анимации процедурные: двигается дочерний объект <see cref="visual"/>, магазин и гильза — отдельные меши модели.
/// Ожидается, что внутри visual ствол смотрит в +Z, а верх — в +Y (так собирает Tools/LethalSemei/Create AK-47 Prefab).
/// </summary>
// После всех скриптов (в т.ч. CinemachineBrain): автомат и руки ставятся по уже сдвинутой камере
[DefaultExecutionOrder(10000)]
public class AK47Item : Item
{
    [Header("Parts")]
    public Transform visual;          // всё, что анимируется
    public Transform magazine;        // меш магазина (AK_47_Magazine)
    public Transform shellTemplate;   // меш гильзы (Ak_47_Shell), скрыт; клонируется при выстреле
    public Transform muzzle;          // конец ствола
    public Transform ejectionPort;    // откуда вылетают гильзы
    public Light muzzleFlash;

    [Header("Hold (в руке)")]
    public Vector3 gripLocal;                       // пистолетная рукоять в координатах объекта (ставит сборщик)
    public Vector3 handOffset = new Vector3(-0.15f, 0f, -0.05f); // от точки руки для предметов к центру: так цевьё достаёт левая рука
    public Vector3 holdEuler = Vector3.zero;        // доп. поворот относительно взгляда
    public Transform leftHandGrip;                  // цевьё: сюда тянется левая рука (IK)
    public Vector3 leftHandEuler = Vector3.zero;    // доворот кисти левой руки, если она вывернута

    [Header("Fire")]
    public float roundsPerMinute = 600f;
    public float damage = 25f;
    public float range = 150f;
    public LayerMask hitMask = ~(1 << 2 | 1 << 3); // всё, кроме Ignore Raycast и Items
    public GameObject bulletHolePrefab;

    [Header("Ammo")]
    public int magazineSize = 30;
    public int reserveAmmo = 90;
    public int ammoInMagazine = 30;

    [Header("Recoil (камера, градусы)")]
    public float pitchKick = 2.4f;         // подброс вверх за выстрел
    public float yawKick = 0.9f;           // разброс вбок
    public float kickGrowth = 0.08f;       // +8% за каждый выстрел очереди
    public float maxKickMultiplier = 2f;
    public float spreadPerShot = 0.006f;   // разлёт пуль растёт в очереди
    public float maxSpread = 0.06f;

    [Header("Recoil (модель)")]
    public float visualKickBack = 0.09f;   // метров назад
    public float visualKickUp = 7f;        // градусов вверх
    public float visualRecoverSpeed = 14f;

    [Header("Reload")]
    public float reloadTime = 2.4f;

    [Header("Audio (опционально)")]
    public AudioSource audioSource;
    public AudioClip shotClip;
    public AudioClip magOutClip;
    public AudioClip magInClip;
    public AudioClip boltClip;
    public AudioClip emptyClip;

    public bool IsReloading { get; private set; }

    private bool equipped;
    private float nextShotTime;
    private int burstCount;
    private float lastShotTime;

    private Vector3 visualRestPos;
    private Quaternion visualRestRot;
    private Vector3 kickPos;      // текущее смещение от отдачи
    private Vector3 kickRot;      // текущий поворот от отдачи (эйлер)
    private Vector3 reloadPos;    // смещение от анимации перезарядки
    private Vector3 reloadRot;

    private Vector3 magRestPos;
    private Quaternion magRestRot;
    private Coroutine reloadRoutine;
    private IRecoilReceiver player;
    private Component playerComponent;
    private Transform aimTransform;
    private TwoBoneIKConstraint leftHandIK;
    private TwoBoneIKConstraint rightHandIK;
    private Transform rightGrip;
    private Vector3 holdAnchor;
    private Transform holdFrame;
    private Quaternion rightHandRotOffset = Quaternion.identity;
    private Vector3 rightTargetLocalPos;
    private Quaternion rightTargetLocalRot;

    // Нужен Unity: без конструктора без параметров не срабатывают значения полей по умолчанию
    public AK47Item() : base(null, null, null, true) { }

    public AK47Item(ItemSO itemSO, Rigidbody rb, CharacterAnimController anim, bool isInteractable)
        : base(itemSO, rb, anim, isInteractable) { }

    private void Awake()
    {
        if (visual != null)
        {
            visualRestPos = visual.localPosition;
            visualRestRot = visual.localRotation;
        }
        if (magazine != null)
        {
            magRestPos = magazine.localPosition;
            magRestRot = magazine.localRotation;
        }
        rightGrip = visual != null ? visual.Find("Grip") : null; // точку рукоятки создаёт сборщик префаба
        if (shellTemplate != null) shellTemplate.gameObject.SetActive(false);
        if (muzzleFlash != null) muzzleFlash.enabled = false;
        ammoInMagazine = Mathf.Clamp(ammoInMagazine, 0, magazineSize);
    }

    public override void SetActive(bool state)
    {
        equipped = state;
        isIntreactable = !state && transform.parent == null;
        SetColliders(!state);
        if (state)
        {
            player = GetComponentInParent<IRecoilReceiver>();
            playerComponent = player as Component;
            aimTransform = player != null && player.AimTransform != null
                ? player.AimTransform
                : Camera.main != null ? Camera.main.transform : null;
            if (aimTransform != null) SetHands(true);
        }
        else
        {
            SetHands(false);
            CancelReload();
        }
    }

    public override void OnDropItem()
    {
        equipped = false;
        CancelReload();
        player = null;
        SetHands(false);
        playerComponent = null;
        aimTransform = null;
        SetColliders(true);
        base.OnDropItem();
    }

    // В руках коллайдер не нужен: длинный ствол упирается в игрока и окружение
    private void SetColliders(bool enabled)
    {
        foreach (var c in GetComponents<Collider>()) c.enabled = enabled;
    }

    public override void Update()
    {
        if (equipped && aimTransform != null)
        {
            HandleInput();
        }
        AnimateVisual();
    }

    // Как у топора: предмет — ребёнок кости правой руки. Но ствол всегда смотрит по взгляду,
    // а рукоять остаётся в ладони — иначе оружие повёрнуто по осям кости и «висит» где попало.
    private void LateUpdate()
    {
        if (!equipped || aimTransform == null || holdFrame == null) return;

        // АК держится в кадре цели правой руки (у offline-игрока она на камере, которая идёт за головой)
        Quaternion rot = holdFrame.rotation * Quaternion.Euler(holdEuler);
        transform.rotation = rot;
        Vector3 pos = holdFrame.TransformPoint(holdAnchor + handOffset) - transform.TransformVector(gripLocal);
        transform.position = pos;
        pos = KeepInReach(pos, rot);

        // Руки ставим сами по костям, после анимации и рига: Rig берёт цель с прошлого кадра и кисть «плавает».
        // Цели — из visual, поэтому руки повторяют отдачу и перезарядку.
        if (rightHandIK != null && rightGrip != null)
        {
            Quaternion rRot = visual.rotation * rightHandRotOffset;
            rightHandIK.data.target.SetPositionAndRotation(rightGrip.position, rRot);
            Vector3 rPos = rightGrip.position;
            SolveTwoBone(rightHandIK.data.root, rightHandIK.data.mid, rightHandIK.data.tip, rPos, rRot);
            transform.SetPositionAndRotation(pos, rot); // АК — ребёнок кости правой руки, возвращаем на место
        }

        if (leftHandIK != null)
        {
            Vector3 lPos = leftHandGrip != null ? leftHandGrip.position : rightGrip.position;
            if (IsReloading && magazine != null && magazine.gameObject.activeSelf && magazine.TryGetComponent<Renderer>(out var magR))
                lPos = magR.bounds.center;
            // Кости L/R зеркальны, поэтому поза левой кисти — зеркало настроенной правой (по оси X), плюс доворот
            Quaternion m = new Quaternion(rightHandRotOffset.x, -rightHandRotOffset.y, -rightHandRotOffset.z, rightHandRotOffset.w);
            Quaternion lRot = visual.rotation * m * Quaternion.Euler(leftHandEuler);
            leftHandIK.data.target.SetPositionAndRotation(lPos, lRot);
            SolveTwoBone(leftHandIK.data.root, leftHandIK.data.mid, leftHandIK.data.tip, lPos, lRot);
        }
    }

    // Плечи не поворачиваются за камерой: при взгляде вверх/вниз цевьё уходит дальше длины руки и кисть отрывается.
    // Тогда отодвигаем автомат назад вдоль ствола, пока обе руки не дотягиваются.
    private Vector3 KeepInReach(Vector3 pos, Quaternion rot)
    {
        Vector3 back = rot * Vector3.back;
        for (int i = 0; i < 4; i++)
        {
            float excess = Mathf.Max(Overreach(rightHandIK, rightGrip), Overreach(leftHandIK, leftHandGrip));
            if (excess <= 0f) break;
            pos += back * (excess * 1.1f + 0.002f);
            transform.position = pos;
        }
        return pos;
    }

    // На сколько метров точка дальше, чем достаёт рука (с запасом 3%, чтобы локоть не был прямым)
    private static float Overreach(TwoBoneIKConstraint ik, Transform point)
    {
        if (ik == null || point == null) return 0f;
        var d = ik.data;
        if (d.root == null || d.mid == null || d.tip == null) return 0f;
        float reach = Vector3.Distance(d.root.position, d.mid.position) + Vector3.Distance(d.mid.position, d.tip.position);
        return Vector3.Distance(d.root.position, point.position) - reach * 0.97f;
    }

    // Двухкостный IK по трансформам (тот же алгоритм, что AnimationRuntimeUtils.SolveTwoBoneIK)
    private static void SolveTwoBone(Transform root, Transform mid, Transform tip, Vector3 target, Quaternion targetRot)
    {
        if (root == null || mid == null || tip == null) return;
        Vector3 a = root.position, b = mid.position, c = tip.position;
        Vector3 ab = b - a, bc = c - b, ac = c - a, at = target - a;
        float abLen = ab.magnitude, bcLen = bc.magnitude;
        float oldAngle = TriangleAngle(ac.magnitude, abLen, bcLen);
        float newAngle = TriangleAngle(at.magnitude, abLen, bcLen);

        Vector3 axis = Vector3.Cross(ab, bc);
        if (axis.sqrMagnitude < 1e-8f) axis = Vector3.Cross(ab, Vector3.up);
        axis.Normalize();
        float half = 0.5f * (oldAngle - newAngle);
        float sin = Mathf.Sin(half);
        mid.rotation = new Quaternion(axis.x * sin, axis.y * sin, axis.z * sin, Mathf.Cos(half)) * mid.rotation;

        root.rotation = Quaternion.FromToRotation(tip.position - a, at) * root.rotation;
        tip.rotation = targetRot;
    }

    private static float TriangleAngle(float opposite, float side1, float side2)
    {
        float cos = Mathf.Clamp((side1 * side1 + side2 * side2 - opposite * opposite) / (2f * side1 * side2), -1f, 1f);
        return Mathf.Acos(cos);
    }

    // В риге игрока уже есть TwoBoneIK для обеих рук. Правая — та, к кости которой прикреплён АК.
    private void SetHands(bool on)
    {
        if (on)
        {
            // IK правой руки — тот, что использует инвентарь; левый — другой TwoBoneIK в риге
            var inventory = GetComponentInParent<PlayerInventory>();
            rightHandIK = inventory != null ? inventory.RightHandRig : null;
            leftHandIK = null;
            foreach (var ik in transform.root.GetComponentsInChildren<TwoBoneIKConstraint>(true))
                if (ik != rightHandIK && ik.data.target != null) leftHandIK = ik;
            if (rightHandIK == null || leftHandIK == null)
                Debug.LogWarning($"[AK-47] IK рук: правая={rightHandIK}, левая={leftHandIK} у {transform.root.name}");

            Transform rt = rightHandIK != null ? rightHandIK.data.target : aimTransform;
            holdFrame = rt.parent != null ? rt.parent : aimTransform;
            rightTargetLocalPos = rt.localPosition;
            rightTargetLocalRot = rt.localRotation;
            holdAnchor = holdFrame.InverseTransformPoint(rt.position);
            rightHandRotOffset = Quaternion.Inverse(holdFrame.rotation) * rt.rotation;
            if (leftHandIK != null) leftHandIK.weight = 1f;
        }
        else
        {
            // Возвращаем цель правой руки туда, где она была: её используют другие предметы
            if (rightHandIK != null)
                rightHandIK.data.target.SetLocalPositionAndRotation(rightTargetLocalPos, rightTargetLocalRot);
            if (leftHandIK != null) leftHandIK.weight = 0f;
            rightHandIK = leftHandIK = null;
        }
    }

    private void HandleInput()
    {
        if (Input.GetKeyDown(KeyCode.R)) TryReload();

        if (Input.GetMouseButton(0))
        {
            if (Time.time >= nextShotTime) TryShoot();
        }
        else if (Time.time - lastShotTime > 0.25f)
        {
            burstCount = 0;
        }
    }

    private void TryShoot()
    {
        if (IsReloading) return;

        nextShotTime = Time.time + 60f / roundsPerMinute;

        if (ammoInMagazine <= 0)
        {
            if (Input.GetMouseButtonDown(0)) Play(emptyClip);
            if (reserveAmmo > 0) TryReload();
            return;
        }

        ammoInMagazine--;
        lastShotTime = Time.time;
        burstCount++;

        FireRay();
        ApplyRecoil();
        StartCoroutine(MuzzleFlash());
        EjectShell();
        Play(shotClip);
    }

    private void FireRay()
    {
        float spread = Mathf.Min(spreadPerShot * (burstCount - 1), maxSpread);
        // Луч — через центр экрана камеры, которая рендерит (у offline-игрока она идёт за головой и качается при ходьбе),
        // а не из виртуальной камеры на корпусе: иначе при ходьбе пули уходят ниже прицела
        Camera cam = holdFrame != null ? holdFrame.GetComponentInParent<Camera>() : null;
        if (cam == null) cam = Camera.main;
        Transform eye = cam != null ? cam.transform : aimTransform;
        Vector3 dir = eye.forward
                      + eye.right * Random.Range(-spread, spread)
                      + eye.up * Random.Range(-spread, spread);

        var hits = Physics.RaycastAll(eye.position, dir.normalized, range, hitMask, QueryTriggerInteraction.Ignore);
        RaycastHit? closest = null;
        Transform self = transform.root;
        foreach (var h in hits)
        {
            if (h.transform.root == self) continue; // не попадаем в себя
            if (closest == null || h.distance < closest.Value.distance) closest = h;
        }
        if (closest == null) return;

        RaycastHit hit = closest.Value;
        IDamagable target = hit.collider.GetComponentInParent<IDamagable>();
        if (target != null)
        {
            target.TakeDamage(damage);
            target.HitVFX(hit.point);
        }
        else if (bulletHolePrefab != null)
        {
            var hole = Instantiate(bulletHolePrefab, hit.point + hit.normal * 0.01f, Quaternion.LookRotation(hit.normal));
            hole.transform.SetParent(hit.collider.transform, true);
            Destroy(hole, 10f);
        }

        if (hit.rigidbody != null && !hit.rigidbody.isKinematic)
            hit.rigidbody.AddForceAtPosition(dir.normalized * 4f, hit.point, ForceMode.Impulse);
    }

    private void ApplyRecoil()
    {
        float mult = Mathf.Min(1f + kickGrowth * (burstCount - 1), maxKickMultiplier);

        if (player != null)
        {
            // АК уводит вверх и чаще вправо
            player.AddRecoilKick(pitchKick * mult, Random.Range(-yawKick * 0.6f, yawKick) * mult);
        }

        // Удар модели назад + подброс ствола
        kickPos += new Vector3(Random.Range(-0.008f, 0.008f), 0.01f, -visualKickBack);
        kickRot += new Vector3(-visualKickUp * Random.Range(0.8f, 1.1f), Random.Range(-1.5f, 1.5f), Random.Range(-3f, 3f));
        kickPos.z = Mathf.Max(kickPos.z, -visualKickBack * 2.2f);
        kickRot.x = Mathf.Max(kickRot.x, -visualKickUp * 2.5f);
    }

    private void AnimateVisual()
    {
        if (visual == null) return;
        float t = 1f - Mathf.Exp(-visualRecoverSpeed * Time.deltaTime);
        kickPos = Vector3.Lerp(kickPos, Vector3.zero, t);
        kickRot = Vector3.Lerp(kickRot, Vector3.zero, t);

        visual.localPosition = visualRestPos + kickPos + reloadPos;
        visual.localRotation = visualRestRot * Quaternion.Euler(kickRot + reloadRot);
    }

    private IEnumerator MuzzleFlash()
    {
        if (muzzleFlash == null) yield break;
        muzzleFlash.intensity = Random.Range(2.5f, 4f);
        muzzleFlash.enabled = true;
        yield return new WaitForSeconds(0.04f);
        muzzleFlash.enabled = false;
    }

    private void EjectShell()
    {
        if (shellTemplate == null) return;
        Transform port = ejectionPort != null ? ejectionPort : shellTemplate;

        var shell = Instantiate(shellTemplate.gameObject, port.position, shellTemplate.rotation);
        shell.SetActive(true);
        shell.transform.localScale = shellTemplate.lossyScale;
        shell.layer = 2; // Ignore Raycast
        if (!shell.TryGetComponent<Collider>(out _)) shell.AddComponent<BoxCollider>();
        var rb = shell.AddComponent<Rigidbody>();
        rb.mass = 0.01f;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        Vector3 right = visual != null ? visual.right : transform.right;
        Vector3 up = visual != null ? visual.up : transform.up;
        Vector3 inherited = Vector3.zero;
        if (playerComponent != null && playerComponent.TryGetComponent<CharacterController>(out var cc)) inherited = cc.velocity;
        rb.linearVelocity = right * Random.Range(2f, 3f) + up * Random.Range(1f, 1.8f) + inherited;
        rb.angularVelocity = Random.insideUnitSphere * 25f;
        Destroy(shell, 4f);
    }

    // ---------------- Перезарядка ----------------

    public void TryReload()
    {
        if (IsReloading || ammoInMagazine >= magazineSize || reserveAmmo <= 0) return;
        reloadRoutine = StartCoroutine(ReloadRoutine());
    }

    private void CancelReload()
    {
        if (reloadRoutine != null) StopCoroutine(reloadRoutine);
        reloadRoutine = null;
        IsReloading = false;
        reloadPos = Vector3.zero;
        reloadRot = Vector3.zero;
        if (magazine != null)
        {
            magazine.gameObject.SetActive(true);
            magazine.localPosition = magRestPos;
            magazine.localRotation = magRestRot;
        }
    }

    private IEnumerator ReloadRoutine()
    {
        IsReloading = true;
        float k = reloadTime / 2.4f; // все фазы масштабируются под reloadTime

        // 1. Наклон автомата магазином к себе
        Vector3 tiltPos = new Vector3(-0.04f, -0.06f, -0.03f);
        Vector3 tiltRot = new Vector3(-12f, -18f, 35f);
        yield return Blend(Vector3.zero, tiltPos, Vector3.zero, tiltRot, 0.3f * k);

        // 2. Отстёгиваем магазин: он выезжает вниз и падает
        Play(magOutClip);
        if (magazine != null)
        {
            Vector3 down = magRestPos + MagOffset(0f, -0.06f, 0.02f);
            yield return MoveMag(magRestPos, down, magRestRot, MagTilt(-15f), 0.15f * k);
            DropMagazineCopy();
            magazine.gameObject.SetActive(false);
        }
        yield return Wiggle(tiltPos, tiltRot, 0.35f * k);

        // 3. Новый магазин снизу: зацеп передом и поворот до щелчка
        if (magazine != null)
        {
            magazine.gameObject.SetActive(true);
            Vector3 from = magRestPos + MagOffset(0f, -0.18f, 0.04f);
            Vector3 hook = magRestPos + MagOffset(0f, -0.02f, 0.015f);
            yield return MoveMag(from, hook, MagTilt(-25f), MagTilt(-12f), 0.4f * k);
            yield return MoveMag(hook, magRestPos, MagTilt(-12f), magRestRot, 0.12f * k);
        }
        Play(magInClip);
        kickPos += new Vector3(0, 0.015f, 0); // толчок от вставки
        kickRot += new Vector3(-3f, 0, 0);
        yield return new WaitForSeconds(0.15f * k);

        // 4. Затвор: автомат поворачивается правым боком, резкий рывок
        Vector3 boltPos = new Vector3(0.02f, -0.03f, 0f);
        Vector3 boltRot = new Vector3(-6f, 10f, -25f);
        yield return Blend(tiltPos, boltPos, tiltRot, boltRot, 0.3f * k);
        Play(boltClip);
        kickPos += new Vector3(0, 0, -0.05f);
        kickRot += new Vector3(-4f, 0, 4f);
        yield return new WaitForSeconds(0.25f * k);

        // 5. Обратно в боевое положение
        yield return Blend(boltPos, Vector3.zero, boltRot, Vector3.zero, 0.3f * k);

        int need = magazineSize - ammoInMagazine;
        int taken = Mathf.Min(need, reserveAmmo);
        ammoInMagazine += taken;
        reserveAmmo -= taken;

        reloadPos = Vector3.zero;
        reloadRot = Vector3.zero;
        IsReloading = false;
        reloadRoutine = null;
    }

    private IEnumerator Blend(Vector3 p0, Vector3 p1, Vector3 r0, Vector3 r1, float duration)
    {
        for (float t = 0; t < duration; t += Time.deltaTime)
        {
            float e = Mathf.SmoothStep(0, 1, t / duration);
            reloadPos = Vector3.Lerp(p0, p1, e);
            reloadRot = Vector3.Lerp(r0, r1, e);
            yield return null;
        }
        reloadPos = p1;
        reloadRot = r1;
    }

    private IEnumerator Wiggle(Vector3 basePos, Vector3 baseRot, float duration)
    {
        for (float t = 0; t < duration; t += Time.deltaTime)
        {
            float s = Mathf.Sin(t / duration * Mathf.PI);
            reloadPos = basePos + new Vector3(0, -0.015f * s, 0);
            reloadRot = baseRot + new Vector3(0, 0, 6f * s);
            yield return null;
        }
        reloadPos = basePos;
        reloadRot = baseRot;
    }

    private IEnumerator MoveMag(Vector3 p0, Vector3 p1, Quaternion r0, Quaternion r1, float duration)
    {
        for (float t = 0; t < duration; t += Time.deltaTime)
        {
            float e = Mathf.SmoothStep(0, 1, t / duration);
            magazine.localPosition = Vector3.Lerp(p0, p1, e);
            magazine.localRotation = Quaternion.Slerp(r0, r1, e);
            yield return null;
        }
        magazine.localPosition = p1;
        magazine.localRotation = r1;
    }

    private void DropMagazineCopy()
    {
        var old = Instantiate(magazine.gameObject, magazine.position, magazine.rotation);
        old.transform.localScale = magazine.lossyScale;
        old.layer = 2;
        if (!old.TryGetComponent<Collider>(out _)) old.AddComponent<BoxCollider>();
        var rb = old.AddComponent<Rigidbody>();
        rb.mass = 0.4f;
        rb.linearVelocity = -(visual != null ? visual.up : transform.up) * 1.2f;
        rb.angularVelocity = Random.insideUnitSphere * 3f;
        Destroy(old, 8f);
    }

    // Смещение в метрах в осях visual (x вправо, y вверх, z к дулу) -> локальные координаты родителя магазина
    private Vector3 MagOffset(float right, float up, float forward)
    {
        Transform space = visual != null ? visual : transform;
        Vector3 world = space.TransformDirection(new Vector3(right, up, forward));
        return magazine.parent != null ? magazine.parent.InverseTransformVector(world) : world;
    }

    // Наклон магазина вокруг поперечной оси оружия (отрицательный угол — низом к дулу)
    private Quaternion MagTilt(float degrees)
    {
        Transform space = visual != null ? visual : transform;
        Vector3 axis = space.right;
        if (magazine.parent != null) axis = magazine.parent.InverseTransformDirection(axis);
        return Quaternion.AngleAxis(degrees, axis) * magRestRot;
    }

    private void Play(AudioClip clip)
    {
        if (clip != null && audioSource != null) audioSource.PlayOneShot(clip);
    }

    private void OnGUI()
    {
        if (!equipped) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.LowerRight };
        style.normal.textColor = Color.white;
        string text = IsReloading ? "ПЕРЕЗАРЯДКА..." : $"{ammoInMagazine} / {reserveAmmo}";
        GUI.Label(new Rect(Screen.width - 260, Screen.height - 60, 240, 40), text, style);
    }
}
