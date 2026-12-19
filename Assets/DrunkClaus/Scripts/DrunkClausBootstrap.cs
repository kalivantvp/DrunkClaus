using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Собирает игру при нажатии Play: свет, туман, снегопад, бесконечный склон, сани Санта-Клауса,
/// камеру и правила. Открывать для этого ничего не нужно: достаточно нажать Play в любой сцене.
/// Если в сцене уже есть GameManager, автосборка не запускается.
/// </summary>
public static class DrunkClausBootstrap
{
    private static readonly Color DuskColor = new Color(0.07f, 0.09f, 0.20f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        if (Object.FindFirstObjectByType<GameManager>() != null) return;
        Build();
    }

    private static void Build()
    {
        // Игра не должна замирать, когда окно Unity не в фокусе (платформа и жилет продолжают работать).
        Application.runInBackground = true;

        // Убираем камеру и свет из пустой сцены по умолчанию.
        foreach (Light oldLight in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) oldLight.gameObject.SetActive(false);
        foreach (Camera oldCamera in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) oldCamera.gameObject.SetActive(false);

        // Ночь, туман и лунный свет.
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.36f, 0.41f, 0.60f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogDensity = 0.0055f;
        RenderSettings.fogColor = DuskColor;

        var moonGo = new GameObject("Moon");
        var moon = moonGo.AddComponent<Light>();
        moon.type = LightType.Directional;
        moon.color = new Color(0.72f, 0.80f, 1f);
        moon.intensity = 1.0f;
        moon.shadows = LightShadows.None;
        moonGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);

        // Склон (земля и бортики создаются в Awake).
        var worldGo = new GameObject("SlopeWorld");
        var world = worldGo.AddComponent<SlopeWorld>();

        // Материалы саней и Санты.
        Material red = SlopeWorld.MakeMaterial(new Color(0.78f, 0.08f, 0.08f), 0.35f);
        // Сани красятся отдельным материалом: окраска выбирается в меню и не должна менять пальто Деда.
        Material paint = DCModels.Exists("DC_Sleigh") && DCModels.Available
            ? DCModels.PaintCopy(new Color(0.78f, 0.08f, 0.08f), 0.35f)
            : SlopeWorld.MakeMaterial(new Color(0.78f, 0.08f, 0.08f), 0.35f);
        PlayerProgress.SleighPaint = paint;
        PlayerProgress.ApplySkin();
        Material white = SlopeWorld.MakeMaterial(new Color(0.96f, 0.96f, 0.98f), 0.2f);
        Material skin = SlopeWorld.MakeMaterial(new Color(1f, 0.78f, 0.65f), 0.2f);
        Material dark = SlopeWorld.MakeMaterial(new Color(0.10f, 0.10f, 0.12f), 0.4f);
        Material gold = SlopeWorld.MakeMaterial(new Color(0.95f, 0.75f, 0.15f), 0.6f);
        Material[] bulbs =
        {
            SlopeWorld.MakeGlowMaterial(new Color(1f, 0.15f, 0.15f)),
            SlopeWorld.MakeGlowMaterial(new Color(0.2f, 1f, 0.3f)),
            SlopeWorld.MakeGlowMaterial(new Color(1f, 0.85f, 0.2f)),
            SlopeWorld.MakeGlowMaterial(new Color(0.3f, 0.5f, 1f))
        };

        // Сани.
        var sleighGo = new GameObject("Sleigh");
        var body = sleighGo.AddComponent<Rigidbody>();
        body.mass = 80f;
        body.linearDamping = 0f;
        body.angularDamping = 0.05f;

