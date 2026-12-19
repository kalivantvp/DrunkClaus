using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Простое слежение камеры за головой в шлеме (без XR Interaction Toolkit).
/// Работает, только когда в Project Settings включён XR (XR Plug-in Management → OpenXR).
/// Без шлема ничего не делает, камера просто сидит на санях.
/// </summary>
public class HeadTracker : MonoBehaviour
{
    [Tooltip("Где у Деда глаза относительно саней, когда шлем лежит ровно по центру.")]
    public Vector3 seatOffset = new Vector3(0f, 1.05f, 0.15f);

    private InputDevice _head;
    private bool _hasOrigin;
    private Vector3 _originPosition;
    private float _originYaw;

    /// <summary>
    /// Запоминает текущее положение головы как "сидит ровно по центру и смотрит вперёд".
    /// Нужно, чтобы глаза в игре были на уровне сиденья, а не на высоте роста игрока над полом. Вызывается при старте заезда.
    /// </summary>
    public void Recenter()
    {
        _hasOrigin = false;
    }

    private void LateUpdate()
    {
        if (!XRSettings.isDeviceActive) return;

        if (!_head.isValid)
        {
            _head = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
        }

        if (_head.isValid
            && _head.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 position)
            && _head.TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion rotation))
        {
            if (!_hasOrigin)
            {
                _hasOrigin = true;
                _originPosition = position;
                _originYaw = rotation.eulerAngles.y;
            }

            // Смещение головы считаем от точки центрирования и поворачиваем так, чтобы взгляд при центрировании шёл вперёд по саням.
            Quaternion yaw = Quaternion.Euler(0f, -_originYaw, 0f);
            transform.localPosition = seatOffset + yaw * (position - _originPosition);
            transform.localRotation = yaw * rotation;
        }
    }
}
