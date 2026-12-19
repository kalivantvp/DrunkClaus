using UnityEngine;

/// <summary>Препятствие (ёлка, пенёк): удар об него гасит скорость и засчитывается как столкновение.</summary>
public class Obstacle : MonoBehaviour
{
    [Tooltip("Во сколько раз падает скорость при ударе (0.35 = остаётся 35%).")]
    public float speedMultiplier = 0.6f;

    // Служебные поля для бонуса "чуть не задел" (их заполняет GameManager).
    [HideInInspector] public bool hit;
    [HideInInspector] public bool awarded;
    [HideInInspector] public float closest = 99f;
}