        var box = sleighGo.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.25f, 0f);
        box.size = new Vector3(1.1f, 0.5f, 2.4f);
        box.sharedMaterial = world.IceMaterial;

        Vector3 startPos = world.SlopePoint(0f, 25f) + world.Up * 0.5f;
        sleighGo.transform.SetPositionAndRotation(startPos, world.Rotation);

        var seat = new GameObject("Seat").transform;
        seat.SetParent(sleighGo.transform, false);

        BuildSleighModel(seat, paint, dark, gold, bulbs);
        GameObject santa = BuildSanta(seat, red, white, skin, dark, gold);

        // Тёплый фонарь на санях.
        var lanternGo = new GameObject("Lantern");
        lanternGo.transform.SetParent(seat, false);
        lanternGo.transform.localPosition = new Vector3(0f, 2.0f, 1.0f);
        var lantern = lanternGo.AddComponent<Light>();
        lantern.type = LightType.Point;
        lantern.color = new Color(1f, 0.75f, 0.4f);
        lantern.intensity = 1.4f;
        lantern.range = 14f;
        lantern.shadows = LightShadows.None;

        // Камера.
        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(seat, false);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = DuskColor;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 700f;
        cam.fieldOfView = 75f;
        camGo.AddComponent<AudioListener>();
        var headTracker = camGo.AddComponent<HeadTracker>();

        // Снегопад следует за санями.
        BuildSnowfall(sleighGo.transform);

        // Горы, луна и звёзды на горизонте: по ним видно, что склон идёт вниз.
        var backdrop = new GameObject("Backdrop").AddComponent<Backdrop>();
        backdrop.target = sleighGo.transform;

        // Управление и пьяная физика.
        var input = sleighGo.AddComponent<SleighInput>();
        var controller = sleighGo.AddComponent<DrunkSleighController>();
        controller.input = input;
        controller.seat = seat;

        // Камера: первое/третье лицо.
        var rigGo = new GameObject("CameraRig");
        var rig = rigGo.AddComponent<CameraRig>();
        rig.cameraTransform = camGo.transform;
        rig.seat = seat;
        rig.sleighRoot = sleighGo.transform;
        rig.santa = santa;
        rig.headTracker = headTracker;
        rig.input = input;

        // Склон начинает создавать куски впереди саней.
        world.target = sleighGo.transform;

        // Телеметрия платформы. Включаем после настройки ссылок.
        var telemetryGo = new GameObject("PlatformTelemetry");
        telemetryGo.SetActive(false);
        var telemetry = telemetryGo.AddComponent<SleighTelemetry>();
        telemetry.sleigh = controller;
        telemetry.seat = seat;
        telemetry.slopeAngleDeg = SlopeWorld.SlopeAngle;
        telemetryGo.SetActive(true);

        // Правила игры.
        var gmGo = new GameObject("GameManager");
        var gm = gmGo.AddComponent<GameManager>();
        gm.sleigh = controller;
        gm.input = input;
        gm.world = world;

        // Упряжь: олени бегут перед санями, руки Деда держат поводья и слушаются руля.
        var team = new GameObject("SleighTeam").AddComponent<SleighTeam>();
        team.controller = controller;
        team.input = input;
        team.game = gm;
        team.Build(sleighGo.transform, seat, red, white, dark, gold, world.IceMaterial);

        // Надписи в 3D (видно в шлеме), жилет bHaptics и звук.
        var hud = new GameObject("WorldHud").AddComponent<WorldHud>();
        hud.game = gm;
        hud.sleigh = controller;
        new GameObject("VestHaptics").AddComponent<VestHaptics>();
        var gameAudio = new GameObject("GameAudio").AddComponent<GameAudio>();
        gameAudio.sleigh = controller;

        // Меню: главный экран, пауза, настройки, экран "Дед замёрз".
        var menu = new GameObject("GameMenu").AddComponent<GameMenu>();
        menu.game = gm;
        menu.input = input;
        menu.sleigh = controller;
        menu.hud = hud;
        menu.headTracker = headTracker;

        // Катсцена на заданное число очков (GameManager.CutsceneScore).
        var cutscene = new GameObject("Cutscene").AddComponent<Cutscene>();
        cutscene.game = gm;
        cutscene.input = input;
        cutscene.sleigh = controller;
        cutscene.headTracker = headTracker;
        cutscene.menu = menu;
        cutscene.cam = cam;
    }

    private static void BuildSleighModel(Transform seat, Material red, Material dark, Material gold, Material[] bulbs)
    {
        // Сани из Blender (резной корпус, золото, полозья, мешок, гирлянда). Цвет корпуса берётся из окраски в меню.
        GameObject sleighModel = DCModels.Spawn("DC_Sleigh", seat, Vector3.zero, Quaternion.Euler(0f, 180f, 0f));
        if (sleighModel != null)
        {
            DCModels.SetPaint(sleighModel, red);
            return;
        }

        SlopeWorld.AddPart("Base", PrimitiveType.Cube, seat, new Vector3(0f, 0.12f, 0f), new Vector3(1.0f, 0.10f, 2.3f), red);
        SlopeWorld.AddPart("Trim", PrimitiveType.Cube, seat, new Vector3(0f, 0.20f, 0f), new Vector3(1.06f, 0.04f, 2.36f), gold);
        SlopeWorld.AddPart("RunnerLeft", PrimitiveType.Cube, seat, new Vector3(-0.45f, 0.02f, 0f), new Vector3(0.08f, 0.08f, 2.5f), dark);
        SlopeWorld.AddPart("RunnerRight", PrimitiveType.Cube, seat, new Vector3(0.45f, 0.02f, 0f), new Vector3(0.08f, 0.08f, 2.5f), dark);
        SlopeWorld.AddPart("RunnerTipLeft", PrimitiveType.Cube, seat, new Vector3(-0.45f, 0.20f, 1.38f), new Vector3(0.08f, 0.08f, 0.5f), dark, new Vector3(-35f, 0f, 0f));
        SlopeWorld.AddPart("RunnerTipRight", PrimitiveType.Cube, seat, new Vector3(0.45f, 0.20f, 1.38f), new Vector3(0.08f, 0.08f, 0.5f), dark, new Vector3(-35f, 0f, 0f));
        SlopeWorld.AddPart("Backrest", PrimitiveType.Cube, seat, new Vector3(0f, 0.55f, -1.0f), new Vector3(1.0f, 0.90f, 0.12f), red);
        // Борта и капот сделаны повыше: их видно из первого лица, и по ним видна покраска саней.
        SlopeWorld.AddPart("SideLeft", PrimitiveType.Cube, seat, new Vector3(-0.5f, 0.46f, 0.05f), new Vector3(0.09f, 0.64f, 2.1f), red);
        SlopeWorld.AddPart("SideRight", PrimitiveType.Cube, seat, new Vector3(0.5f, 0.46f, 0.05f), new Vector3(0.09f, 0.64f, 2.1f), red);
        SlopeWorld.AddPart("RailLeft", PrimitiveType.Cube, seat, new Vector3(-0.5f, 0.79f, 0.05f), new Vector3(0.1f, 0.03f, 2.12f), gold);
        SlopeWorld.AddPart("RailRight", PrimitiveType.Cube, seat, new Vector3(0.5f, 0.79f, 0.05f), new Vector3(0.1f, 0.03f, 2.12f), gold);
        SlopeWorld.AddPart("FrontBoard", PrimitiveType.Cube, seat, new Vector3(0f, 0.52f, 1.0f), new Vector3(1.09f, 0.55f, 0.09f), red, new Vector3(-22f, 0f, 0f));
        SlopeWorld.AddPart("FrontRail", PrimitiveType.Cube, seat, new Vector3(0f, 0.79f, 0.93f), new Vector3(1.14f, 0.05f, 0.1f), gold, new Vector3(-22f, 0f, 0f));
        SlopeWorld.AddPart("CurlLeft", PrimitiveType.Sphere, seat, new Vector3(-0.5f, 0.82f, 1.08f), Vector3.one * 0.16f, gold);
        SlopeWorld.AddPart("CurlRight", PrimitiveType.Sphere, seat, new Vector3(0.5f, 0.82f, 1.08f), Vector3.one * 0.16f, gold);

        // Мешок с подарками сзади.
        SlopeWorld.AddPart("SackOfGifts", PrimitiveType.Sphere, seat, new Vector3(0f, 0.65f, -0.75f), new Vector3(0.85f, 0.8f, 0.85f), gold);

        // Гирлянда по бортам.
        for (int i = 0; i < 6; i++)
        {
            float z = -0.9f + i * 0.35f;
            Material m = bulbs[i % bulbs.Length];
            SlopeWorld.AddPart("BulbLeft", PrimitiveType.Sphere, seat, new Vector3(-0.56f, 0.62f, z), Vector3.one * 0.1f, m);
            SlopeWorld.AddPart("BulbRight", PrimitiveType.Sphere, seat, new Vector3(0.56f, 0.62f, z), Vector3.one * 0.1f, bulbs[(i + 2) % bulbs.Length]);
        }
    }

    private static GameObject BuildSanta(Transform seat, Material red, Material white, Material skin, Material dark, Material gold)
    {
        var santa = new GameObject("Santa");
        santa.transform.SetParent(seat, false);
        Transform t = santa.transform;

        SlopeWorld.AddPart("Body", PrimitiveType.Capsule, t, new Vector3(0f, 0.62f, -0.15f), new Vector3(0.62f, 0.42f, 0.62f), red);
        SlopeWorld.AddPart("Belt", PrimitiveType.Cylinder, t, new Vector3(0f, 0.55f, -0.15f), new Vector3(0.64f, 0.04f, 0.64f), dark);
        SlopeWorld.AddPart("Buckle", PrimitiveType.Cube, t, new Vector3(0f, 0.55f, 0.17f), new Vector3(0.14f, 0.12f, 0.04f), gold);
        SlopeWorld.AddPart("Head", PrimitiveType.Sphere, t, new Vector3(0f, 1.08f, -0.15f), Vector3.one * 0.4f, skin);
        SlopeWorld.AddPart("Beard", PrimitiveType.Sphere, t, new Vector3(0f, 0.95f, -0.04f), new Vector3(0.42f, 0.42f, 0.3f), white);
        SlopeWorld.AddPart("HatTrim", PrimitiveType.Cylinder, t, new Vector3(0f, 1.24f, -0.15f), new Vector3(0.44f, 0.05f, 0.44f), white);
        SlopeWorld.AddPart("Hat", PrimitiveType.Sphere, t, new Vector3(0f, 1.38f, -0.2f), new Vector3(0.4f, 0.5f, 0.4f), red, new Vector3(-20f, 0f, 0f));
        SlopeWorld.AddPart("Pompom", PrimitiveType.Sphere, t, new Vector3(0f, 1.52f, -0.38f), Vector3.one * 0.14f, white);
        return santa;
    }

    public static void BuildSnowfall(Transform follow)
    {
        var go = new GameObject("Snowfall");
        go.transform.SetParent(follow, false);
        go.transform.localPosition = new Vector3(0f, 9f, 14f);

        var ps = go.AddComponent<ParticleSystem>();
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = new Material(Shader.Find("Sprites/Default"));

        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = 6f;
        main.startSpeed = 0f;
        main.startSize = 0.09f;
        main.startColor = Color.white;
        main.maxParticles = 2500;
        main.prewarm = false;

        var emission = ps.emission;
        emission.rateOverTime = 380f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(50f, 1f, 50f);

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(0f);
        velocity.y = new ParticleSystem.MinMaxCurve(-1.8f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f);

        ps.Play();
    }
}
