using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Бесконечный снежный склон. Склон нарезается на куски по 100 м: впереди куски создаются
/// (ёлки, пеньки, кочки, подарки, кружки, столбики, стрелки), позади удаляются. Один и тот же кусок
/// всегда получается одинаковым (генерация по номеру куска). Куски собираются по частям на нескольких кадрах,
/// чтобы не было подвисаний.
/// Чтобы было видно, что это склон: снег с текстурой, золотые стрелки вниз по склону, столбики-леденцы,
/// ворота деревни каждые 500 м, холмы и лес по бокам, горы на горизонте (Backdrop).
/// </summary>
public class SlopeWorld : MonoBehaviour
{
    public Transform target;
    [Tooltip("Ширина трассы между бортиками, м.")]
    public float width = 70f;
    public float chunkLength = 100f;
    public int chunksAhead = 3;
    public int chunksBehind = 1;
    public int seed = 1203;

    /// <summary>С какой отметки вдоль спуска стартуют сани.</summary>
    public const float StartS = 25f;
    /// <summary>Через сколько метров стоят ворота деревни.</summary>
    public const float CheckpointInterval = 500f;

    /// <summary>Крутизна склона, градусы. Чем больше, тем лучше видно, что едешь вниз.</summary>
    public const float SlopeAngle = 16f;
    private const float GroundWidth = 500f;
    private const float GroundLength = 700f;
    private const float GroundAhead = 150f;
    private const float GroundStep = 40f; // кратно размеру плитки снега, чтобы текстура не "прыгала"
    private const float SnowTile = 8f;

    private static readonly float[] LayerY = { 1.7f, 2.8f, 3.7f };
    private static readonly float[] LayerRx = { 1.3f, 0.95f, 0.55f };
    private static readonly float[] LayerRy = { 1.1f, 0.9f, 0.7f };

    private static readonly Dictionary<PrimitiveType, Mesh> MeshCache = new Dictionary<PrimitiveType, Mesh>();

    public Vector3 Forward { get; private set; }
    public Vector3 Up { get; private set; }
    public Vector3 Right { get; private set; }
    public Quaternion Rotation { get; private set; }
    public PhysicsMaterial IceMaterial { get; private set; }

    private Material _snow, _snowPlain, _wall, _trunk, _leaf, _snowCap, _stump, _white, _red, _gold;
    private Material _arrow, _window, _mug, _steam;
    private Material[] _giftBoxMats;
    private Material[] _bulbMats;

    private Transform _ground, _wallLeft, _wallRight;
    private float _groundS;
    private bool _building;
    private bool _forceFull = true;
    private readonly Dictionary<int, GameObject> _chunks = new Dictionary<int, GameObject>();
    private readonly List<int> _toRemove = new List<int>();

    // ---------------------------------------------------------------- геометрия склона

    /// <summary>Точка на поверхности склона: x вбок, s вдоль спуска.</summary>
    public Vector3 SlopePoint(float x, float s) => Right * x + Forward * s;

    /// <summary>Сколько метров вдоль спуска от начала координат.</summary>
    public float SlopeS(Vector3 worldPosition) => Vector3.Dot(worldPosition, Forward);

    /// <summary>Линия "проезда": вдоль неё нет ёлок и пеньков, и лежат подарки.</summary>
    public static float Corridor(float s) => Mathf.Sin(s / 60f) * 14f + Mathf.Sin(s / 23f) * 6f;

    // ---------------------------------------------------------------- жизненный цикл

    private void Awake()
    {
        float angle = SlopeAngle * Mathf.Deg2Rad;
        Forward = new Vector3(0f, -Mathf.Sin(angle), Mathf.Cos(angle));
        Up = new Vector3(0f, Mathf.Cos(angle), Mathf.Sin(angle));
        Right = Vector3.right;
        Rotation = Quaternion.LookRotation(Forward, Up);

        IceMaterial = new PhysicsMaterial("Ice")
        {
            dynamicFriction = 0f,
            staticFriction = 0f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum
        };

        Texture2D snowTexture = MakeSnowTexture(out float snowAverage);
        var snowColor = new Color(0.93f, 0.96f, 1f);
        _snow = MakeMaterial(snowColor, 0.25f);
        _snow.mainTexture = snowTexture;
        _snowPlain = MakeMaterial(new Color(snowColor.r * snowAverage, snowColor.g * snowAverage, snowColor.b * snowAverage, 1f), 0.25f);

        _wall = MakeMaterial(new Color(0.62f, 0.70f, 0.88f), 0.2f);
        _trunk = MakeMaterial(new Color(0.30f, 0.20f, 0.12f), 0.05f);
        _leaf = MakeMaterial(new Color(0.06f, 0.30f, 0.20f), 0.05f);
        _snowCap = MakeMaterial(new Color(0.95f, 0.97f, 1f), 0.2f);
        _stump = MakeMaterial(new Color(0.42f, 0.28f, 0.16f), 0.05f);
        _white = MakeMaterial(Color.white, 0.3f);
        _red = MakeMaterial(new Color(0.85f, 0.08f, 0.08f), 0.4f);
        _gold = MakeGlowMaterial(new Color(1f, 0.8f, 0.2f));
        _arrow = MakeGlowMaterial(new Color(1f, 0.6f, 0.1f));
        _window = MakeGlowMaterial(new Color(1f, 0.8f, 0.35f));
        _mug = MakeGlowMaterial(new Color(1f, 0.4f, 0.1f));
        _steam = MakeMaterial(new Color(1f, 1f, 1f), 0.1f);

        _giftBoxMats = new[]
        {
            MakeMaterial(new Color(0.85f, 0.10f, 0.10f), 0.3f),
            MakeMaterial(new Color(0.10f, 0.60f, 0.20f), 0.3f),
            MakeMaterial(new Color(0.95f, 0.75f, 0.10f), 0.3f),
            MakeMaterial(new Color(0.20f, 0.40f, 0.90f), 0.3f)
        };

        _bulbMats = new[]
        {
            MakeGlowMaterial(new Color(1f, 0.15f, 0.15f)),
            MakeGlowMaterial(new Color(0.2f, 1f, 0.3f)),
            MakeGlowMaterial(new Color(1f, 0.85f, 0.2f)),
            MakeGlowMaterial(new Color(0.3f, 0.5f, 1f))
        };

        BuildGround();
    }

