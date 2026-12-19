using UnityEngine;

public enum PickupKind
{
    Gift,
    Mug,
    GoldGift
}

/// <summary>
/// Предмет на склоне. Подарок: очки и комбо, но Дед пьянеет. Кружка глинтвейна: очки x2 на время,
/// но Дед пьянеет сильно.
/// </summary>
public class Gift : MonoBehaviour
{
    public PickupKind kind = PickupKind.Gift;
    public float spinSpeed = 90f;
    [Tooltip("На сколько растёт градус от кружки глинтвейна.")]
    public float mugDrunk = 0.25f;

    public bool Collected { get; private set; }

    private void Update()
    {
        transform.Rotate(0f, spinSpeed * Time.deltaTime, 0f, Space.World);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (Collected) return;

        DrunkSleighController sleigh = other.GetComponentInParent<DrunkSleighController>();
        if (sleigh == null) return;

        Collected = true;
        sleigh.AddDrunk(kind == PickupKind.Mug ? mugDrunk : kind == PickupKind.GoldGift ? sleigh.drunkPerGift * 0.5f : sleigh.drunkPerGift);
        if (GameManager.Instance != null) GameManager.Instance.RegisterPickup(kind, transform.position);
        gameObject.SetActive(false);
    }
}
