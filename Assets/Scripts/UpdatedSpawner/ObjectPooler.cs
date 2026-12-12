using System;
using System.Collections.Generic;
using Mirror;
using UnityEngine;

namespace UpdatedSpawner
{
    public class ObjectPooler : NetworkBehaviour
    {
        [System.Serializable]
        public class PoolItem
        {
            public string tag;
            public GameObject prefab;
            public int size;
        }

        public List<PoolItem> itemsToPool;
        public Dictionary<string, Queue<GameObject>> poolDictionary;

        public static ObjectPooler Instance;

        public override void OnStartServer()
        {
            Instance = this;
            poolDictionary = new Dictionary<string, Queue<GameObject>>();

            foreach (var item in itemsToPool)
            {
                Queue<GameObject> objectPool = new Queue<GameObject>();

                for (int i = 0; i < item.size; i++)
                {
                    GameObject obj = Instantiate(item.prefab);
                    obj.SetActive(false);
                    objectPool.Enqueue(obj);
                }

                poolDictionary[item.tag] = objectPool;
            }
        }

        /// <summary>
        /// Достаёт объект из пула и спавнит его по сети. Объект уходит из очереди насовсем:
        /// раньше он сразу вставал обратно, и один и тот же объект могли заспавнить дважды.
        /// beforeSpawn вызывается до NetworkServer.Spawn: спавнер кладёт сюда данные для OnStartServer.
        /// </summary>
        public GameObject SpawnFromPool(string tag, Vector3 position, Quaternion rotation, Action<GameObject> beforeSpawn = null)
        {
            if (!NetworkServer.active) return null;
            if (!poolDictionary.ContainsKey(tag)) return null;

            if (poolDictionary[tag].Count == 0)
            {
                Debug.LogWarning("Пул пуст: " + tag + ". Увеличьте size в ObjectPooler.");
                return null;
            }

            GameObject obj = poolDictionary[tag].Dequeue();

            obj.transform.position = position;
            obj.transform.rotation = rotation;
            beforeSpawn?.Invoke(obj);
            obj.SetActive(true);

            NetworkServer.Spawn(obj);
            return obj;
        }
    }
}