    private void Update()
    {
        if (target == null) return;

        float s = SlopeS(target.position);

        if (Mathf.Abs(s - _groundS) > GroundStep)
        {
            _groundS = Mathf.Round(s / GroundStep) * GroundStep;
            PlaceGround();
        }

        bool full = _forceFull;
        _forceFull = false;

        int current = Mathf.FloorToInt(s / chunkLength);
        for (int i = Mathf.Max(0, current - chunksBehind); i <= current + chunksAhead; i++)
        {
            if (_chunks.ContainsKey(i)) continue;

            // Ближние куски нужны сразу, дальние собираются по частям на нескольких кадрах.
            bool urgent = full || i <= current + 1;
            if (urgent) CreateChunk(i, true);
            else if (!_building) CreateChunk(i, false);
        }

        _toRemove.Clear();
        foreach (KeyValuePair<int, GameObject> pair in _chunks)
        {
            if (pair.Key < current - chunksBehind || pair.Key > current + chunksAhead + 1) _toRemove.Add(pair.Key);
        }

        foreach (int key in _toRemove)
        {
            Destroy(_chunks[key]);
            _chunks.Remove(key);
        }
    }

    /// <summary>Выкидывает все куски: они создадутся заново (подарки снова на местах).</summary>
    public void ResetWorld()
    {
        StopAllCoroutines();
        _building = false;

        foreach (GameObject chunk in _chunks.Values) Destroy(chunk);
        _chunks.Clear();
        _groundS = 0f;
        _forceFull = true;
        PlaceGround();
    }

    // ---------------------------------------------------------------- земля и бортики

    private void BuildGround()
    {
        var ground = new GameObject("Slope");
        ground.transform.SetParent(transform, false);
        ground.AddComponent<MeshFilter>().sharedMesh = MakeGroundMesh();

        var groundRenderer = ground.AddComponent<MeshRenderer>();
        groundRenderer.sharedMaterial = _snow;
        groundRenderer.shadowCastingMode = ShadowCastingMode.Off;
        groundRenderer.receiveShadows = false;

        var box = ground.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, -1f, 0f);
        box.size = new Vector3(GroundWidth, 2f, GroundLength);
        box.sharedMaterial = IceMaterial;
        _ground = ground.transform;

