using Mirror;
using UnityEngine;

namespace Transports
{
    /// <summary>
    /// Трамвай ездит по ломаной туда и обратно, постояв на концах.
    /// Положение считается из сетевого времени, поэтому у всех игроков оно одинаковое
    /// без NetworkIdentity и пересылки позиции.
    /// </summary>
    public class TramShuttle : MonoBehaviour
    {
        public Vector3[] path;
        public float speed = 8f;
        public float waitAtEnds = 6f;

        private float length;

        private void Start()
        {
            for (int i = 1; i < path.Length; i++)
                length += Vector3.Distance(path[i - 1], path[i]);
        }

        private void Update()
        {
            if (length <= 0f) return;

            float ride = length / speed, leg = ride + waitAtEnds;
            float t = (float)(NetworkTime.time % (2.0 * leg));
            float along = t < leg
                ? Mathf.Clamp01(t / ride)
                : 1f - Mathf.Clamp01((t - leg) / ride);
            Place(along * length);
        }

        /// <summary>Ставит вагон в точку пути. Он не разворачивается: едет назад, как из второй кабины.</summary>
        public void Place(float distance)
        {
            for (int i = 1; i < path.Length; i++)
            {
                float segment = Vector3.Distance(path[i - 1], path[i]);
                if (distance <= segment || i == path.Length - 1)
                {
                    Vector3 direction = path[i] - path[i - 1];
                    transform.SetPositionAndRotation(
                        Vector3.Lerp(path[i - 1], path[i], distance / segment),
                        Quaternion.LookRotation(direction, Vector3.up));
                    return;
                }
                distance -= segment;
            }
        }
    }
}
