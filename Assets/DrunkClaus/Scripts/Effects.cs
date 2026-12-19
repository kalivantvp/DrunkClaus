using UnityEngine;

/// <summary>Мелкие эффекты, которые создаются из кода: фейерверк.</summary>
public static class Effects
{
    private static Material _particleMaterial;

    public static void Burst(Vector3 position, Color colorA, Color colorB, int count = 140)
    {
        var go = new GameObject("Firework");
        go.transform.position = position;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        if (_particleMaterial == null) _particleMaterial = new Material(Shader.Find("Sprites/Default"));
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = _particleMaterial;

        var main = ps.main;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 14f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
        main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
        main.gravityModifier = 0.5f;
        main.maxParticles = 400;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.3f;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

        ps.Play();
        Object.Destroy(go, 4f);
    }
}
