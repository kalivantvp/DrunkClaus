using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Упряжка: два оленя бегут перед санями (модели из Blender, Assets/DrunkClaus/Resources/Models), Дед держит поводья.
/// Руки и поводья слушаются руля (колесо G29 или клавиши A/D, стрелки): при повороте Дед тянет поводья в нужную сторону,
/// олени заворачивают в ту же сторону и сильнее бегут на высокой скорости.
/// Олени входят в физику саней: у них есть коллайдеры, поэтому ёлки и пеньки задевают упряжку так же, как сами сани
/// (удар об оленя считается столкновением). Если моделей нет, строятся простые олени из примитивов.
/// </summary>
public class SleighTeam : MonoBehaviour
{
    public DrunkSleighController controller;
    public SleighInput input;
    public GameManager game;

    [Header("Руки Деда (в осях сиденья)")]
    public Vector3 handRest = new Vector3(0.24f, 0.76f, 0.78f);
    public Vector3 shoulder = new Vector3(0.46f, 0.6f, -0.15f);
    [Tooltip("Насколько рука тянет поводья назад при повороте, м.")]
    public float pullDistance = 0.26f;

    [Header("Олени")]
    [Tooltip("Расстояние от саней до оленей, м.")]
    public float deerZ = 4.3f;
    [Tooltip("Насколько каждый олень отстоит от оси, м. Вместе с коллайдерами это ширина всей упряжки.")]
    public float deerSideOffset = 0.62f;
    [Tooltip("Размеры коллайдера одного оленя (ширина, высота, длина), м.")]
    public Vector3 deerHitbox = new Vector3(0.6f, 1.25f, 1.9f);

    private const int DeerCount = 2;
    private static readonly Vector3 ReinPoint = new Vector3(0f, -0.02f, 0.15f);
    private static readonly float[] LegPhase = { 0f, 0.5f, Mathf.PI, Mathf.PI + 0.5f };

    private class Deer
    {
        public Transform root;
        public Transform head;
        public Transform bridle;
        public Transform traceRear;
        public Transform[] hips = new Transform[4];
        public Transform[] knees = new Transform[4];
        public Quaternion[] hipRest = { Quaternion.identity, Quaternion.identity, Quaternion.identity, Quaternion.identity };
        public Quaternion[] kneeRest = { Quaternion.identity, Quaternion.identity, Quaternion.identity, Quaternion.identity };
        public Quaternion headRest = Quaternion.identity;
        public float baseX;
        public float baseZ;
        public float side;    // -1 левый, +1 правый
        public float offset;  // сдвиг фазы бега
        public float lead;    // насколько сильно уходит в поворот
    }

    private Deer[] _deer;
    private Transform _sleigh, _seat;
    private Transform _handL, _handR, _armL, _armR;
    private bool _armsAreModels;
    private bool _modelDeer;
    private LineRenderer _reinL, _reinR;
    private readonly LineRenderer[] _traces = new LineRenderer[DeerCount];
    private readonly Vector3[] _reinPoints = new Vector3[14];

    // Знаки поворотов: у моделей из файла оси другие, чем у примитивов, поэтому определяются пробным поворотом.
    private float _hipSign = 1f;
    private float _kneeSign = 1f;
    private float _nodSign = 1f;
    private float _turnSign = 1f;

    private float _pull;
    private float _phase;
    private float _deadBlend;
    private float _kick;
    private int _lastHits;
    private bool _built;

    // ---------------------------------------------------------------- материалы

    private static Material Mat(float r, float g, float b, float smoothness)
    {
        return SlopeWorld.MakeMaterial(new Color(r, g, b), smoothness);
    }