        _wallLeft = BuildWall("WallLeft");
        _wallRight = BuildWall("WallRight");
        PlaceGround();
    }

    /// <summary>Плоский прямоугольник: UV считаются в метрах/плитку, поэтому текстура не растягивается.</summary>
    private static Mesh MakeGroundMesh()
    {
        float hx = GroundWidth * 0.5f;
        float hz = GroundLength * 0.5f;

        var mesh = new Mesh { name = "SlopeGround" };
        mesh.vertices = new[]
        {
            new Vector3(-hx, 0f, -hz), new Vector3(hx, 0f, -hz), new Vector3(hx, 0f, hz), new Vector3(-hx, 0f, hz)
        };
        mesh.uv = new[]
        {
            new Vector2(-hx / SnowTile, -hz / SnowTile), new Vector2(hx / SnowTile, -hz / SnowTile),
            new Vector2(hx / SnowTile, hz / SnowTile), new Vector2(-hx / SnowTile, hz / SnowTile)
        };
        mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        mesh.triangles = new[] { 0, 3, 2, 0, 2, 1 };
        mesh.RecalculateBounds();
        return mesh;
    }

    private Transform BuildWall(string name)
    {
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = name;
        wall.transform.SetParent(transform, false);
        wall.transform.localScale = new Vector3(1.5f, 4f, GroundLength);
        var wallRenderer = wall.GetComponent<Renderer>();
        wallRenderer.sharedMaterial = _wall;
        wallRenderer.shadowCastingMode = ShadowCastingMode.Off;
        wall.GetComponent<Collider>().sharedMaterial = IceMaterial;
        return wall.transform;
    }

    private void PlaceGround()
    {
        Vector3 center = Forward * (_groundS + GroundAhead);
        _ground.SetPositionAndRotation(center, Rotation);
        _wallLeft.SetPositionAndRotation(center - Right * (width * 0.5f + 0.75f) + Up * 2f, Rotation);
        _wallRight.SetPositionAndRotation(center + Right * (width * 0.5f + 0.75f) + Up * 2f, Rotation);
    }

    /// <summary>
    /// Бесшовная текстура снега: сумма волн с целыми частотами. Есть пятна света и тени, мелкая крошка
    /// и блёстки. По ней в движении хорошо видно скорость.
    /// </summary>
    private static Texture2D MakeSnowTexture(out float average)
    {
        const int size = 256;
        const int waves = 8;

        var rng = new System.Random(5);
        var fx = new int[waves];
        var fy = new int[waves];
        var phase = new float[waves];
        var amp = new float[waves];
        float ampSum = 0f;
        for (int i = 0; i < waves; i++)
        {
            fx[i] = rng.Next(1, 9) * (rng.Next(2) == 0 ? 1 : -1);
            fy[i] = rng.Next(1, 9) * (rng.Next(2) == 0 ? 1 : -1);
            phase[i] = (float)rng.NextDouble() * Mathf.PI * 2f;
            amp[i] = 1f / (1f + 0.35f * (Mathf.Abs(fx[i]) + Mathf.Abs(fy[i])));
            ampSum += amp[i];
        }

        var pixels = new Color32[size * size];
        float total = 0f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                float v = y / (float)size;

                float n = 0f;
                for (int i = 0; i < waves; i++)
                {
                    n += amp[i] * Mathf.Sin(Mathf.PI * 2f * (fx[i] * u + fy[i] * v) + phase[i]);
                }

                n /= ampSum; // примерно от -1 до 1
                float shade = 0.70f + 0.30f * (n * 0.5f + 0.5f);

                double roll = rng.NextDouble();
                if (roll < 0.004) shade = 1f;          // блёстки
                else if (roll < 0.03) shade *= 0.88f;  // крошка потемнее

                total += shade;
                pixels[y * size + x] = new Color32(
                    (byte)(Mathf.Clamp01(shade * 0.94f) * 255f),
                    (byte)(Mathf.Clamp01(shade * 0.97f) * 255f),
                    (byte)(Mathf.Clamp01(shade) * 255f),
                    255);
            }
        }

        average = total / (size * size);

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "Snow",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 4
        };
        texture.SetPixels32(pixels);
        texture.Apply(true);
        return texture;
    }

    // ---------------------------------------------------------------- куски склона

    private void CreateChunk(int index, bool immediate)
    {
        var root = new GameObject("Chunk " + index);
        root.transform.SetParent(transform, false);
        _chunks[index] = root;

        IEnumerator routine = BuildChunk(index, root.transform);
        if (immediate)
        {
            while (routine.MoveNext()) { }
        }
        else
        {
            StartCoroutine(RunBuild(routine));
        }
    }

    private IEnumerator RunBuild(IEnumerator routine)
    {
        _building = true;
        while (routine.MoveNext()) yield return null;
        _building = false;
    }

    private IEnumerator BuildChunk(int index, Transform parent)
    {
        var rng = new System.Random(seed + index * 7919);
        float s0 = index * chunkLength;
        float s1 = s0 + chunkLength;
        float difficulty = Mathf.Clamp01(index / 30f);
        float half = width * 0.5f;

        // Ворота деревни стоят каждые 500 м от старта.
        float gateS = -1000f;
        float gateIndex = Mathf.Ceil((s0 - StartS) / CheckpointInterval);
        if (gateIndex >= 1f)
        {
            float gatePosition = StartS + gateIndex * CheckpointInterval;
            if (gatePosition < s1) gateS = gatePosition;
        }

        // Подарки лежат вдоль извилистой линии проезда.
        var spots = new List<Vector2>();
        const int giftCount = 5;
        for (int i = 0; i < giftCount; i++)
        {
            float s = s0 + (i + Rand(rng, 0.2f, 0.8f)) * chunkLength / giftCount;
            float x = Mathf.Clamp(Corridor(s) + Rand(rng, -4f, 4f), -half + 4f, half - 4f);
            if (s < 50f || Mathf.Abs(s - gateS) < 8f) continue;

            spots.Add(new Vector2(x, s));
            MakeGift(SlopePoint(x, s) + Up * 0.9f, parent, _giftBoxMats[rng.Next(_giftBoxMats.Length)]);
        }

        // Кружка глинтвейна: лежит чуть в стороне от линии проезда, за ней надо свернуть.
        double mugRoll = rng.NextDouble();
        float mugS = s0 + Rand(rng, 15f, 85f);
        float mugX = Mathf.Clamp(Corridor(mugS) + Rand(rng, -9f, 9f), -half + 4f, half - 4f);
        if (index >= 1 && mugRoll < 0.7 && Mathf.Abs(mugS - gateS) > 8f)
        {
            spots.Add(new Vector2(mugX, mugS));
            MakeMug(SlopePoint(mugX, mugS) + Up * 1.0f, parent);
        }

        // Золотой подарок: редкий, лежит чуть в стороне, даёт много очков и тепла.
        double goldRoll = rng.NextDouble();
        float goldS = s0 + Rand(rng, 20f, 80f);
        float goldX = Mathf.Clamp(Corridor(goldS) + Rand(rng, -7f, 7f), -half + 4f, half - 4f);
        if (index >= 1 && goldRoll < 0.3 && Mathf.Abs(goldS - gateS) > 8f && Mathf.Abs(goldS - mugS) > 12f)
        {
            spots.Add(new Vector2(goldX, goldS));
            MakeGoldGift(SlopePoint(goldX, goldS) + Up * 1.0f, parent);
        }

        // Стрелки вниз по склону вдоль линии проезда: сразу видно, куда уклон.
        for (float s = s0 + 10f; s < s1; s += 20f)
        {
            if (s < 40f) continue;
            MakeArrow(Corridor(s), s, parent);
        }

        // Столбики-леденцы по обе стороны линии проезда.
        int postIndex = 0;
        for (float s = s0 + 6f; s < s1; s += 14f)
        {
            postIndex++;
            if (s < 30f) continue;
            float c = Corridor(s);
            MakePost(Mathf.Clamp(c - 5.5f, -half + 2f, half - 2f), s, parent, postIndex);
            MakePost(Mathf.Clamp(c + 5.5f, -half + 2f, half - 2f), s, parent, postIndex + 2);
        }

        if (gateS > 0f)
        {
            MakeGate(gateS, parent);
            MakeVillage(gateS, half, parent, rng);
        }

        yield return null;

        // Ёлки.
        int treeCount = Mathf.RoundToInt(Mathf.Lerp(12f, 32f, difficulty));
        int placed = 0;
        int tries = 0;
        while (placed < treeCount && tries < treeCount * 6)
        {
            tries++;
            if (!PickSpot(rng, s0, 5f, spots, gateS, out float x, out float s)) continue;
            MakeTree(SlopePoint(x, s), Rand(rng, 0.9f, 1.6f), parent, rng);
            placed++;
            if (placed % 8 == 0) yield return null;
        }

        yield return null;

        // Пеньки.
        int stumpCount = Mathf.RoundToInt(Mathf.Lerp(6f, 14f, difficulty));
        placed = 0;
        tries = 0;
        while (placed < stumpCount && tries < stumpCount * 6)
        {
            tries++;
            if (!PickSpot(rng, s0, 3.5f, spots, gateS, out float x, out float s)) continue;
            MakeStump(SlopePoint(x, s), Rand(rng, 0.8f, 1.4f), parent);
            placed++;
        }

        // Кочки: могут быть и на линии проезда.
        int bumpCount = Mathf.RoundToInt(Mathf.Lerp(8f, 13f, difficulty));
        for (int i = 0; i < bumpCount; i++)
        {
            float s = s0 + Rand(rng, 0f, chunkLength);
            float x = Rand(rng, -half + 3f, half - 3f);
            float bumpRadius = Rand(rng, 4f, 6f);
            float bumpHeight = Rand(rng, 0.4f, 0.7f);
            if (s < 40f) continue;
            MakeBump(SlopePoint(x, s), bumpRadius, bumpHeight, parent);
        }

        yield return null;

        // Лес за бортиками: даёт ощущение скорости и глубины.
        for (int i = 0; i < 22; i++)
        {
            float side = rng.Next(2) == 0 ? -1f : 1f;
            float fx = side * (half + Rand(rng, 4f, 30f));
            float fs = s0 + Rand(rng, 0f, chunkLength);
            float scale = Rand(rng, 1.2f, 3.2f);
            MakeFarTree(SlopePoint(fx, fs), scale, parent);
            if (i % 11 == 10) yield return null;
        }

        // Холмы ещё дальше.
        for (int i = 0; i < 6; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            float radius = Rand(rng, 12f, 24f);
            float hillHeight = Rand(rng, 3f, 8f);
            float hx = side * (half + 35f + radius + Rand(rng, 0f, 60f));
            float hs = s0 + Rand(rng, 0f, chunkLength);
            MakeCap(SlopePoint(hx, hs), radius, hillHeight, parent, false);
        }
    }

    private bool PickSpot(System.Random rng, float s0, float corridorClearance, List<Vector2> others,
        float gateS, out float x, out float s)
    {
        float half = width * 0.5f;
        x = Rand(rng, -half + 2f, half - 2f);
        s = s0 + Rand(rng, 0f, chunkLength);

        if (s < 45f) return false;
        if (Mathf.Abs(x - Corridor(s)) < corridorClearance) return false;

        // Под воротами и рядом с ними чисто.
        if (Mathf.Abs(s - gateS) < 4f && Mathf.Abs(x - Corridor(gateS)) < 11f) return false;

        var spot = new Vector2(x, s);
        foreach (Vector2 other in others)
        {
            if ((other - spot).sqrMagnitude < 25f) return false;
        }

        return true;
    }

    // ---------------------------------------------------------------- предметы

    private void MakeTree(Vector3 basePos, float scale, Transform parent, System.Random rng)
    {
        var root = new GameObject("Tree");
        root.transform.SetParent(parent, false);
        root.transform.position = basePos;
        root.AddComponent<Obstacle>().speedMultiplier = 0.55f;

        string firName = "DC_Fir" + rng.Next(3);
        GameObject firModel = DCModels.Spawn(firName, root.transform, Vector3.zero,
            Quaternion.Euler(0f, Rand(rng, 0f, 360f), 0f), scale);
        if (firModel == null)
        {
            BuildPrimitiveTree(root.transform, scale, rng);
        }

        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.center = new Vector3(0f, 2f * scale, 0f);
        capsule.radius = 0.7f * scale;
        capsule.height = 4f * scale;
    }

    /// <summary>Запасная ёлка из примитивов, если модель из Blender не нашлась.</summary>
    private void BuildPrimitiveTree(Transform root, float scale, System.Random rng)
    {
        AddPart("Trunk", PrimitiveType.Cylinder, root, new Vector3(0f, 0.6f * scale, 0f),
            new Vector3(0.35f * scale, 0.6f * scale, 0.35f * scale), _trunk);
        AddPart("LeavesLow", PrimitiveType.Sphere, root, new Vector3(0f, LayerY[0] * scale, 0f),
            new Vector3(LayerRx[0] * 2f, LayerRy[0] * 2f, LayerRx[0] * 2f) * scale, _leaf);
        AddPart("LeavesMid", PrimitiveType.Sphere, root, new Vector3(0f, LayerY[1] * scale, 0f),
            new Vector3(LayerRx[1] * 2f, LayerRy[1] * 2f, LayerRx[1] * 2f) * scale, _leaf);
        AddPart("LeavesTopSnow", PrimitiveType.Sphere, root, new Vector3(0f, LayerY[2] * scale, 0f),
            new Vector3(LayerRx[2] * 2f, LayerRy[2] * 2f, LayerRx[2] * 2f) * scale, _snowCap);
        AddPart("Star", PrimitiveType.Sphere, root, new Vector3(0f, 4.4f * scale, 0f),
            Vector3.one * 0.3f, _bulbMats[2]);

        // Новогодние огоньки на ветках.
        for (int k = 0; k < 4; k++)
        {
            int layer = rng.Next(3);
            float theta = Rand(rng, 0f, Mathf.PI * 2f);
            float phi = Rand(rng, -0.2f, 0.9f);
            var p = new Vector3(
                Mathf.Cos(phi) * Mathf.Cos(theta) * LayerRx[layer],
                LayerY[layer] + Mathf.Sin(phi) * LayerRy[layer],
                Mathf.Cos(phi) * Mathf.Sin(theta) * LayerRx[layer]) * scale;
            AddPart("Bulb", PrimitiveType.Sphere, root, p, Vector3.one * 0.2f, _bulbMats[rng.Next(_bulbMats.Length)]);
        }

    }

    private void MakeFarTree(Vector3 basePos, float scale, Transform parent)
    {
        var root = new GameObject("FarTree");
        root.transform.SetParent(parent, false);
        root.transform.position = basePos;

        GameObject farModel = DCModels.Spawn("DC_FarFir", root.transform, Vector3.zero,
            Quaternion.Euler(0f, (basePos.x * 37.1f + basePos.z * 11.3f) % 360f, 0f), scale * 0.95f);
        if (farModel == null)
        {
            AddPart("Crown", PrimitiveType.Sphere, root.transform, new Vector3(0f, 1.7f * scale, 0f),
                new Vector3(2.4f * scale, 3.4f * scale, 2.4f * scale), _leaf);
            AddPart("Snow", PrimitiveType.Sphere, root.transform, new Vector3(0f, 3.3f * scale, 0f),
                new Vector3(1.3f * scale, 1.5f * scale, 1.3f * scale), _snowCap);
        }
    }

    private void MakeStump(Vector3 basePos, float scale, Transform parent)
    {
        var root = new GameObject("Stump");
        root.transform.SetParent(parent, false);
        root.transform.position = basePos;
        root.AddComponent<Obstacle>().speedMultiplier = 0.65f;

        GameObject stumpModel = DCModels.Spawn("DC_Stump" + ((int)(Mathf.Abs(basePos.x * 7.3f + basePos.z * 3.1f)) % 2), root.transform,
            Vector3.zero, Quaternion.Euler(0f, (basePos.x * 53.7f + basePos.z * 17.9f) % 360f, 0f), scale);
        if (stumpModel != null)
        {
            var stumpCollider = root.AddComponent<CapsuleCollider>();
            stumpCollider.center = new Vector3(0f, 0.3f * scale, 0f);
            stumpCollider.radius = 0.45f * scale;
            stumpCollider.height = 0.9f * scale;
            return;
        }

        // Запасной вариант из примитивов. Коллайдер у цилиндра точно совпадает с формой.
        var log = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        log.name = "Log";
        log.transform.SetParent(root.transform, false);
        log.transform.localPosition = new Vector3(0f, 0.3f * scale, 0f);
        log.transform.localScale = new Vector3(0.9f * scale, 0.3f * scale, 0.9f * scale);
        var logRenderer = log.GetComponent<Renderer>();
        logRenderer.sharedMaterial = _stump;
        logRenderer.shadowCastingMode = ShadowCastingMode.Off;

        AddPart("SnowCap", PrimitiveType.Sphere, root.transform, new Vector3(0f, 0.62f * scale, 0f),
            new Vector3(0.8f * scale, 0.14f * scale, 0.8f * scale), _snowCap);
    }

    /// <summary>Кочка с коллайдером.</summary>
    private void MakeBump(Vector3 surfacePoint, float radiusOnSurface, float height, Transform parent)
    {
        MakeCap(surfacePoint, radiusOnSurface, height, parent, true);
    }

    /// <summary>
    /// Холм или кочка: верхушка большой сферы, наполовину утопленной в снег.
    /// Так край пологий, и сани заезжают на кочку, а не врезаются в стенку.
    /// </summary>
    private void MakeCap(Vector3 surfacePoint, float radiusOnSurface, float height, Transform parent, bool solid)
    {
        float sphereRadius = (radiusOnSurface * radiusOnSurface + height * height) / (2f * height);
        Vector3 center = surfacePoint - Up * (sphereRadius - height);

        GameObject cap;
        if (solid)
        {
            cap = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            cap.name = "Bump";
            cap.transform.SetParent(parent, false);
            cap.transform.position = center;
            cap.transform.localScale = Vector3.one * (sphereRadius * 2f);
            var capRenderer = cap.GetComponent<Renderer>();
            capRenderer.sharedMaterial = _snowPlain;
            capRenderer.shadowCastingMode = ShadowCastingMode.Off;
            cap.GetComponent<Collider>().sharedMaterial = IceMaterial;
        }
        else
        {
            cap = AddPart("Hill", PrimitiveType.Sphere, parent, center, Vector3.one * (sphereRadius * 2f), _snowPlain);
        }
    }

    private void MakeGift(Vector3 position, Transform parent, Material boxMaterial)
    {
        var root = new GameObject("Gift");
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(position, Rotation);
        root.AddComponent<Gift>();

        GameObject model = null;
        if (DCModels.Available && DCModels.Exists("DC_Gift"))
        {
            if (!_giftPaints.TryGetValue(boxMaterial, out Material paint) || paint == null)
            {
                paint = DCModels.PaintCopy(boxMaterial.color, 0.45f);
                _giftPaints[boxMaterial] = paint;
            }

            model = DCModels.Spawn("DC_Gift", root.transform, Vector3.zero, Quaternion.Euler(0f, 180f, 0f));
            if (model != null) DCModels.SetPaint(model, paint);
        }

        if (model == null)
        {
            AddPart("Box", PrimitiveType.Cube, root.transform, Vector3.zero, Vector3.one * 0.8f, boxMaterial);
            AddPart("RibbonA", PrimitiveType.Cube, root.transform, Vector3.zero, new Vector3(0.84f, 0.84f, 0.16f), _white);
            AddPart("RibbonB", PrimitiveType.Cube, root.transform, Vector3.zero, new Vector3(0.16f, 0.84f, 0.84f), _white);
        }

        var trigger = root.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.radius = 1.4f;
    }

    private readonly Dictionary<Material, Material> _giftPaints = new Dictionary<Material, Material>();

    /// <summary>Золотой подарок: большой, светится золотом и вращается быстрее.</summary>
    private void MakeGoldGift(Vector3 position, Transform parent)
    {
        var root = new GameObject("GoldGift");
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(position, Rotation);
        var pickup = root.AddComponent<Gift>();
        pickup.kind = PickupKind.GoldGift;
        pickup.spinSpeed = 150f;

        if (DCModels.Spawn("DC_GoldGift", root.transform, Vector3.zero, Quaternion.Euler(0f, 180f, 0f)) == null)
        {
            Material gold = MakeGlowMaterial(new Color(1f, 0.78f, 0.12f));
            Material ribbon = MakeGlowMaterial(new Color(1f, 0.25f, 0.2f));
            AddPart("Box", PrimitiveType.Cube, root.transform, Vector3.zero, Vector3.one * 1.1f, gold);
            AddPart("RibbonA", PrimitiveType.Cube, root.transform, Vector3.zero, new Vector3(1.16f, 1.16f, 0.2f), ribbon);
            AddPart("RibbonB", PrimitiveType.Cube, root.transform, Vector3.zero, new Vector3(0.2f, 1.16f, 1.16f), ribbon);
            AddPart("Bow", PrimitiveType.Sphere, root.transform, new Vector3(0f, 0.68f, 0f), Vector3.one * 0.35f, ribbon);
        }

        var lightGo = new GameObject("Glow");
        lightGo.transform.SetParent(root.transform, false);
        var glow = lightGo.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = new Color(1f, 0.8f, 0.3f);
        glow.intensity = 2.5f;
        glow.range = 7f;
        glow.shadows = LightShadows.None;

        var trigger = root.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.radius = 1.6f;
    }

    /// <summary>Кружка глинтвейна: светится оранжевым, пар идёт вверх.</summary>
    private void MakeMug(Vector3 position, Transform parent)
    {
        var root = new GameObject("Mug");
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(position, Rotation);
        var pickup = root.AddComponent<Gift>();
        pickup.kind = PickupKind.Mug;

        if (DCModels.Spawn("DC_Mug", root.transform, Vector3.zero, Quaternion.Euler(0f, 180f, 0f)) == null)
        {
            AddPart("Cup", PrimitiveType.Cylinder, root.transform, Vector3.zero, new Vector3(0.7f, 0.4f, 0.7f), _mug);
            AddPart("Handle", PrimitiveType.Cylinder, root.transform, new Vector3(0.42f, 0f, 0f), new Vector3(0.3f, 0.06f, 0.3f), _gold,
                new Vector3(90f, 0f, 0f));
        }

        AddPart("Steam1", PrimitiveType.Sphere, root.transform, new Vector3(0f, 0.65f, 0f), Vector3.one * 0.28f, _steam);
        AddPart("Steam2", PrimitiveType.Sphere, root.transform, new Vector3(0.1f, 1.0f, 0.05f), Vector3.one * 0.2f, _steam);
        AddPart("Steam3", PrimitiveType.Sphere, root.transform, new Vector3(-0.05f, 1.3f, 0f), Vector3.one * 0.14f, _steam);

        var trigger = root.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.radius = 1.7f;
    }

    // ---------------------------------------------------------------- подсказки, что это склон

    /// <summary>Золотая стрелка на снегу, острием вниз по склону.</summary>
    private void MakeArrow(float x, float s, Transform parent)
    {
        Vector3 tip = SlopePoint(x, s) + Up * 0.06f;
        for (int side = -1; side <= 1; side += 2)
        {
            Quaternion barRotation = Rotation * Quaternion.Euler(0f, 145f * side, 0f);
            Vector3 direction = barRotation * Vector3.forward;

            GameObject bar = AddPart("Arrow", PrimitiveType.Cube, parent, tip + direction * 0.9f,
                new Vector3(0.22f, 0.04f, 1.8f), _arrow);
            bar.transform.rotation = barRotation;
        }
    }

    /// <summary>Столбик-леденец с лампочкой.</summary>
    private void MakePost(float x, float s, Transform parent, int colorIndex)
    {
        var root = new GameObject("Post");
        root.transform.SetParent(parent, false);
        root.transform.position = SlopePoint(x, s);

        GameObject model = DCModels.Spawn("DC_Post", root.transform, Vector3.zero, Quaternion.identity);
        if (model != null)
        {
            SetLamp(model, _bulbMats[colorIndex % _bulbMats.Length]);
            return;
        }

        for (int k = 0; k < 4; k++)
        {
            AddPart("Stripe", PrimitiveType.Cylinder, root.transform, new Vector3(0f, 0.2f + k * 0.4f, 0f),
                new Vector3(0.15f, 0.2f, 0.15f), k % 2 == 0 ? _red : _white);
        }

        AddPart("Lamp", PrimitiveType.Sphere, root.transform, new Vector3(0f, 1.75f, 0f), Vector3.one * 0.3f,
            _bulbMats[colorIndex % _bulbMats.Length]);
    }

    /// <summary>Лампа столба в модели: отдельный меш "Lamp", ему даём цветной светящийся материал.</summary>
    private static void SetLamp(GameObject model, Material bulb)
    {
        Transform lamp = DCModels.Find(model.transform, "Lamp");
        if (lamp == null) return;
        foreach (Renderer r in lamp.GetComponentsInChildren<Renderer>(true))
        {
            var mats = new Material[r.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++) mats[i] = bulb;
            r.sharedMaterials = mats;
        }
    }

    /// <summary>Арка с гирляндой: ворота деревни.</summary>
    private void MakeGate(float s, Transform parent)
    {
        const float reach = 8.5f;
        const float height = 6.5f;
        float c = Corridor(s);

        for (int side = -1; side <= 1; side += 2)
        {
            var pole = new GameObject("GatePole");
            pole.transform.SetParent(parent, false);
            pole.transform.position = SlopePoint(c + side * reach, s);

            GameObject poleModel = DCModels.Spawn("DC_GatePole", pole.transform, Vector3.zero, Quaternion.identity);
            if (poleModel != null)
            {
                SetLamp(poleModel, _bulbMats[(side + 1) / 2 + 2]);
                continue;
            }

            for (int k = 0; k < 8; k++)
            {
                AddPart("Stripe", PrimitiveType.Cylinder, pole.transform, new Vector3(0f, 0.4f + k * 0.8f, 0f),
                    new Vector3(0.6f, 0.4f, 0.6f), k % 2 == 0 ? _red : _white);
            }

            AddPart("Lamp", PrimitiveType.Sphere, pole.transform, new Vector3(0f, height + 0.3f, 0f), Vector3.one * 0.9f,
                _bulbMats[(side + 1) / 2 + 2]);
        }

        Vector3 middle = SlopePoint(c, s);
        Quaternion flip = Quaternion.Euler(0f, 180f, 0f);
        if (DCModels.Spawn("DC_GateBeam", parent, middle + Vector3.up * height, flip) == null)
        {
            AddPart("Beam", PrimitiveType.Cube, parent, middle + Vector3.up * height, new Vector3(reach * 2f, 0.5f, 0.5f), _red);
        }

        if (DCModels.Spawn("DC_GateStar", parent, middle + Vector3.up * (height + 1.6f), flip) == null)
        {
            AddPart("Star", PrimitiveType.Sphere, parent, middle + Vector3.up * (height + 1.6f), Vector3.one * 1.4f, _gold);
        }

        // Гирлянда провисает между столбами.
        const int bulbCount = 17;
        for (int i = 0; i < bulbCount; i++)
        {
            float t = i / (float)(bulbCount - 1);
            Vector3 position = SlopePoint(c - reach + t * reach * 2f, s) + Vector3.up * (height - 0.5f - Mathf.Sin(t * Mathf.PI) * 0.8f);
            AddPart("Bulb", PrimitiveType.Sphere, parent, position, Vector3.one * 0.3f, _bulbMats[i % _bulbMats.Length]);
        }
    }

    /// <summary>Домики с горящими окнами по бокам от ворот, за бортиками.</summary>
    private void MakeVillage(float gateS, float half, Transform parent, System.Random rng)
    {
        for (int side = -1; side <= 1; side += 2)
        {
            for (int j = 0; j < 5; j++)
            {
                float x = side * (half + Rand(rng, 8f, 28f));
                float s = gateS + Rand(rng, -40f, 40f);
                MakeHouse(x, s, parent, rng);
            }
        }
    }

    private void MakeHouse(float x, float s, Transform parent, System.Random rng)
    {
        var root = new GameObject("House");
        root.transform.SetParent(parent, false);
        root.transform.position = SlopePoint(x, s);
        Transform t = root.transform;

        float w = Rand(rng, 4f, 6f);
        float d = Rand(rng, 4f, 6.5f);
        float h = Rand(rng, 2.6f, 3.8f);
        Material wallMaterial = _giftBoxMats[rng.Next(_giftBoxMats.Length)];

        // Модель дома из Блендера: дверь и окна смотрят на трассу.
        string houseModel = "DC_House" + rng.Next(3);
        if (DCModels.Exists(houseModel))
        {
            Material wall = DCModels.PaintCopy(_giftBoxMats[rng.Next(_giftBoxMats.Length)].color, 0.15f);
            Quaternion yaw = x < 0f ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            GameObject model = DCModels.Spawn(houseModel, t, Vector3.zero, yaw);
            if (model != null)
            {
                model.transform.localScale = new Vector3(w / 5f, h / 3.2f, d / 5f);
                DCModels.SetPaint(model, wall);
                return;
            }
        }

        // Стены уходят ниже уровня снега: склон наклонный, дом плоский.
        AddPart("Walls", PrimitiveType.Cube, t, new Vector3(0f, (h - 1.5f) * 0.5f, 0f), new Vector3(w, h + 1.5f, d), wallMaterial);

        // Крыша: куб, повёрнутый на 45 градусов, снаружи виден только "конёк".
        float roofSide = (w + 0.8f) / 1.414f;
        AddPart("Roof", PrimitiveType.Cube, t, new Vector3(0f, h, 0f), new Vector3(roofSide, roofSide, d + 0.8f), _snowCap,
            new Vector3(0f, 0f, 45f));

        // Окна со стороны трассы.
        float wx = -Mathf.Sign(x) * (w * 0.5f + 0.03f);
        AddPart("Window", PrimitiveType.Cube, t, new Vector3(wx, h * 0.55f, d * 0.22f), new Vector3(0.06f, 0.8f, 0.9f), _window);
        AddPart("Window", PrimitiveType.Cube, t, new Vector3(wx, h * 0.55f, -d * 0.22f), new Vector3(0.06f, 0.8f, 0.9f), _window);
    }

    // ---------------------------------------------------------------- помощники

    private static float Rand(System.Random rng, float min, float max)
    {
        return min + (float)rng.NextDouble() * (max - min);
    }

    public static Material MakeMaterial(Color color, float smoothness)
    {
        Shader shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        var material = new Material(shader) { color = color, enableInstancing = true };
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        return material;
    }

    public static Material MakeGlowMaterial(Color color)
    {
        Material material = MakeMaterial(color, 0.5f);
        if (material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * 1.8f);
        }

        return material;
    }

    private static Mesh GetMesh(PrimitiveType type)
    {
        if (!MeshCache.TryGetValue(type, out Mesh mesh) || mesh == null)
        {
            GameObject temp = GameObject.CreatePrimitive(type);
            mesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
            MeshCache[type] = mesh;
        }

        return mesh;
    }

    /// <summary>Часть модели без коллайдера: меш примитива и материал. Дёшево и хорошо склеивается инстансингом.</summary>
    public static GameObject AddPart(string name, PrimitiveType type, Transform parent, Vector3 localPosition,
        Vector3 localScale, Material material, Vector3 localEuler = default)
    {
        var part = new GameObject(name);
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localRotation = Quaternion.Euler(localEuler);
        part.transform.localScale = localScale;

        part.AddComponent<MeshFilter>().sharedMesh = GetMesh(type);
        var partRenderer = part.AddComponent<MeshRenderer>();
        partRenderer.sharedMaterial = material;
        partRenderer.shadowCastingMode = ShadowCastingMode.Off;
        partRenderer.receiveShadows = false;
        return part;
    }
}
