using UnityEngine;

/// <summary>
/// Далёкий фон: горы на горизонте, луна и звёзды. Едет вместе с санями, поэтому всегда далеко.
/// Горы стоят на уровне настоящего горизонта: на их фоне хорошо видно, что склон идёт вниз.
/// </summary>
public class Backdrop : MonoBehaviour
{
    public Transform target;
    public float radius = 360f;

    private void Start()
    {
        Build();
    }

    private void LateUpdate()
    {
        if (target != null) transform.position = target.position;
    }

    private void Build()
    {
        Shader unlit = Shader.Find("Sprites/Default");
        var nearRidge = new Material(unlit) { color = new Color(0.12f, 0.15f, 0.30f) };
        var farRidge = new Material(unlit) { color = new Color(0.18f, 0.22f, 0.38f) };

        var rng = new System.Random(77);
        const int count = 30;
        for (int i = 0; i < count; i++)
        {
            float angle = (i + (float)rng.NextDouble() * 0.7f) / count * 360f;
            float distance = radius * (0.9f + (float)rng.NextDouble() * 0.25f);
            float height = 25f + (float)rng.NextDouble() * 55f;
            float span = 70f + (float)rng.NextDouble() * 90f;

            var peak = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            peak.name = "Ridge";
            Object.Destroy(peak.GetComponent<Collider>());
            peak.transform.SetParent(transform, false);
            Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            peak.transform.localPosition = dir * distance + Vector3.down * 10f;
            peak.transform.localScale = new Vector3(span, height * 2f, span);
            peak.GetComponent<Renderer>().sharedMaterial = i % 2 == 0 ? nearRidge : farRidge;
        }

        // Луна с мягким ореолом.
        Vector3 moonDir = Quaternion.Euler(-28f, 25f, 0f) * Vector3.forward;
        MakeDisc("Moon", moonDir * 340f, 26f, new Color(1f, 0.98f, 0.88f, 1f), unlit);
        MakeDisc("MoonHalo", moonDir * 345f, 70f, new Color(0.8f, 0.85f, 1f, 0.12f), unlit);

        BuildStars(unlit);
    }

    private void MakeDisc(string name, Vector3 localPosition, float diameter, Color color, Shader unlit)
    {
        var disc = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        disc.name = name;
        Object.Destroy(disc.GetComponent<Collider>());
        disc.transform.SetParent(transform, false);
        disc.transform.localPosition = localPosition;
        disc.transform.localScale = Vector3.one * diameter;
        disc.GetComponent<Renderer>().sharedMaterial = new Material(unlit) { color = color };
    }

    private void BuildStars(Shader unlit)
    {
        var go = new GameObject("Stars");
        go.transform.SetParent(transform, false);
        // Полусфера у частиц смотрит вдоль оси Z, поворачиваем её вверх.
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = new Material(unlit);

        var main = ps.main;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startLifetime = 100000f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.8f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, 0.45f), Color.white);
        main.maxParticles = 600;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)500) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = radius - 20f;
        shape.radiusThickness = 0f;

        ps.Play();
    }
}