    private static Dictionary<string, Material> MakePalette(Material red, Material white, Material gold)
    {
        return new Dictionary<string, Material>
        {
            { "DC_Fur", Mat(0.36f, 0.23f, 0.13f, 0.1f) },
            { "DC_FurB", Mat(0.42f, 0.27f, 0.16f, 0.1f) },
            { "DC_FurSaddle", Mat(0.30f, 0.19f, 0.11f, 0.1f) },
            { "DC_FurDark", Mat(0.20f, 0.13f, 0.08f, 0.1f) },
            { "DC_FurLight", Mat(0.90f, 0.86f, 0.78f, 0.1f) },
            { "DC_Muzzle", Mat(0.20f, 0.14f, 0.11f, 0.3f) },
            { "DC_Antler", Mat(0.66f, 0.54f, 0.41f, 0.25f) },
            { "DC_Hoof", Mat(0.07f, 0.05f, 0.04f, 0.4f) },
            { "DC_Harness", Mat(0.95f, 0.45f, 0.08f, 0.4f) },
            { "DC_Gold", gold },
            { "DC_Eye", Mat(0.02f, 0.02f, 0.02f, 0.85f) },
            { "DC_NoseDark", Mat(0.09f, 0.06f, 0.06f, 0.5f) },
            { "DC_Red", red },
            { "DC_FurWhite", white },
            { "DC_Glove", Mat(0.07f, 0.07f, 0.08f, 0.4f) },
            { "DC_Leather", Mat(0.30f, 0.17f, 0.08f, 0.2f) },
        };
    }

