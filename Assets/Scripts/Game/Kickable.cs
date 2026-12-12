using ItemSystem;
using Mirror;
using UnityEngine;

namespace MangilikDays.Core
{
    /// <summary>
    /// Мяч можно пинать, просто пробегая сквозь него: CharacterController сам твёрдые тела не толкает.
    /// Считает только сервер, клиенты получают позицию через NetworkTransform предмета.
    /// </summary>
    [RequireComponent(typeof(Item), typeof(Rigidbody), typeof(SphereCollider))]
    public class Kickable : MonoBehaviour
    {
        [SerializeField] private float kickSpeed = 5f;
        [SerializeField] private float lift = 1.5f;
        [SerializeField] private float reach = 0.3f;

        private readonly Collider[] near = new Collider[16];
        private float nextKick;

        private void FixedUpdate()
        {
            if (!NetworkServer.active || Time.time < nextKick || GetComponent<Item>().IsHeld) return;

            var sphere = GetComponent<SphereCollider>();
            Vector3 center = transform.TransformPoint(sphere.center);
            int count = Physics.OverlapSphereNonAlloc(center, sphere.radius * transform.lossyScale.x + reach, near);
            for (int i = 0; i < count; i++)
            {
                var player = near[i].GetComponentInParent<NetworkFirstPersonController>();
                if (player == null) continue;

                Vector3 away = Vector3.ProjectOnPlane(center - player.transform.position, Vector3.up).normalized;
                if (away == Vector3.zero) away = player.transform.forward;
                GetComponent<Rigidbody>().linearVelocity = away * kickSpeed + Vector3.up * lift;
                nextKick = Time.time + 0.3f;
                return;
            }
        }
    }
}
