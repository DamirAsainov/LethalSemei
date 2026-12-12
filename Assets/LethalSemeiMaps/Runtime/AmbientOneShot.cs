// LethalSemei: plays an ambient clip now and then (gusts, rumble from the mine, a distant horn).
using UnityEngine;

[RequireComponent(typeof(AudioSource))]
public class AmbientOneShot : MonoBehaviour
{
    public float minGap = 20f, maxGap = 60f;
    [Tooltip("Случайный сдвиг высоты тона, чтобы повторы не резали слух")] public float pitchJitter = 0.08f;
    [Tooltip("Для 2D-звуков: перемещать источник вокруг игрока, чтобы казалось, что звук идёт с разных сторон")] public bool wanderAroundListener = false;
    AudioSource src; float next;

    void Awake() { src = GetComponent<AudioSource>(); src.loop = false; src.playOnAwake = false; next = Time.time + Random.Range(minGap * 0.3f, maxGap); }

    void Update()
    {
        if (Time.time < next || src.clip == null) return;
        if (wanderAroundListener && Camera.main != null)
        {
            var a = Random.Range(0f, Mathf.PI * 2f);
            transform.position = Camera.main.transform.position + new Vector3(Mathf.Cos(a), 0.3f, Mathf.Sin(a)) * 25f;
        }
        src.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
        src.Play();
        next = Time.time + src.clip.length + Random.Range(minGap, maxGap);
    }
}
