using UnityEngine;

/// <summary>
/// Камера от первого лица: глаза Деда Мороза на санях (то, что нужно для шлема и платформы).
/// Вид сзади остался только для отладки: переключается клавишей C или кнопкой на руле (квадрат/треугольник).
/// </summary>
public class CameraRig : MonoBehaviour
{
    public Transform cameraTransform;
    public Transform seat;
    public Transform sleighRoot;
    public GameObject santa;
    public HeadTracker headTracker;
    public SleighInput input;

    public Vector3 firstPersonPosition = new Vector3(0f, 1.05f, 0.15f);
    public Vector3 chasePosition = new Vector3(0f, 2.8f, -6.5f);
    public float chasePitch = 13f;

    public bool ChaseView { get; private set; }

    private void Start()
    {
        Apply(false);
    }

    private void Update()
    {
        if (Cutscene.Playing) return;
        if (input != null && input.CameraTogglePressed()) Apply(!ChaseView);
    }

    private void Apply(bool chase)
    {
        ChaseView = chase;
        cameraTransform.SetParent(chase ? sleighRoot : seat, false);

        if (chase)
        {
            cameraTransform.localPosition = chasePosition;
            cameraTransform.localRotation = Quaternion.Euler(chasePitch, 0f, 0f);
        }
        else
        {
            cameraTransform.localPosition = firstPersonPosition;
            cameraTransform.localRotation = Quaternion.identity;
        }

        if (santa != null) santa.SetActive(chase);
        if (headTracker != null) headTracker.enabled = !chase;
    }
}