    private static void ApplyPalette(GameObject go, Dictionary<string, Material> palette)
    {
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                string key = mats[i].name.Replace(" (Instance)", string.Empty);
                if (palette.TryGetValue(key, out Material replacement)) mats[i] = replacement;
                else if (key.StartsWith("DC_") && DCModels.Available) mats[i] = DCModels.Slot(DCModels.SlotOf(key));
            }

            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }

    /// <summary>
    /// Олень из модели Blender для катсцены (без бега и коллайдеров). Лицом вперёд (+Z). null, если модели нет.
    /// </summary>
    public static GameObject CreateStaticDeer(Transform parent, bool rudolph, Material red, Material white, Material gold)
    {
        GameObject prefab = Resources.Load<GameObject>("Models/DC_Reindeer");
        if (prefab == null) return null;

        var holder = new GameObject("Reindeer");
        holder.transform.SetParent(parent, false);
        GameObject model = PlaceModel(prefab, holder.transform, "Model");
        ApplyPalette(model, MakePalette(red, white, gold));

        if (rudolph)
        {
            Transform nose = FindDeep(model.transform, "Nose");
            if (nose != null)
            {
                var noseRenderer = nose.GetComponent<Renderer>();
                if (noseRenderer != null) noseRenderer.sharedMaterial = SlopeWorld.MakeGlowMaterial(new Color(1f, 0.1f, 0.1f));
                nose.localScale = Vector3.one * 1.25f;

                var light = new GameObject("RudolphLight").AddComponent<Light>();
                light.transform.SetParent(nose, false);
                light.type = LightType.Point;
                light.color = new Color(1f, 0.15f, 0.1f);
                light.intensity = 1.6f;
                light.range = 5f;
                light.shadows = LightShadows.None;
            }
        }

        return holder;
    }

    public static Transform FindPart(Transform root, string name)
    {
        return FindDeep(root, name);
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindDeep(root.GetChild(i), name);
            if (found != null) return found;
        }

        return null;
    }

    /// <summary>Ставит модель из Blender лицом вперёд (+Z). Собственный поворот модели из файла сохраняется.</summary>
    private static GameObject PlaceModel(GameObject prefab, Transform parent, string name)
    {
        GameObject model = Instantiate(prefab, parent, false);
        model.name = name;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * prefab.transform.localRotation;
        model.transform.localScale = Vector3.one;
        return model;
    }

    // ---------------------------------------------------------------- постройка

    public void Build(Transform sleighRoot, Transform seat, Material red, Material white, Material dark, Material gold, PhysicsMaterial iceMaterial)
    {
        _sleigh = sleighRoot;
        _seat = seat;

        Dictionary<string, Material> palette = MakePalette(red, white, gold);
        GameObject deerPrefab = Resources.Load<GameObject>("Models/DC_Reindeer");
        GameObject handPrefab = Resources.Load<GameObject>("Models/DC_Hand");
        GameObject sleevePrefab = Resources.Load<GameObject>("Models/DC_Sleeve");
        _modelDeer = deerPrefab != null;

        Material redNose = SlopeWorld.MakeGlowMaterial(new Color(1f, 0.1f, 0.1f));

        _deer = new Deer[DeerCount];
        for (int i = 0; i < DeerCount; i++)
        {
            float side = i == 0 ? -1f : 1f;
            var deer = new Deer
            {
                baseX = side * deerSideOffset,
                baseZ = deerZ + (i == 0 ? 0.25f : -0.1f),
                side = side,
                offset = i * 1.9f,
                lead = 0.85f + 0.15f * i
            };

            bool rudolph = i == 0;
            if (_modelDeer) BuildModelDeer(deer, deerPrefab, palette, rudolph, redNose);
            else BuildPrimitiveDeer(deer, palette, rudolph, redNose);
            _deer[i] = deer;
        }

        if (_modelDeer) CalibrateModel();
        BuildHitbox(iceMaterial);

        // Ремни упряжи и поводья.
        Material lineMaterial = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.3f, 0.17f, 0.08f) };
        for (int i = 0; i < _traces.Length; i++) _traces[i] = MakeLine("Trace" + i, lineMaterial, 0.035f, 0.035f, 2);
        _reinL = MakeLine("ReinLeft", lineMaterial, 0.03f, 0.018f, _reinPoints.Length);
        _reinR = MakeLine("ReinRight", lineMaterial, 0.03f, 0.018f, _reinPoints.Length);

        // Руки: модель из Blender (рукав и перчатка с меховой манжетой) или простые примитивы.
        if (handPrefab != null && sleevePrefab != null)
        {
            _armsAreModels = true;
            BuildModelArm(seat, sleevePrefab, handPrefab, palette, -1f, out _armL, out _handL);
            BuildModelArm(seat, sleevePrefab, handPrefab, palette, 1f, out _armR, out _handR);
        }
        else
        {
            BuildPrimitiveArm(seat, red, white, palette["DC_Leather"], -1f, out _armL, out _handL);
            BuildPrimitiveArm(seat, red, white, palette["DC_Leather"], 1f, out _armR, out _handR);
        }

        _lastHits = game != null ? game.Hits : 0;
        _built = true;
    }

    private LineRenderer MakeLine(string name, Material material, float startWidth, float endWidth, int points)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = true;
        line.positionCount = points;
        line.startWidth = startWidth;
        line.endWidth = endWidth;
        line.numCapVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }

    /// <summary>
    /// Коллайдеры оленей входят в Rigidbody саней: ёлка, стоящая перед оленем, бьёт именно оленя.
    /// Центр масс остаётся прежним, чтобы управление санями не изменилось.
    /// </summary>
    private void BuildHitbox(PhysicsMaterial iceMaterial)
    {
        var hitbox = new GameObject("TeamHitbox");
        hitbox.transform.SetParent(_sleigh, false);
        foreach (Deer deer in _deer)
        {
            var box = hitbox.AddComponent<BoxCollider>();
            box.center = new Vector3(deer.baseX, 0.15f + deerHitbox.y * 0.5f, deer.baseZ);
            box.size = deerHitbox;
            if (iceMaterial != null) box.sharedMaterial = iceMaterial;
        }

        var body = _sleigh.GetComponent<Rigidbody>();
        if (body != null) body.centerOfMass = new Vector3(0f, 0.25f, 0f);
    }

    // ---------------------------------------------------------------- олень из модели

    private void BuildModelDeer(Deer deer, GameObject prefab, Dictionary<string, Material> palette, bool rudolph, Material redNose)
    {
        var holder = new GameObject("Reindeer");
        holder.transform.SetParent(_sleigh, false);
        holder.transform.localPosition = new Vector3(deer.baseX, 0f, deer.baseZ);
        deer.root = holder.transform;

        GameObject model = PlaceModel(prefab, holder.transform, "Model");
        ApplyPalette(model, palette);

        Transform t = model.transform;
        deer.head = FindDeep(t, "Head");
        deer.bridle = FindDeep(t, "Bridle");
        deer.traceRear = FindDeep(t, "TraceRear");
        if (deer.head != null) deer.headRest = deer.head.localRotation;
        for (int i = 0; i < 4; i++)
        {
            deer.hips[i] = FindDeep(t, "Hip" + i);
            deer.knees[i] = deer.hips[i] != null && deer.hips[i].childCount > 0 ? deer.hips[i].GetChild(0) : null;
            if (deer.hips[i] != null) deer.hipRest[i] = deer.hips[i].localRotation;
            if (deer.knees[i] != null) deer.kneeRest[i] = deer.knees[i].localRotation;
        }

        Transform antlers = FindDeep(t, "Antlers");
        if (antlers != null) antlers.localScale = Vector3.one * 0.9f;

        if (!rudolph) return;
        Transform nose = FindDeep(t, "Nose");
        if (nose == null) return;

        var noseRenderer = nose.GetComponent<Renderer>();
        if (noseRenderer != null) noseRenderer.sharedMaterial = redNose;
        nose.localScale = Vector3.one * 1.25f;

        var light = new GameObject("RudolphLight").AddComponent<Light>();
        light.transform.SetParent(nose, false);
        light.type = LightType.Point;
        light.color = new Color(1f, 0.15f, 0.1f);
        light.intensity = 1.6f;
        light.range = 5f;
        light.shadows = LightShadows.None;
    }

    /// <summary>
    /// Оси в файле Blender повёрнуты и зеркальны. Пробно поворачиваем бедро, колено и голову на 20 градусов
    /// и смотрим, куда сдвинулась нога или нос: так находим знаки, чтобы нога шла вперёд, колено сгибалось назад,
    /// нос опускался при положительном наклоне и голова поворачивалась вправо при положительном повороте.
    /// </summary>
    private void CalibrateModel()
    {
        Deer d = _deer[0];
        if (d.hips[0] == null || d.knees[0] == null || d.head == null || d.bridle == null) return;

        Vector3 forward = d.root.forward;
        var kneeRenderer = d.knees[0].GetComponent<Renderer>();

        Vector3 before = d.knees[0].position;
        d.hips[0].localRotation = d.hipRest[0] * Quaternion.Euler(20f, 0f, 0f);
        _hipSign = Mathf.Sign(Vector3.Dot(d.knees[0].position - before, forward));
        d.hips[0].localRotation = d.hipRest[0];

        if (kneeRenderer != null)
        {
            Vector3 footBefore = kneeRenderer.bounds.center;
            d.knees[0].localRotation = d.kneeRest[0] * Quaternion.Euler(20f, 0f, 0f);
            _kneeSign = -Mathf.Sign(Vector3.Dot(kneeRenderer.bounds.center - footBefore, forward));
            d.knees[0].localRotation = d.kneeRest[0];
        }

        Vector3 noseBefore = d.bridle.position;
        d.head.localRotation = d.headRest * Quaternion.Euler(20f, 0f, 0f);
        _nodSign = Mathf.Sign(-Vector3.Dot(d.bridle.position - noseBefore, Vector3.up));
        d.head.localRotation = d.headRest * Quaternion.Euler(0f, 0f, 20f);
        _turnSign = Mathf.Sign(Vector3.Dot(d.bridle.position - noseBefore, d.root.right));
        d.head.localRotation = d.headRest;

        if (_hipSign == 0f) _hipSign = 1f;
        if (_kneeSign == 0f) _kneeSign = 1f;
        if (_nodSign == 0f) _nodSign = 1f;
        if (_turnSign == 0f) _turnSign = 1f;
    }

    // ---------------------------------------------------------------- руки из модели

    private void BuildModelArm(Transform seat, GameObject sleevePrefab, GameObject handPrefab,
        Dictionary<string, Material> palette, float side, out Transform arm, out Transform hand)
    {
        var armGo = new GameObject(side < 0 ? "ArmLeft" : "ArmRight");
        armGo.transform.SetParent(seat, false);
        ApplyPalette(PlaceModel(sleevePrefab, armGo.transform, "Sleeve"), palette);
        arm = armGo.transform;

        var handGo = new GameObject(side < 0 ? "HandLeft" : "HandRight");
        handGo.transform.SetParent(seat, false);
        ApplyPalette(PlaceModel(handPrefab, handGo.transform, "Glove"), palette);
        // Модель руки одна, вторую получаем зеркалом.
        handGo.transform.localScale = new Vector3(side < 0 ? -1f : 1f, 1f, 1f);
        hand = handGo.transform;
    }

    // ---------------------------------------------------------------- запасные примитивы

    private void BuildPrimitiveArm(Transform seat, Material sleeve, Material mitten, Material leather, float side, out Transform arm, out Transform hand)
    {
        var armGo = SlopeWorld.AddPart(side < 0 ? "ArmLeft" : "ArmRight", PrimitiveType.Capsule, seat, Vector3.zero, new Vector3(0.09f, 0.3f, 0.09f), sleeve);
        arm = armGo.transform;

        var handGo = new GameObject(side < 0 ? "HandLeft" : "HandRight");
        handGo.transform.SetParent(seat, false);
        hand = handGo.transform;
        SlopeWorld.AddPart("Mitten", PrimitiveType.Sphere, hand, Vector3.zero, new Vector3(0.11f, 0.1f, 0.13f), mitten);
        SlopeWorld.AddPart("Cuff", PrimitiveType.Cylinder, hand, new Vector3(0f, 0f, -0.08f), new Vector3(0.12f, 0.025f, 0.12f), mitten, new Vector3(90f, 0f, 0f));
        SlopeWorld.AddPart("ReinGrip", PrimitiveType.Cylinder, hand, new Vector3(0f, 0.01f, 0.1f), new Vector3(0.04f, 0.07f, 0.04f), leather, new Vector3(90f, 0f, 0f));
    }

    private void BuildPrimitiveDeer(Deer deer, Dictionary<string, Material> palette, bool rudolph, Material redNose)
    {
        Material fur = palette["DC_Fur"];
        Material chest = palette["DC_FurLight"];
        Material antler = palette["DC_Antler"];
        Material hoof = palette["DC_Hoof"];
        Material harness = palette["DC_Harness"];

        var rootGo = new GameObject("Reindeer");
        rootGo.transform.SetParent(_sleigh, false);
        rootGo.transform.localPosition = new Vector3(deer.baseX, 0f, deer.baseZ);
        deer.root = rootGo.transform;
        Transform r = deer.root;

        SlopeWorld.AddPart("Body", PrimitiveType.Sphere, r, new Vector3(0f, 0.82f, 0f), new Vector3(0.52f, 0.5f, 1.05f), fur);
        SlopeWorld.AddPart("Chest", PrimitiveType.Sphere, r, new Vector3(0f, 0.8f, 0.4f), new Vector3(0.42f, 0.44f, 0.42f), chest);
        SlopeWorld.AddPart("Neck", PrimitiveType.Capsule, r, new Vector3(0f, 1.1f, 0.58f), new Vector3(0.2f, 0.28f, 0.2f), fur, new Vector3(40f, 0f, 0f));
        SlopeWorld.AddPart("Harness", PrimitiveType.Cube, r, new Vector3(0f, 0.86f, 0.28f), new Vector3(0.56f, 0.06f, 0.16f), harness);

        var headGo = new GameObject("Head");
        headGo.transform.SetParent(r, false);
        headGo.transform.localPosition = new Vector3(0f, 1.3f, 0.78f);
        deer.head = headGo.transform;
        Transform h = deer.head;
        SlopeWorld.AddPart("Skull", PrimitiveType.Sphere, h, new Vector3(0f, 0.03f, 0.1f), new Vector3(0.26f, 0.25f, 0.38f), fur);
        SlopeWorld.AddPart("Snout", PrimitiveType.Sphere, h, new Vector3(0f, -0.03f, 0.3f), new Vector3(0.16f, 0.14f, 0.2f), chest);
        SlopeWorld.AddPart("Nose", PrimitiveType.Sphere, h, new Vector3(0f, -0.01f, 0.4f), Vector3.one * (rudolph ? 0.1f : 0.07f), rudolph ? redNose : hoof);
        for (int s = -1; s <= 1; s += 2)
        {
            SlopeWorld.AddPart("Antler", PrimitiveType.Cylinder, h, new Vector3(0.11f * s, 0.34f, -0.02f), new Vector3(0.028f, 0.2f, 0.028f), antler, new Vector3(-12f, 0f, -22f * s));
        }

        var bridle = new GameObject("Bridle").transform;
        bridle.SetParent(h, false);
        bridle.localPosition = new Vector3(0f, 0f, 0.3f);
        deer.bridle = bridle;

        var rear = new GameObject("TraceRear").transform;
        rear.SetParent(r, false);
        rear.localPosition = new Vector3(0f, 0.76f, -0.45f);
        deer.traceRear = rear;

        float[] legX = { -0.17f, 0.17f, -0.17f, 0.17f };
        float[] legZ = { 0.38f, 0.38f, -0.38f, -0.38f };
        for (int i = 0; i < 4; i++)
        {
            var hip = new GameObject("Hip" + i).transform;
            hip.SetParent(r, false);
            hip.localPosition = new Vector3(legX[i], 0.72f, legZ[i]);
            deer.hips[i] = hip;
            SlopeWorld.AddPart("Upper", PrimitiveType.Cylinder, hip, new Vector3(0f, -0.18f, 0f), new Vector3(0.1f, 0.18f, 0.1f), fur);

            var knee = new GameObject("Knee").transform;
            knee.SetParent(hip, false);
            knee.localPosition = new Vector3(0f, -0.36f, 0f);
            deer.knees[i] = knee;
            SlopeWorld.AddPart("Lower", PrimitiveType.Cylinder, knee, new Vector3(0f, -0.17f, 0f), new Vector3(0.07f, 0.17f, 0.07f), fur);
            SlopeWorld.AddPart("Hoof", PrimitiveType.Sphere, knee, new Vector3(0f, -0.35f, 0.01f), new Vector3(0.09f, 0.06f, 0.12f), hoof);
        }
    }

    // ---------------------------------------------------------------- анимация

    private void LateUpdate()
    {
        if (!_built || controller == null) return;

        float dt = Time.deltaTime;
        bool dead = game != null && game.Dead;
        bool frozen = controller.Frozen;

        // Сколько руля даёт игрок: плавно, но заметно быстрее самих саней (олени и руки реагируют первыми).
        float target = !dead && !frozen && controller.controlEnabled && input != null ? Mathf.Clamp(input.Steering, -1f, 1f) : 0f;
        _pull = Mathf.MoveTowards(_pull, target, dt * 6f);
        _deadBlend = Mathf.MoveTowards(_deadBlend, dead ? 1f : 0f, dt * 1.5f);

        // Удар: олени вскидываются.
        if (game != null)
        {
            if (game.Hits != _lastHits) _kick = 1f;
            _lastHits = game.Hits;
        }

        _kick = Mathf.MoveTowards(_kick, 0f, dt * 2.2f);

        float speed = frozen ? 0f : controller.Speed;
        float moving = Mathf.Clamp01(speed / 2.5f);
        _phase += dt * Mathf.Clamp(speed * 0.85f, 0f, 22f);

        AnimateDeer(moving);
        AnimateHands();
        UpdateLines();
    }

    private void AnimateDeer(float moving)
    {
        float time = Time.time;
        float breathe = 1f - moving;

        for (int i = 0; i < _deer.Length; i++)
        {
            Deer d = _deer[i];
            float p = _phase + d.offset;

            // Строй изгибается в сторону поворота.
            d.root.localPosition = new Vector3(
                d.baseX + _pull * 0.4f * d.lead,
                Mathf.Abs(Mathf.Sin(p)) * 0.07f * moving + _kick * 0.12f,
                d.baseZ);
            d.root.localRotation = Quaternion.Euler(Mathf.Sin(p) * 4f * moving - _kick * 10f, _pull * 14f * d.lead, 0f);

            // Голова: кивает на бегу, тянется в поворот и вскидывается при ударе.
            if (d.head != null)
            {
                float nod = Mathf.Sin(time * 1.4f + d.offset) * 5f * breathe + Mathf.Sin(p * 2f) * 6f * moving - _kick * 18f;
                float turn = _pull * 22f;
                d.head.localRotation = _modelDeer
                    ? d.headRest * Quaternion.Euler(nod * _nodSign, 0f, turn * _turnSign)
                    : Quaternion.Euler(nod, turn, 0f);
            }

            // Ноги: передняя пара и задняя пара бегут со сдвигом, колено сгибается в фазе переноса.
            for (int leg = 0; leg < 4; leg++)
            {
                if (d.hips[leg] == null || d.knees[leg] == null) continue;

                float lp = p + LegPhase[leg];
                d.hips[leg].localRotation = d.hipRest[leg] * Quaternion.Euler(Mathf.Sin(lp) * 34f * moving * _hipSign, 0f, 0f);
                d.knees[leg].localRotation = d.kneeRest[leg] * Quaternion.Euler(Mathf.Max(0f, Mathf.Sin(lp + 1.3f)) * 55f * moving * _kneeSign, 0f, 0f);
            }
        }
    }

    private void AnimateHands()
    {
        float time = Time.time;
        float drunk = controller.drunkLevel;
        float warmth = game != null ? game.Warmth : 1f;
        float shiver = Mathf.Clamp01((0.35f - warmth) / 0.35f);

        for (int side = -1; side <= 1; side += 2)
        {
            Transform hand = side < 0 ? _handL : _handR;
            Transform arm = side < 0 ? _armL : _armR;

            // Поворот вправо: правая рука тянет поводья на себя, левая отпускает. Влево: наоборот.
            float amount = _pull * side;
            float pulled = Mathf.Max(0f, amount);
            float slack = Mathf.Max(0f, -amount);

            Vector3 position = new Vector3(handRest.x * side, handRest.y, handRest.z);
            position += new Vector3(-side * 0.06f * pulled + side * 0.03f * slack, 0.04f * pulled - 0.02f * slack, -pullDistance * pulled + 0.12f * slack);

            // Пьяного Деда трясёт, замёрзшего колотит.
            float seed = side * 7.3f;
            position += new Vector3(
                (Mathf.PerlinNoise(time * 2.2f + seed, 1.7f) - 0.5f) * 0.06f * drunk,
                (Mathf.PerlinNoise(time * 2.0f + seed, 9.1f) - 0.5f) * 0.06f * drunk,
                0f);
            position += new Vector3(Mathf.Sin(time * 43f + seed) * 0.012f * shiver, Mathf.Sin(time * 37f + seed) * 0.012f * shiver, 0f);
            position += Vector3.down * 0.16f * _deadBlend;

            hand.localPosition = position;
            hand.localRotation = Quaternion.Euler(-12f * pulled, -side * 10f * pulled, side * 8f * amount);

            // Рукав тянется от плеча до перчатки.
            Vector3 shoulderPos = new Vector3(shoulder.x * side, shoulder.y, shoulder.z);
            Vector3 delta = position - shoulderPos;
            float length = delta.magnitude;
            Vector3 direction = delta / Mathf.Max(0.001f, length);
            if (_armsAreModels)
            {
                arm.localPosition = shoulderPos;
                arm.localRotation = Quaternion.LookRotation(direction, Vector3.up);
                arm.localScale = new Vector3(1f, 1f, length);
            }
            else
            {
                arm.localPosition = shoulderPos + delta * 0.5f;
                arm.localRotation = Quaternion.FromToRotation(Vector3.up, direction);
                arm.localScale = new Vector3(0.09f, length * 0.5f, 0.09f);
            }
        }
    }

    private void UpdateLines()
    {
        // Ремни упряжи: от саней к заду каждого оленя.
        for (int i = 0; i < _deer.Length; i++)
        {
            Deer d = _deer[i];
            Vector3 sleighPoint = _sleigh.TransformPoint(new Vector3(0.3f * d.side, 0.35f, 1.2f));
            Vector3 deerPoint = d.traceRear != null ? d.traceRear.position : d.root.TransformPoint(new Vector3(0f, 0.9f, -0.5f));
            _traces[i].SetPosition(0, sleighPoint);
            _traces[i].SetPosition(1, deerPoint);
        }

        // Поводья: от руки к уздечке оленя на своей стороне. Туго там, куда тянет рука, и провисают с другой стороны.
        DrawRein(_reinL, _handL, _deer[0], Mathf.Clamp01((1f - _pull) * 0.5f));
        DrawRein(_reinR, _handR, _deer[1], Mathf.Clamp01((1f + _pull) * 0.5f));
    }

    private void DrawRein(LineRenderer line, Transform hand, Deer deer, float tension)
    {
        Vector3 start = hand.TransformPoint(_armsAreModels ? ReinPoint : new Vector3(0f, 0.01f, 0.16f));
        Vector3 end = deer.bridle != null ? deer.bridle.position : deer.root.position + Vector3.up;
        float distance = Vector3.Distance(start, end);
        float sag = Mathf.Lerp(0.5f, 0.06f, tension) * Mathf.Clamp(distance / 5f, 0.4f, 1.4f);

        int count = _reinPoints.Length;
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)(count - 1);
            Vector3 point = Vector3.Lerp(start, end, t);
            point += Vector3.down * (Mathf.Sin(t * Mathf.PI) * sag);
            _reinPoints[i] = point;
        }

        line.SetPositions(_reinPoints);
    }
}
