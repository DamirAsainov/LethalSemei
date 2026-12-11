using UnityEngine;

/// <summary>Контроллер игрока, который умеет принимать отдачу оружия и даёт камеру для прицеливания.</summary>
public interface IRecoilReceiver
{
    /// pitchUp — градусы вверх, yaw — градусы вбок. Камера сама возвращается после очереди.
    void AddRecoilKick(float pitchUp, float yaw);
    Transform AimTransform { get; }
}
