using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Катсцена "Доставка пошла не по плану": Дед доехал до Вистерия Лейн, но по пути «согрелся» глинтвейном.
/// Запускается из GameManager при достижении GameManager.CutsceneScore очков (300000).
/// Сцена строится кодом далеко над склоном (олени взяты из модели Blender), камера уезжает туда на время ролика.
/// Кадры: 1) приезд, 2) подарок ёлке, 3) дымоход, 4) олени, 5) утро в сугробе, 6) «продолжение следует».
/// Для VR камера двигается очень медленно, смена кадров идёт через затемнение. Пропуск: Enter, пробел или крестик на руле.
/// </summary>
public class Cutscene : MonoBehaviour
{
    public static Cutscene Instance { get; private set; }
    public static bool Playing { get { return Instance != null && Instance._playing; } }

    public GameManager game;
    public SleighInput input;
    public DrunkSleighController sleigh;
    public HeadTracker headTracker;
    public GameMenu menu;
    public Camera cam;

    [Tooltip("true: после ролика игра начинается заново с главного меню. false: Дед едет дальше.")]
    public bool returnToMenuAfter = true;

    private static readonly Vector3 EyeLocal = new Vector3(0f, 1.05f, 0.15f);
    private const float CapSize = 0.105f;

    // ---------------------------------------------------------------- состояние

    private bool _playing;
    private float _time;
    private float _lastTime;
    private int _shot = -1;
    private Transform _stage, _dolly;
    private Transform _fade;
    private Material _fadeMaterial;
    private Transform _capRoot, _capPlate, _cardRoot;
    private TextMesh _capLabel, _cardLabel, _hint;
    private string _capText = "\u0001";

    private Transform _prevParent;
    private Vector3 _prevLocalPos;
    private Quaternion _prevLocalRot;
    private bool _prevHeadEnabled;
    private Color _prevAmbient, _prevFog, _prevBackground;
    private float _prevFogDensity;
    private Light _moon;
    private Color _prevMoonColor;
    private float _prevMoonIntensity;
    private Quaternion _prevMoonRotation;

    private readonly Dictionary<string, Material> _mats = new Dictionary<string, Material>();
    private readonly List<Floater> _floaters = new List<Floater>();
    private float _nextFloat;
    private float _phase;

    // Актёры.
    private Transform _sleighRoot;
    private SantaRig _santa;
    private DeerRig[] _deer = new DeerRig[2];
    private Transform _fir, _firBody, _house2, _sun;
    private GameObject _gift;
    private bool _giftBurst;

    private class Floater
    {
        public TextMesh mesh;
        public float start;
        public float life;
        public Vector3 velocity;
        public Color color;
    }

    private class SantaRig
    {
        public Transform holder, root, torso, head, hat, armL, armR, legL, legR, mug;
    }

    private class DeerRig
    {
        public Transform holder, head, bridle;
        public Transform[] hips = new Transform[4];
        public Quaternion[] hipRest = { Quaternion.identity, Quaternion.identity, Quaternion.identity, Quaternion.identity };
        public Quaternion headRest = Quaternion.identity;
        public float nodSign = 1f;
        public float turnSign = 1f;
    }

    private struct Shot
    {
        public float duration;
        public Vector3 eye0, look0, eye1, look1;
        public string caption;
        public float captionFrom, captionTo;
    }

    private Shot[] _shots;

    // ---------------------------------------------------------------- жизненный цикл

    private void Awake()
    {
        Instance = this;
    }

    private void OnEnable()
    {
        GameManager.CutsceneRequested += Play;
    }

    private void OnDisable()
    {
        GameManager.CutsceneRequested -= Play;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void Play()
    {
        if (_playing || cam == null || game == null) return;

        _shots = MakeShots();
        BuildStage();
        BuildOverlay();

        // Игра замирает, пока идёт ролик; сбрасываем телеметрию и вибрацию жилета.
        game.Frozen = true;
        sleigh.SetFrozen(true);
        if (SleighTelemetry.Instance != null) SleighTelemetry.Instance.ResetTelemetry();
        if (VestHaptics.Instance != null) VestHaptics.Instance.StopAll();

        // Камера переезжает на сцену.
        Transform camTransform = cam.transform;
        _prevParent = camTransform.parent;
        _prevLocalPos = camTransform.localPosition;
        _prevLocalRot = camTransform.localRotation;
        camTransform.SetParent(_dolly, false);
        camTransform.localPosition = EyeLocal;
        camTransform.localRotation = Quaternion.identity;
        if (headTracker != null)
        {
            _prevHeadEnabled = headTracker.enabled;
            headTracker.enabled = true;
            headTracker.Recenter();
        }

        // Ночь, как в игре. Утром цвета плавно меняются, после ролика всё возвращается.
        _prevAmbient = RenderSettings.ambientLight;
        _prevFog = RenderSettings.fogColor;
        _prevFogDensity = RenderSettings.fogDensity;
        _prevBackground = cam.backgroundColor;
        GameObject moonGo = GameObject.Find("Moon");
        _moon = moonGo != null ? moonGo.GetComponent<Light>() : null;
        if (_moon != null)
        {
            _prevMoonColor = _moon.color;
            _prevMoonIntensity = _moon.intensity;
            _prevMoonRotation = _moon.transform.rotation;
        }

        _time = 0f;
        _lastTime = 0f;
        _shot = -1;
        _phase = 0f;
        _playing = true;
        _capText = "\u0001";
        EnterShot(0);
    }

    private void Finish()
    {
        if (!_playing) return;
        _playing = false;

        // Камера и свет возвращаются на место.
        Transform camTransform = cam.transform;
        camTransform.SetParent(_prevParent, false);
        camTransform.localPosition = _prevLocalPos;
        camTransform.localRotation = _prevLocalRot;
        if (headTracker != null)
        {
            headTracker.enabled = _prevHeadEnabled;
            headTracker.Recenter();
        }

        RenderSettings.ambientLight = _prevAmbient;
        RenderSettings.fogColor = _prevFog;
        RenderSettings.fogDensity = _prevFogDensity;
        cam.backgroundColor = _prevBackground;
        if (_moon != null)
        {
            _moon.color = _prevMoonColor;
            _moon.intensity = _prevMoonIntensity;
            _moon.transform.rotation = _prevMoonRotation;
        }

        foreach (Floater f in _floaters) if (f.mesh != null) Destroy(f.mesh.gameObject);
        _floaters.Clear();
        if (_fade != null) Destroy(_fade.gameObject);
        if (_fadeMaterial != null) { Destroy(_fadeMaterial); _fadeMaterial = null; }
        if (_stage != null) Destroy(_stage.gameObject);
        foreach (Material m in _mats.Values) if (m != null) Destroy(m);
        _mats.Clear();

        if (returnToMenuAfter && menu != null)
        {
            menu.ShowTitleAfterCutscene();
        }
        else
        {
            game.Frozen = false;
            sleigh.SetFrozen(false);
        }
    }

    // ---------------------------------------------------------------- кадры

    private Shot[] MakeShots()
    {
        return new[]
        {
            // 1. Приезд на Вистерия Лейн.
            new Shot
            {
                duration = 6.5f, eye0 = new Vector3(-9f, 2.0f, -9.5f), look0 = new Vector3(-6f, 1.3f, 0f),
                eye1 = new Vector3(-8.4f, 2.0f, -9.2f), look1 = new Vector3(-3.5f, 1.3f, 0.5f),
                caption = "Санта смог добраться до Вистерии Лейн.\nСани ломятся от подарков.", captionFrom = 0.7f, captionTo = 5.9f
            },
            // 2. Подарок ёлке.
            new Shot
            {
                duration = 7.5f, eye0 = new Vector3(2.5f, 1.7f, -1.5f), look0 = new Vector3(5.6f, 1.5f, 4.5f),
                eye1 = new Vector3(2.9f, 1.7f, -1.2f), look1 = new Vector3(5.8f, 1.6f, 4.7f),
                caption = "Санта вручает подарок.\nЁлка в восторге.", captionFrom = 0.8f, captionTo = 6.9f
            },
            // 3. Дымоход.
            new Shot
            {
                duration = 8f, eye0 = new Vector3(-1.5f, 3.4f, 2.2f), look0 = new Vector3(0.9f, 4.9f, 9.3f),
                eye1 = new Vector3(-0.9f, 3.5f, 2.4f), look1 = new Vector3(1.4f, 5.0f, 9.4f),
                caption = "Дымоход в этом году\nуже, чем в прошлом.", captionFrom = 3.6f, captionTo = 7.4f
            },
            // 4. Олени.
            new Shot
            {
                duration = 6f, eye0 = new Vector3(5.4f, 1.0f, -2.7f), look0 = new Vector3(1.4f, 1.1f, 0f),
                eye1 = new Vector3(5.0f, 1.0f, -2.3f), look1 = new Vector3(1.4f, 1.2f, 0f),
                caption = "Олени: мы в этом не участвуем.", captionFrom = 0.7f, captionTo = 5.4f
            },
            // 5. Утро.
            new Shot
            {
                duration = 7f, eye0 = new Vector3(0.6f, 1.4f, -2.4f), look0 = new Vector3(-0.9f, 0.7f, 3.6f),
                eye1 = new Vector3(1.0f, 1.4f, -2.1f), look1 = new Vector3(-0.9f, 0.7f, 3.6f),
                caption = "Подарки не доставлены.\nНовый год отменяется?", captionFrom = 2.2f, captionTo = 6.5f
            },
            // 6. Продолжение следует.
            new Shot
            {
                duration = 3.8f, eye0 = new Vector3(0f, 1.6f, -4f), look0 = new Vector3(0f, 1.6f, 0f),
                eye1 = new Vector3(0f, 1.6f, -4f), look1 = new Vector3(0f, 1.6f, 0f),
                caption = string.Empty, captionFrom = 0f, captionTo = 0f
            },
        };
    }

    private void EnterShot(int index)
    {
        _shot = index;
        _nextFloat = _time + 0.6f;

        // По умолчанию все актёры на местах кадра 1.
        bool riding = index == 0;
        _santa.holder.gameObject.SetActive(index <= 4);
        _santa.mug.gameObject.SetActive(index == 0 || index == 4);
        _gift.SetActive(index == 1);
        _sun.gameObject.SetActive(index == 4);
        _cardRoot.gameObject.SetActive(index == 5);

        if (riding)
        {
            _santa.holder.SetParent(_sleighRoot, false);
            _santa.holder.localPosition = new Vector3(0f, -0.5f, 0.35f);
            _santa.holder.localRotation = Quaternion.identity;
            _santa.root.localPosition = Vector3.zero;
            _santa.root.localRotation = Quaternion.identity;
            _santa.legL.localRotation = Quaternion.Euler(-85f, 0f, 0f);
            _santa.legR.localRotation = Quaternion.Euler(-85f, 0f, 0f);
        }
        else
        {
            _santa.holder.SetParent(_stage, false);
            _santa.holder.localRotation = Quaternion.identity;
            _santa.root.localPosition = Vector3.zero;
            _santa.root.localRotation = Quaternion.identity;
        }

        if (index == 1)
        {
            _giftBurst = false;
            _santa.holder.localPosition = new Vector3(0f, 0f, 2.3f);
        }

        if (index == 2)
        {
            // Крыша дома: TransformPoint возвращает мировые координаты, поэтому ставим position, а не localPosition.
            _santa.holder.position = _house2.TransformPoint(new Vector3(-1.4f, 3.7f, -1.9f));
        }
    }

    private static float Smooth(float k)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k));
    }

    private void Update()
    {
        if (!_playing || _stage == null) return;

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        _time += dt;
        _phase += dt;

        // Пропуск ролика.
        if (_time > 1.0f)
        {
            bool skip = input != null && (input.MenuConfirm() || input.PausePressed());
            if (skip)
            {
                Finish();
                return;
            }
        }
        else if (input != null)
        {
            input.MenuConfirm();
            input.PausePressed();
        }

        // Какой сейчас кадр.
        float total = 0f;
        for (int i = 0; i < _shots.Length; i++) total += _shots[i].duration;
        if (_time >= total)
        {
            Finish();
            return;
        }

        float start = 0f;
        int index = _shots.Length - 1;
        float local = 0f;
        for (int i = 0; i < _shots.Length; i++)
        {
            if (_time < start + _shots[i].duration)
            {
                index = i;
                break;
            }

            start += _shots[i].duration;
        }

        local = _time - start;

        if (index != _shot) EnterShot(index);

        Shot shot = _shots[index];
        float k = Mathf.Clamp01(local / shot.duration);
        UpdateCamera(shot, k);

        switch (index)
        {
            case 0: TickArrival(local, dt); break;
            case 1: TickFir(local, dt); break;
            case 2: TickChimney(local, dt); break;
            case 3: TickDeer(local, dt); break;
            case 4: TickMorning(local, dt); break;
            default: TickEnd(local); break;
        }

        // Подпись и затемнение между кадрами.
        bool captionOn = !string.IsNullOrEmpty(shot.caption) && local >= shot.captionFrom && local <= shot.captionTo;
        SetCaption(captionOn ? shot.caption : string.Empty);

        float fade = 0f;
        if (local < 0.45f) fade = 1f - local / 0.45f;
        if (local > shot.duration - 0.45f) fade = Mathf.Max(fade, (local - (shot.duration - 0.45f)) / 0.45f);
        if (index == 5) fade = 1f;
        if (_fadeMaterial != null) _fadeMaterial.color = new Color(0f, 0f, 0f, Mathf.Clamp01(fade));

        UpdateFloaters();
        _lastTime = _time;
    }

    private void UpdateCamera(Shot shot, float k)
    {
        float e = Smooth(k);
        Vector3 eye = Vector3.Lerp(shot.eye0, shot.eye1, e);
        Vector3 look = Vector3.Lerp(shot.look0, shot.look1, e);
        Quaternion rot = Quaternion.LookRotation((look - eye).normalized, Vector3.up);
        _dolly.localRotation = rot;
        _dolly.localPosition = eye - rot * EyeLocal;

        // На мониторе камера сидит на тележке ровно в "точке глаз", в шлеме голову ведёт HeadTracker.
        if (!XRSettings.isDeviceActive)
        {
            cam.transform.localPosition = EyeLocal;
            cam.transform.localRotation = Quaternion.identity;
        }
    }

    // ---------------------------------------------------------------- кадр 1: приезд

    private void TickArrival(float lt, float dt)
    {
        float k = Mathf.Clamp01(lt / 5.2f);
        float ease = 1f - (1f - k) * (1f - k);
        float x = Mathf.Lerp(-27f, -3f, ease);
        float moving = 1f - ease;
        _sleighRoot.localPosition = new Vector3(x, 0.05f * Mathf.Abs(Mathf.Sin(_phase * 13f)) * moving, 0f);
        _sleighRoot.localRotation = Quaternion.Euler(0f, 90f, 0f);

        AnimateDeer(_phase * (4f + 8f * moving), 20f * (0.15f + 0.85f * moving), false);

        // Дед сидит в санях, покачивается и машет кружкой.
        PoseSanta(_santa, _phase, 1.1f, 0f, 0f);
        _santa.armR.localRotation = Quaternion.Euler(-105f + Mathf.Sin(_phase * 3f) * 14f, 0f, -12f);
        _santa.armL.localRotation = Quaternion.Euler(-50f, 0f, 12f);
        _santa.legL.localRotation = Quaternion.Euler(-85f, 0f, 0f);
        _santa.legR.localRotation = Quaternion.Euler(-85f, 0f, 0f);

        HiccupFloaters(_santa.head.position, 1.5f, lt);
    }

    // ---------------------------------------------------------------- кадр 2: ёлка

    private void TickFir(float lt, float dt)
    {
        Vector3 from = new Vector3(0.2f, 0f, 2.4f);
        Vector3 to = new Vector3(4.7f, 0f, 4.5f);
        float walk = Smooth(lt / 3.6f);
        Vector3 dir = (to - from).normalized;
        Vector3 side = new Vector3(dir.z, 0f, -dir.x);
        Vector3 pos = Vector3.Lerp(from, to, walk) + side * Mathf.Sin(lt * 2.4f) * 0.28f * (1f - walk * 0.7f);
        bool walking = lt < 3.6f;

        Vector3 firPos = _fir.localPosition;
        float yaw = walking
            ? Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg + Mathf.Sin(lt * 2.0f) * 22f
            : Mathf.Atan2(firPos.x - pos.x, firPos.z - pos.z) * Mathf.Rad2Deg + Mathf.Sin(lt * 1.5f) * 6f;
        _santa.holder.localPosition = pos;
        _santa.root.localRotation = Quaternion.Euler(0f, yaw, 0f);

        float walkPhase = _phase * 6.2f;
        PoseSanta(_santa, _phase, walking ? 1.4f : 0.9f, walkPhase, walking ? 1f : 0f);

        // Подарок в руках: сначала у груди, потом протянут ёлке.
        float offer = Smooth((lt - 3.7f) / 0.8f);
        float arms = Mathf.Lerp(-62f, -92f, offer);
        _santa.armL.localRotation = Quaternion.Euler(arms, 0f, 14f);
        _santa.armR.localRotation = Quaternion.Euler(arms, 0f, -14f);
        _gift.transform.SetParent(_santa.torso, false);
        _gift.transform.localPosition = new Vector3(0f, 0.38f, Mathf.Lerp(0.5f, 0.82f, offer));
        _gift.transform.localRotation = Quaternion.identity;

        // Поклон и качка после вручения.
        if (!walking)
        {
            _santa.torso.localRotation = Quaternion.Euler(14f + Mathf.Sin(lt * 2.2f) * 8f, Mathf.Sin(lt * 0.9f) * 8f, Mathf.Sin(lt * 1.7f) * 10f);
        }

        // Ёлка в восторге: подпрыгивает, качается, сыплет конфетти.
        float happy = Smooth((lt - 4.3f) / 0.4f);
        if (happy > 0.01f)
        {
            _firBody.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(lt * 9f) * 5f * happy);
            float pulse = 1f + Mathf.Abs(Mathf.Sin(lt * 7f)) * 0.07f * happy;
            _firBody.localScale = new Vector3(pulse, 1f + (pulse - 1f) * 1.6f, pulse);
        }

        if (!_giftBurst && lt >= 4.3f)
        {
            _giftBurst = true;
            Vector3 top = _fir.TransformPoint(new Vector3(0f, 3.6f, -0.4f));
            Effects.Burst(top, new Color(1f, 0.4f, 0.7f), new Color(1f, 0.9f, 0.3f), 60);
            Float("УРА!", _fir.localPosition + new Vector3(0f, 4.2f, -0.5f), new Color(1f, 0.55f, 0.8f), 0.5f, 2.2f);
        }

        if (lt < 4.3f) HiccupFloaters(_santa.head.position, 1.4f, lt);
        else if (_time > _nextFloat) { _nextFloat = _time + 1.3f; Float("ИК!", _stage.InverseTransformPoint(_santa.head.position) + new Vector3(0f, 0.5f, 0f), new Color(1f, 0.85f, 0.4f), 0.34f, 1.2f); }
    }

    // ---------------------------------------------------------------- кадр 3: дымоход

    private void TickChimney(float lt, float dt)
    {
        Transform house = _house2;
        float tilt = -32f;

        if (lt < 3.2f)
        {
            // Идёт по крыше к дымоходу.
            float u = Smooth(lt / 3.2f);
            Vector3 a = new Vector3(-1.4f, RoofY(-1.9f), -1.9f);
            Vector3 b = new Vector3(0.95f, RoofY(-1.1f), -1.1f);
            Vector3 local = Vector3.Lerp(a, b, u) + new Vector3(0f, 0f, Mathf.Sin(lt * 2.6f) * 0.06f);
            _santa.holder.position = house.TransformPoint(local);
            _santa.holder.rotation = house.rotation * Quaternion.Euler(tilt, 0f, 0f);
            _santa.root.localRotation = Quaternion.Euler(0f, 90f + Mathf.Sin(lt * 2.0f) * 15f, 0f);
            PoseSanta(_santa, _phase, 1.5f, _phase * 5.5f, 1f);
            _santa.armL.localRotation = Quaternion.Euler(-20f, 0f, 20f);
            _santa.armR.localRotation = Quaternion.Euler(20f, 0f, -20f);
            if (_time > _nextFloat) { _nextFloat = _time + 1.2f; Float("ИК!", _stage.InverseTransformPoint(_santa.head.position) + new Vector3(0f, 0.5f, 0f), new Color(1f, 0.85f, 0.4f), 0.34f, 1.1f); }
            return;
        }

        // Ныряет в дымоход головой вниз и застревает.
        float v = Mathf.Clamp01((lt - 3.2f) / 0.9f);
        Vector3 start = new Vector3(0.95f, RoofY(-1.1f), -1.1f);
        Vector3 hip = new Vector3(1.8f, 5.9f + 0.85f, -1.0f);
        Vector3 pos = Vector3.Lerp(start, hip, Smooth(v)) + new Vector3(0f, Mathf.Sin(v * Mathf.PI) * 0.7f, 0f);
        float tiltNow = Mathf.Lerp(tilt, 0f, v);
        float dive = -180f * Smooth(v);
        _santa.holder.position = house.TransformPoint(pos);
        _santa.holder.rotation = house.rotation * Quaternion.Euler(tiltNow, 0f, 0f) * Quaternion.Euler(0f, 0f, dive);
        _santa.root.localRotation = Quaternion.Euler(0f, 90f, 0f);

        float flail = v >= 1f ? 1f : 0f;
        _santa.torso.localRotation = Quaternion.identity;
        _santa.head.localRotation = Quaternion.identity;
        _santa.legL.localRotation = Quaternion.Euler(Mathf.Sin(_phase * 9f) * 38f * flail, 0f, 8f * flail);
        _santa.legR.localRotation = Quaternion.Euler(Mathf.Sin(_phase * 9f + 2.3f) * 38f * flail, 0f, -8f * flail);
        _santa.armL.localRotation = Quaternion.identity;
        _santa.armR.localRotation = Quaternion.identity;

        if (flail > 0f && _time > _nextFloat)
        {
            _nextFloat = _time + 1.1f;
            Float("Ммпф!", house.localPosition + new Vector3(1.8f, 8.1f, -1.0f), new Color(1f, 0.85f, 0.4f), 0.4f, 1.1f);
        }
    }

    private static float RoofY(float z)
    {
        // Скат крыши: ось гребня на высоте 4,9, склон 32 градуса, плюс толщина снега.
        return 4.9f - Mathf.Abs(z) * 0.625f + 0.3f;
    }

    // ---------------------------------------------------------------- кадр 4: олени

    private void TickDeer(float lt, float dt)
    {
        _santa.holder.gameObject.SetActive(false);

        for (int i = 0; i < _deer.Length; i++)
        {
            DeerRig d = _deer[i];
            if (d == null) continue;

            for (int h = 0; h < d.hips.Length; h++)
            {
                if (d.hips[h] != null) d.hips[h].localRotation = d.hipRest[h];
            }

            if (d.head == null) continue;

            if (i == 0)
            {
                // Рудольф качает головой "нет".
                d.head.localRotation = d.headRest * Quaternion.Euler(0f, 0f, d.turnSign * Mathf.Sin(lt * 5f) * 24f);
            }
            else
            {
                // Второй олень: рукокопытие.
                float nod = Smooth((lt - 0.5f) / 0.8f);
                d.head.localRotation = d.headRest * Quaternion.Euler(d.nodSign * (28f * nod + Mathf.Sin(lt * 3f) * 3f), 0f, 0f);
                if (d.hips[0] != null) d.hips[0].localRotation = d.hipRest[0] * Quaternion.Euler(Mathf.Max(0f, Mathf.Sin(lt * 4f)) * 24f, 0f, 0f);
            }
        }

        // Сани сзади, Деда в них нет.
        _sleighRoot.localPosition = new Vector3(-3f, 0f, 0f);
        _sleighRoot.localRotation = Quaternion.Euler(0f, 90f, 0f);
    }

    // ---------------------------------------------------------------- кадр 5: утро

    private void TickMorning(float lt, float dt)
    {
        _sleighRoot.localPosition = new Vector3(-3f, 0f, 0f);
        _sleighRoot.localRotation = Quaternion.Euler(0f, 90f, 0f);
        foreach (DeerRig d in _deer) if (d != null) ResetDeer(d);

        // Рассвет: небо и свет теплеют.
        float dawn = Smooth(lt / 2.4f);
        RenderSettings.ambientLight = Color.Lerp(_prevAmbient, new Color(0.82f, 0.70f, 0.66f), dawn);
        Color sky = Color.Lerp(_prevFog, new Color(0.97f, 0.74f, 0.60f), dawn);
        RenderSettings.fogColor = sky;
        cam.backgroundColor = sky;
        RenderSettings.fogDensity = Mathf.Lerp(_prevFogDensity, 0.0042f, dawn);
        if (_moon != null)
        {
            _moon.color = Color.Lerp(_prevMoonColor, new Color(1f, 0.80f, 0.58f), dawn);
            _moon.intensity = Mathf.Lerp(_prevMoonIntensity, 1.15f, dawn);
            _moon.transform.rotation = Quaternion.Slerp(_prevMoonRotation, Quaternion.Euler(16f, -35f, 0f), dawn);
        }

        // Дед спит в сугробе на спине с кружкой в обнимку.
        Vector3 pos = new Vector3(0.95f, 0.62f, 3.6f);
        _santa.holder.localPosition = pos;
        _santa.holder.localRotation = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(-90f, 0f, 0f);
        _santa.root.localRotation = Quaternion.identity;
        float breath = Mathf.Sin(lt * 2.2f);
        PoseSanta(_santa, _phase, 0.15f, 0f, 0f);
        _santa.torso.localScale = new Vector3(1f, 1f + breath * 0.03f, 1f + breath * 0.04f);
        _santa.armL.localRotation = Quaternion.Euler(-70f, 0f, 35f);
        _santa.armR.localRotation = Quaternion.Euler(-80f, 0f, -35f);
        _santa.legL.localRotation = Quaternion.Euler(6f, 0f, 14f);
        _santa.legR.localRotation = Quaternion.Euler(-4f, 0f, -16f);
        _santa.head.localRotation = Quaternion.Euler(-8f, 0f, 14f);

        if (_time > _nextFloat)
        {
            _nextFloat = _time + 1.15f;
            Float("Zzz", new Vector3(-0.9f, 1.5f, 3.4f), new Color(0.85f, 0.92f, 1f), 0.5f, 2.4f);
        }
    }

    // ---------------------------------------------------------------- кадр 6: финал

    private void TickEnd(float lt)
    {
        _cardLabel.text = "ПРОДОЛЖЕНИЕ СЛЕДУЕТ…";
        _cardLabel.color = new Color(1f, 0.86f, 0.35f, Mathf.Clamp01(lt / 0.6f));
        _santa.holder.gameObject.SetActive(false);
    }

    // ---------------------------------------------------------------- анимация

    private void PoseSanta(SantaRig s, float t, float sway, float walkPhase, float walkAmount)
    {
        s.torso.localScale = Vector3.one;
        s.torso.localRotation = Quaternion.Euler(Mathf.Sin(t * 1.3f + 0.7f) * 7f * sway, Mathf.Sin(t * 0.9f) * 9f * sway, Mathf.Sin(t * 1.7f) * 10f * sway);
        s.head.localRotation = Quaternion.Euler(Mathf.Sin(t * 2.1f) * 9f * sway, Mathf.Sin(t * 1.1f) * 12f * sway, Mathf.Sin(t * 2.6f + 1f) * 18f * sway);
        float w = Mathf.Sin(walkPhase) * walkAmount;
        s.legL.localRotation = Quaternion.Euler(w * 34f, 0f, 4f * walkAmount);
        s.legR.localRotation = Quaternion.Euler(-w * 34f, 0f, -4f * walkAmount);
        s.armL.localRotation = Quaternion.Euler(-w * 22f, 0f, 8f + 6f * Mathf.Sin(t * 1.5f));
        s.armR.localRotation = Quaternion.Euler(w * 22f, 0f, -8f - 6f * Mathf.Sin(t * 1.5f + 1f));
    }

    private void AnimateDeer(float phase, float amplitude, bool resetOnly)
    {
        float[] legPhase = { 0f, 0.5f, Mathf.PI, Mathf.PI + 0.5f };
        for (int i = 0; i < _deer.Length; i++)
        {
            DeerRig d = _deer[i];
            if (d == null) continue;
            if (d.holder != null) d.holder.localPosition = new Vector3(d.holder.localPosition.x, Mathf.Abs(Mathf.Sin(phase + i)) * 0.03f * (amplitude / 20f), d.holder.localPosition.z);

            for (int h = 0; h < d.hips.Length; h++)
            {
                if (d.hips[h] == null) continue;
                float swing = resetOnly ? 0f : Mathf.Sin(phase + legPhase[h] + i * 1.9f) * amplitude;
                d.hips[h].localRotation = d.hipRest[h] * Quaternion.Euler(swing, 0f, 0f);
            }

            if (d.head != null) d.head.localRotation = d.headRest;
        }
    }

    private void ResetDeer(DeerRig d)
    {
        for (int h = 0; h < d.hips.Length; h++) if (d.hips[h] != null) d.hips[h].localRotation = d.hipRest[h];
        if (d.head != null) d.head.localRotation = d.headRest * Quaternion.Euler(d.nodSign * 10f, 0f, 0f);
    }

    private void HiccupFloaters(Vector3 headWorld, float period, float lt)
    {
        if (_time < _nextFloat) return;
        _nextFloat = _time + period;
        Float("ИК!", _stage.InverseTransformPoint(headWorld) + new Vector3(0f, 0.55f, 0f), new Color(1f, 0.85f, 0.4f), 0.34f, 1.2f);
    }

    // ---------------------------------------------------------------- плавающие надписи

    private void Float(string text, Vector3 stageLocalPosition, Color color, float size, float life)
    {
        TextMesh mesh = WorldHud.MakeText(_stage, "Float", stageLocalPosition, size, color, TextAnchor.MiddleCenter, false, true);
        mesh.text = text;
        _floaters.Add(new Floater { mesh = mesh, start = Time.time, life = life, velocity = new Vector3(0f, 0.55f, 0f), color = color });
    }

    private void UpdateFloaters()
    {
        for (int i = _floaters.Count - 1; i >= 0; i--)
        {
            Floater f = _floaters[i];
            float age = Time.time - f.start;
            if (f.mesh == null || age > f.life)
            {
                if (f.mesh != null) Destroy(f.mesh.gameObject);
                _floaters.RemoveAt(i);
                continue;
            }

            Transform t = f.mesh.transform;
            t.localPosition += f.velocity * Time.deltaTime;
            Vector3 away = t.position - cam.transform.position;
            if (away.sqrMagnitude > 0.01f) t.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
            Color c = f.color;
            c.a = Mathf.Clamp01((f.life - age) / 0.5f) * Mathf.Clamp01(age / 0.1f);
            f.mesh.color = c;
        }
    }

    // ---------------------------------------------------------------- подпись и затемнение

    private void BuildOverlay()
    {
        Transform camTransform = cam.transform;

        // Затемнение между кадрами: плоскость перед камерой, как виньетки HUD.
        _fadeMaterial = WorldHud.SolidMaterial(new Color(0f, 0f, 0f, 1f), null, 3999);
        _fade = WorldHud.MakeQuad(camTransform, "CutsceneFade", new Vector3(0f, 0f, 0.3f), new Vector3(1.8f, 1.5f, 1f), _fadeMaterial);

        // Подпись висит на тележке камеры: стоит на месте в кадре, не липнет к голове.
        _capRoot = new GameObject("Caption").transform;
        _capRoot.SetParent(_dolly, false);
        _capRoot.localPosition = EyeLocal + new Vector3(0f, -0.62f, 2.3f);
        _capPlate = WorldHud.MakeQuad(_capRoot, "Plate", new Vector3(0f, 0f, 0.01f), new Vector3(2f, 0.4f, 1f),
            WorldHud.SolidMaterial(new Color(0.03f, 0.05f, 0.14f, 0.66f), null, 4000));
        _capLabel = WorldHud.MakeText(_capRoot, "Text", new Vector3(0f, 0f, -0.01f), CapSize, new Color(1f, 0.95f, 0.8f), TextAnchor.MiddleCenter, true, true);
        _capRoot.gameObject.SetActive(false);

        _hint = WorldHud.MakeText(_dolly, "Hint", EyeLocal + new Vector3(0f, -1.0f, 2.3f), 0.05f, new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter, true, false);
        _hint.text = "Enter или крестик на руле: пропустить";

        _cardRoot = new GameObject("Card").transform;
        _cardRoot.SetParent(_dolly, false);
        _cardRoot.localPosition = EyeLocal + new Vector3(0f, 0f, 2.3f);
        _cardLabel = WorldHud.MakeText(_cardRoot, "CardText", Vector3.zero, 0.17f, new Color(1f, 0.86f, 0.35f), TextAnchor.MiddleCenter, true, true);
        _cardRoot.gameObject.SetActive(false);
    }

    private void SetCaption(string text)
    {
        if (text == _capText) return;
        _capText = text;
        bool has = !string.IsNullOrEmpty(text);
        _capRoot.gameObject.SetActive(has);
        if (!has) return;

        string[] lines = text.Split('\n');
        int longest = 0;
        for (int i = 0; i < lines.Length; i++) longest = Mathf.Max(longest, lines[i].Length);
        _capLabel.text = text;
        _capPlate.localScale = new Vector3(longest * CapSize * 0.8f + 0.45f, lines.Length * CapSize * 1.4f + 0.24f, 1f);
    }

    // ---------------------------------------------------------------- материалы и детали

    private Material M(float r, float g, float b, float smooth = 0.25f)
    {
        string key = r.ToString("0.00") + g.ToString("0.00") + b.ToString("0.00") + smooth.ToString("0.00");
        Material m;
        if (!_mats.TryGetValue(key, out m))
        {
            m = SlopeWorld.MakeMaterial(new Color(r, g, b), smooth);
            _mats[key] = m;
        }

        return m;
    }

    private Material Glow(float r, float g, float b)
    {
        string key = "G" + r.ToString("0.00") + g.ToString("0.00") + b.ToString("0.00");
        Material m;
        if (!_mats.TryGetValue(key, out m))
        {
            m = SlopeWorld.MakeGlowMaterial(new Color(r, g, b));
            _mats[key] = m;
        }

        return m;
    }

    private static GameObject P(string name, PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material material, Vector3 euler = default(Vector3))
    {
        return SlopeWorld.AddPart(name, type, parent, pos, scale, material, euler);
    }

    private static Transform Pivot(string name, Transform parent, Vector3 pos)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        return t;
    }

    // ---------------------------------------------------------------- построение сцены

    private void BuildStage()
    {
        _stage = new GameObject("CutsceneStage").transform;
        // Высоко над склоном: ни склон, ни ёлки в кадр не попадают.
        _stage.position = new Vector3(0f, 2000f, 0f);
        _dolly = Pivot("Dolly", _stage, Vector3.zero);

        BuildGround();

        _house2 = BuildHouse("House2", new Vector3(0f, 0f, 10.5f), new Color(0.74f, 0.80f, 0.90f), true);
        BuildHouse("House1", new Vector3(-14f, 0f, 10.5f), new Color(0.94f, 0.88f, 0.76f), false);
        BuildHouse("House3", new Vector3(14f, 0f, 10.5f), new Color(0.92f, 0.78f, 0.78f), false);
        BuildHouse("House4", new Vector3(-28f, 0f, 10.5f), new Color(0.80f, 0.88f, 0.78f), false);
        BuildHouse("House5", new Vector3(28f, 0f, 10.5f), new Color(0.90f, 0.86f, 0.70f), false);

        BuildFence();
        BuildLamp(new Vector3(-9f, 0f, 4.0f));
        BuildLamp(new Vector3(9.5f, 0f, 4.0f));
        BuildLamp(new Vector3(-20f, 0f, 4.0f));
        BuildSign(new Vector3(-10.5f, 0f, 4.8f));
        BuildFirTrees();
        BuildSnowDrift();
        BuildSleighAndDeer();
        BuildSantaRig();
        BuildGift();
        BuildSun();

        // Снегопад над сценой.
        DrunkClausBootstrap.BuildSnowfall(_dolly);
    }

    private void BuildGround()
    {
        P("Ground", PrimitiveType.Cube, _stage, new Vector3(0f, -0.5f, 0f), new Vector3(420f, 1f, 420f), M(0.90f, 0.94f, 1f, 0.3f));
        P("Road", PrimitiveType.Cube, _stage, new Vector3(0f, 0.01f, 0f), new Vector3(420f, 0.04f, 7f), M(0.76f, 0.80f, 0.90f, 0.2f));
        P("Track1", PrimitiveType.Cube, _stage, new Vector3(0f, 0.035f, -1.1f), new Vector3(420f, 0.02f, 0.35f), M(0.64f, 0.69f, 0.82f, 0.1f));
        P("Track2", PrimitiveType.Cube, _stage, new Vector3(0f, 0.035f, 1.1f), new Vector3(420f, 0.02f, 0.35f), M(0.64f, 0.69f, 0.82f, 0.1f));

        var rng = new System.Random(5);
        Material snow = M(0.97f, 0.98f, 1f, 0.3f);
        for (int i = -40; i <= 40; i++)
        {
            float x = i * 4.6f + (float)rng.NextDouble() * 1.5f;
            P("BankN", PrimitiveType.Sphere, _stage, new Vector3(x, 0.05f, 4.6f), new Vector3(3.6f + (float)rng.NextDouble() * 1.6f, 0.8f, 1.7f), snow);
            P("BankS", PrimitiveType.Sphere, _stage, new Vector3(x + 2f, 0.05f, -4.6f), new Vector3(3.6f + (float)rng.NextDouble() * 1.6f, 0.8f, 1.7f), snow);
        }
    }

    private Transform BuildHouse(string name, Vector3 pos, Color wall, bool openChimney)
    {
        Transform h = Pivot(name, _stage, pos);
        Material wallM = M(wall.r, wall.g, wall.b, 0.15f);
        Material trim = M(0.97f, 0.97f, 0.98f, 0.2f);
        Material roofM = M(0.40f, 0.17f, 0.16f, 0.2f);
        Material snow = M(0.97f, 0.98f, 1f, 0.3f);
        Material dark = M(0.10f, 0.10f, 0.14f, 0.3f);
        Material gold = M(0.95f, 0.75f, 0.15f, 0.6f);
        Material window = Glow(1f, 0.78f, 0.36f);
        Material doorM = M(0.42f, 0.13f, 0.14f, 0.3f);
        Material brick = M(0.48f, 0.20f, 0.17f, 0.1f);

        P("Foundation", PrimitiveType.Cube, h, new Vector3(0f, 0.15f, 0f), new Vector3(6.3f, 0.3f, 5.3f), M(0.5f, 0.5f, 0.55f, 0.1f));
        P("Walls", PrimitiveType.Cube, h, new Vector3(0f, 1.8f, 0f), new Vector3(6f, 3.0f, 5f), wallM);
        P("RoofS", PrimitiveType.Cube, h, new Vector3(0f, 4.14f, -1.42f), new Vector3(6.8f, 0.22f, 3.21f), roofM, new Vector3(-32f, 0f, 0f));
        P("RoofN", PrimitiveType.Cube, h, new Vector3(0f, 4.14f, 1.42f), new Vector3(6.8f, 0.22f, 3.21f), roofM, new Vector3(32f, 0f, 0f));
        P("SnowS", PrimitiveType.Cube, h, new Vector3(0f, 4.36f, -1.40f), new Vector3(6.9f, 0.17f, 3.0f), snow, new Vector3(-32f, 0f, 0f));
        P("SnowN", PrimitiveType.Cube, h, new Vector3(0f, 4.36f, 1.40f), new Vector3(6.9f, 0.17f, 3.0f), snow, new Vector3(32f, 0f, 0f));
        P("Ridge", PrimitiveType.Sphere, h, new Vector3(0f, 4.95f, 0f), new Vector3(6.9f, 0.3f, 0.5f), snow);

        // Окна светятся тёплым светом.
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * 1.9f;
            P("WindowFrame", PrimitiveType.Cube, h, new Vector3(x, 2.0f, -2.52f), new Vector3(1.3f, 1.25f, 0.1f), trim);
            P("WindowGlass", PrimitiveType.Cube, h, new Vector3(x, 2.0f, -2.58f), new Vector3(1.1f, 1.05f, 0.06f), window);
            P("MullionV", PrimitiveType.Cube, h, new Vector3(x, 2.0f, -2.63f), new Vector3(0.06f, 1.05f, 0.05f), trim);
            P("MullionH", PrimitiveType.Cube, h, new Vector3(x, 2.0f, -2.63f), new Vector3(1.1f, 0.06f, 0.05f), trim);
            P("Sill", PrimitiveType.Cube, h, new Vector3(x, 1.35f, -2.65f), new Vector3(1.5f, 0.12f, 0.3f), snow);
        }

        // Дверь с венком и фонарём.
        P("DoorFrame", PrimitiveType.Cube, h, new Vector3(0f, 1.45f, -2.52f), new Vector3(1.3f, 2.3f, 0.1f), trim);
        P("Door", PrimitiveType.Cube, h, new Vector3(0f, 1.4f, -2.58f), new Vector3(1.05f, 2.15f, 0.08f), doorM);
        P("Knob", PrimitiveType.Sphere, h, new Vector3(0.34f, 1.3f, -2.66f), Vector3.one * 0.1f, gold);
        P("Wreath", PrimitiveType.Sphere, h, new Vector3(0f, 2.1f, -2.66f), new Vector3(0.55f, 0.55f, 0.1f), M(0.1f, 0.4f, 0.18f, 0.2f));
        P("WreathHole", PrimitiveType.Sphere, h, new Vector3(0f, 2.1f, -2.7f), new Vector3(0.25f, 0.25f, 0.06f), doorM);
        P("Bow", PrimitiveType.Sphere, h, new Vector3(0f, 1.82f, -2.72f), new Vector3(0.2f, 0.14f, 0.08f), M(0.85f, 0.1f, 0.12f, 0.3f));
        P("PorchLight", PrimitiveType.Sphere, h, new Vector3(0.95f, 2.4f, -2.62f), Vector3.one * 0.16f, window);
        P("Step", PrimitiveType.Cube, h, new Vector3(0f, 0.12f, -3.1f), new Vector3(1.9f, 0.24f, 1.0f), snow);

        // Гирлянда по краю крыши.
        Material[] bulbs =
        {
            Glow(1f, 0.2f, 0.2f), Glow(0.3f, 1f, 0.4f), Glow(1f, 0.85f, 0.25f), Glow(0.35f, 0.6f, 1f)
        };
        for (int i = 0; i < 13; i++)
        {
            float x = -3.1f + i * 0.52f;
            P("Bulb", PrimitiveType.Sphere, h, new Vector3(x, 3.05f - Mathf.Abs(Mathf.Sin(i * 1.2f)) * 0.05f, -2.78f), Vector3.one * 0.1f, bulbs[i % bulbs.Length]);
        }

        // Вистерия: беседка над крыльцом и глициния на карнизе.
        P("PergolaPostL", PrimitiveType.Cylinder, h, new Vector3(-1.15f, 1.4f, -3.5f), new Vector3(0.14f, 1.4f, 0.14f), trim);
        P("PergolaPostR", PrimitiveType.Cylinder, h, new Vector3(1.15f, 1.4f, -3.5f), new Vector3(0.14f, 1.4f, 0.14f), trim);
        P("PergolaBeam", PrimitiveType.Cube, h, new Vector3(0f, 2.85f, -3.5f), new Vector3(2.8f, 0.14f, 0.16f), trim);
        Material[] purple =
        {
            M(0.62f, 0.45f, 0.86f, 0.3f), M(0.52f, 0.36f, 0.78f, 0.3f), M(0.72f, 0.58f, 0.92f, 0.3f)
        };
        var rng = new System.Random(name.GetHashCode());
        for (int i = 0; i < 26; i++)
        {
            float x = -1.3f + (float)rng.NextDouble() * 2.6f;
            float y = 1.7f + (float)rng.NextDouble() * 1.1f;
            float size = 0.12f + (float)rng.NextDouble() * 0.14f;
            P("Wisteria", PrimitiveType.Sphere, h, new Vector3(x, y, -3.5f + ((float)rng.NextDouble() - 0.5f) * 0.25f), new Vector3(size, size * 1.5f, size), purple[i % purple.Length]);
        }

        for (int i = 0; i < 14; i++)
        {
            float x = -3.0f + (float)rng.NextDouble() * 2.4f;
            float y = 2.65f + (float)rng.NextDouble() * 0.5f;
            float size = 0.12f + (float)rng.NextDouble() * 0.12f;
            P("WisteriaEave", PrimitiveType.Sphere, h, new Vector3(x, y, -2.72f), new Vector3(size, size * 1.6f, size), purple[i % purple.Length]);
        }

        // Дымоход. У дома с застрявшим Дедом сверху тёмная дыра без снежной шапки.
        P("Chimney", PrimitiveType.Cube, h, new Vector3(1.8f, 4.65f, -1.0f), new Vector3(1.3f, 2.5f, 1.3f), brick);
        P("ChimneyBand", PrimitiveType.Cube, h, new Vector3(1.8f, 5.75f, -1.0f), new Vector3(1.45f, 0.16f, 1.45f), M(0.62f, 0.55f, 0.5f, 0.1f));
        if (openChimney)
        {
            P("ChimneyHole", PrimitiveType.Cube, h, new Vector3(1.8f, 5.91f, -1.0f), new Vector3(1.0f, 0.02f, 1.0f), dark);
        }
        else
        {
            P("ChimneyCap", PrimitiveType.Cube, h, new Vector3(1.8f, 5.95f, -1.0f), new Vector3(1.5f, 0.14f, 1.5f), snow);
        }

        return h;
    }

    private void BuildFence()
    {
        Material post = M(0.97f, 0.97f, 0.98f, 0.2f);
        Material snow = M(0.97f, 0.98f, 1f, 0.3f);
        for (int i = -34; i <= 34; i++)
        {
            float x = i * 0.9f;
            if (x > 3.6f && x < 8.6f) continue;   // проход к ёлке
            if (Mathf.Abs(x) < 1.0f) continue;     // проход к крыльцу
            P("Picket", PrimitiveType.Cube, _stage, new Vector3(x, 0.45f, 6.0f), new Vector3(0.12f, 0.9f, 0.06f), post);
            P("PicketSnow", PrimitiveType.Sphere, _stage, new Vector3(x, 0.92f, 6.0f), new Vector3(0.16f, 0.07f, 0.1f), snow);
        }

        P("RailA", PrimitiveType.Cube, _stage, new Vector3(-16.5f, 0.3f, 6.0f), new Vector3(30f, 0.07f, 0.05f), post);
        P("RailB", PrimitiveType.Cube, _stage, new Vector3(16.5f, 0.3f, 6.0f), new Vector3(30f, 0.07f, 0.05f), post);
    }

    private void BuildLamp(Vector3 pos)
    {
        Transform t = Pivot("Lamp", _stage, pos);
        P("Pole", PrimitiveType.Cylinder, t, new Vector3(0f, 1.2f, 0f), new Vector3(0.1f, 1.2f, 0.1f), M(0.12f, 0.12f, 0.16f, 0.4f));
        P("Lantern", PrimitiveType.Sphere, t, new Vector3(0f, 2.5f, 0f), Vector3.one * 0.42f, Glow(1f, 0.82f, 0.45f));
        P("LampCap", PrimitiveType.Sphere, t, new Vector3(0f, 2.78f, 0f), new Vector3(0.5f, 0.14f, 0.5f), M(0.97f, 0.98f, 1f, 0.3f));

        var lightGo = new GameObject("LampLight");
        lightGo.transform.SetParent(t, false);
        lightGo.transform.localPosition = new Vector3(0f, 2.4f, 0f);
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.8f, 0.5f);
        light.intensity = 1.1f;
        light.range = 11f;
        light.shadows = LightShadows.None;
    }

    private void BuildSign(Vector3 pos)
    {
        Transform t = Pivot("Sign", _stage, pos);
        Material wood = M(0.35f, 0.2f, 0.1f, 0.2f);
        P("PostL", PrimitiveType.Cube, t, new Vector3(-1.5f, 1.2f, 0f), new Vector3(0.15f, 2.4f, 0.15f), wood);
        P("PostR", PrimitiveType.Cube, t, new Vector3(1.5f, 1.2f, 0f), new Vector3(0.15f, 2.4f, 0.15f), wood);
        P("Board", PrimitiveType.Cube, t, new Vector3(0f, 2.2f, 0f), new Vector3(3.4f, 0.62f, 0.1f), M(0.98f, 0.97f, 0.9f, 0.2f));
        P("BoardSnow", PrimitiveType.Sphere, t, new Vector3(0f, 2.55f, 0f), new Vector3(3.5f, 0.16f, 0.22f), M(0.97f, 0.98f, 1f, 0.3f));
        TextMesh label = WorldHud.MakeText(t, "SignText", new Vector3(0f, 2.2f, -0.08f), 0.33f, new Color(0.35f, 0.18f, 0.55f), TextAnchor.MiddleCenter, false, true);
        label.text = "ВИСТЕРИЯ ЛЕЙН";

        // Цветы вистерии на указателе.
        for (int i = 0; i < 8; i++)
        {
            P("SignBloom", PrimitiveType.Sphere, t, new Vector3(-1.5f + i * 0.43f, 1.78f, -0.05f), new Vector3(0.17f, 0.26f, 0.17f), M(0.62f, 0.45f, 0.86f, 0.3f));
        }
    }

    private void BuildFirTrees()
    {
        // Главная ёлка с лицом: к ней Дед пристаёт с подарком.
        Vector3 firPos = new Vector3(6.4f, 0f, 5.0f);
        _fir = Pivot("HappyFir", _stage, firPos);
        _firBody = Pivot("FirBody", _fir, Vector3.zero);
        BuildFir(_firBody, true);

        // Лицом к камере кадра 2.
        Vector3 toCam = new Vector3(2.7f, 0f, -1.4f) - firPos;
        toCam.y = 0f;
        _fir.localRotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);

        // Ёлки поменьше вдоль улицы.
        float[] xs = { -22f, -11f, 11.5f, 21f, -3.5f };
        for (int i = 0; i < xs.Length; i++)
        {
            Transform t = Pivot("Fir", _stage, new Vector3(xs[i], 0f, 6.8f + (i % 2) * 1.5f));
            t.localScale = Vector3.one * (0.8f + 0.1f * (i % 3));
            BuildFir(t, false);
        }
    }

    private void BuildFir(Transform root, bool face)
    {
        Material leaf = M(0.06f, 0.30f, 0.14f, 0.15f);
        Material snow = M(0.97f, 0.98f, 1f, 0.3f);
        P("Trunk", PrimitiveType.Cylinder, root, new Vector3(0f, 0.5f, 0f), new Vector3(0.4f, 0.5f, 0.4f), M(0.28f, 0.16f, 0.08f, 0.1f));
        P("Low", PrimitiveType.Sphere, root, new Vector3(0f, 1.3f, 0f), new Vector3(2.6f, 1.7f, 2.6f), leaf);
        P("Mid", PrimitiveType.Sphere, root, new Vector3(0f, 2.3f, 0f), new Vector3(2.0f, 1.6f, 2.0f), leaf);
        P("Top", PrimitiveType.Sphere, root, new Vector3(0f, 3.2f, 0f), new Vector3(1.3f, 1.4f, 1.3f), snow);
        P("Star", PrimitiveType.Sphere, root, new Vector3(0f, 4.0f, 0f), Vector3.one * 0.32f, Glow(1f, 0.85f, 0.25f));

        Material[] bulbs = { Glow(1f, 0.2f, 0.2f), Glow(0.3f, 1f, 0.4f), Glow(1f, 0.85f, 0.25f), Glow(0.35f, 0.6f, 1f) };
        var rng = new System.Random(root.GetHashCode());
        for (int i = 0; i < 9; i++)
        {
            float theta = (float)rng.NextDouble() * Mathf.PI * 2f;
            float y = 1.0f + (float)rng.NextDouble() * 2.2f;
            float r = y < 1.9f ? 1.2f : y < 2.7f ? 0.95f : 0.6f;
            if (face && theta > 4.4f && theta < 5.0f) continue;
            P("Bulb", PrimitiveType.Sphere, root, new Vector3(Mathf.Cos(theta) * r, y, Mathf.Sin(theta) * r), Vector3.one * 0.18f, bulbs[i % bulbs.Length]);
        }

        if (!face) return;

        // Лицо на средней ветке (смотрит в -Z): большие глаза и улыбка.
        Material white = M(0.98f, 0.98f, 0.98f, 0.5f);
        Material black = M(0.03f, 0.03f, 0.05f, 0.6f);
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * 0.34f;
            float z = -SurfaceZ(x, 2.45f, 2.3f, 1.0f, 0.8f) - 0.03f;
            P("Eye", PrimitiveType.Sphere, root, new Vector3(x, 2.45f, z), new Vector3(0.3f, 0.34f, 0.12f), white);
            P("Pupil", PrimitiveType.Sphere, root, new Vector3(x, 2.43f, z - 0.05f), new Vector3(0.14f, 0.16f, 0.06f), black);
        }

        for (int i = -3; i <= 3; i++)
        {
            float x = i * 0.13f;
            float y = 2.0f - (1f - Mathf.Abs(i) / 3f) * 0.16f;
            float z = -SurfaceZ(x, y, 2.3f, 1.0f, 0.8f) - 0.02f;
            P("Smile", PrimitiveType.Sphere, root, new Vector3(x, y + 0.1f, z), Vector3.one * 0.07f, black);
        }

        P("CheekL", PrimitiveType.Sphere, root, new Vector3(-0.58f, 2.18f, -SurfaceZ(-0.58f, 2.18f, 2.3f, 1.0f, 0.8f) - 0.02f), new Vector3(0.2f, 0.12f, 0.06f), M(1f, 0.5f, 0.6f, 0.3f));
        P("CheekR", PrimitiveType.Sphere, root, new Vector3(0.58f, 2.18f, -SurfaceZ(0.58f, 2.18f, 2.3f, 1.0f, 0.8f) - 0.02f), new Vector3(0.2f, 0.12f, 0.06f), M(1f, 0.5f, 0.6f, 0.3f));
    }

    /// <summary>Глубина (по Z) поверхности эллипсоида-ветки в точке (x, y): чтобы лицо сидело на ветках, а не в них.</summary>
    private static float SurfaceZ(float x, float y, float centerY, float rx, float ry)
    {
        float dy = (y - centerY) / ry;
        float v = 1f - (x * x) / (rx * rx) - dy * dy;
        return Mathf.Sqrt(Mathf.Max(0.02f, v)) * rx;
    }

    private void BuildSnowDrift()
    {
        Material snow = M(0.98f, 0.99f, 1f, 0.35f);
        Transform t = Pivot("Drift", _stage, new Vector3(-0.4f, 0f, 3.6f));
        P("DriftMain", PrimitiveType.Sphere, t, new Vector3(0f, 0.05f, 0f), new Vector3(3.8f, 1.0f, 2.2f), snow);
        P("DriftA", PrimitiveType.Sphere, t, new Vector3(-1.5f, 0.0f, 0.4f), new Vector3(1.8f, 0.8f, 1.5f), snow);
        P("DriftB", PrimitiveType.Sphere, t, new Vector3(1.6f, 0.0f, -0.3f), new Vector3(2.0f, 0.8f, 1.6f), snow);
    }

    private void BuildSleighAndDeer()
    {
        Material paint = PlayerProgress.SleighPaint != null ? PlayerProgress.SleighPaint : M(0.78f, 0.08f, 0.08f, 0.35f);
        Material gold = M(0.95f, 0.75f, 0.15f, 0.6f);
        Material dark = M(0.10f, 0.10f, 0.12f, 0.4f);
        Material white = M(0.96f, 0.96f, 0.98f, 0.2f);
        Material leather = M(0.30f, 0.17f, 0.08f, 0.2f);

        _sleighRoot = Pivot("Sleigh", _stage, new Vector3(-27f, 0f, 0f));
        Transform t = _sleighRoot;
        P("Base", PrimitiveType.Cube, t, new Vector3(0f, 0.3f, 0f), new Vector3(1.3f, 0.14f, 2.9f), paint);
        P("Trim", PrimitiveType.Cube, t, new Vector3(0f, 0.38f, 0f), new Vector3(1.36f, 0.04f, 2.96f), gold);
        P("RunnerL", PrimitiveType.Cube, t, new Vector3(-0.55f, 0.08f, 0f), new Vector3(0.09f, 0.09f, 3.2f), dark);
        P("RunnerR", PrimitiveType.Cube, t, new Vector3(0.55f, 0.08f, 0f), new Vector3(0.09f, 0.09f, 3.2f), dark);
        P("RunnerTipL", PrimitiveType.Cube, t, new Vector3(-0.55f, 0.27f, 1.72f), new Vector3(0.09f, 0.09f, 0.55f), dark, new Vector3(-35f, 0f, 0f));
        P("RunnerTipR", PrimitiveType.Cube, t, new Vector3(0.55f, 0.27f, 1.72f), new Vector3(0.09f, 0.09f, 0.55f), dark, new Vector3(-35f, 0f, 0f));
        P("StrutL", PrimitiveType.Cube, t, new Vector3(-0.55f, 0.2f, 0.6f), new Vector3(0.06f, 0.22f, 0.06f), dark);
        P("StrutR", PrimitiveType.Cube, t, new Vector3(0.55f, 0.2f, 0.6f), new Vector3(0.06f, 0.22f, 0.06f), dark);
        P("Back", PrimitiveType.Cube, t, new Vector3(0f, 0.85f, -1.4f), new Vector3(1.3f, 1.0f, 0.12f), paint);
        P("SideL", PrimitiveType.Cube, t, new Vector3(-0.65f, 0.7f, -0.1f), new Vector3(0.1f, 0.65f, 2.7f), paint);
        P("SideR", PrimitiveType.Cube, t, new Vector3(0.65f, 0.7f, -0.1f), new Vector3(0.1f, 0.65f, 2.7f), paint);
        P("RailL", PrimitiveType.Cube, t, new Vector3(-0.65f, 1.04f, -0.1f), new Vector3(0.12f, 0.04f, 2.72f), gold);
        P("RailR", PrimitiveType.Cube, t, new Vector3(0.65f, 1.04f, -0.1f), new Vector3(0.12f, 0.04f, 2.72f), gold);
        P("Front", PrimitiveType.Cube, t, new Vector3(0f, 0.72f, 1.3f), new Vector3(1.38f, 0.62f, 0.1f), paint, new Vector3(-22f, 0f, 0f));
        P("CurlL", PrimitiveType.Sphere, t, new Vector3(-0.65f, 1.08f, 1.4f), Vector3.one * 0.2f, gold);
        P("CurlR", PrimitiveType.Sphere, t, new Vector3(0.65f, 1.08f, 1.4f), Vector3.one * 0.2f, gold);

        // Гора подарков в санях: видно, что они ломятся.
        Material[] wraps =
        {
            M(0.85f, 0.1f, 0.12f, 0.3f), M(0.1f, 0.5f, 0.25f, 0.3f), M(0.2f, 0.4f, 0.9f, 0.3f), M(0.95f, 0.8f, 0.2f, 0.3f), M(0.7f, 0.25f, 0.75f, 0.3f)
        };
        Vector3[] boxPos =
        {
            new Vector3(-0.3f, 0.7f, -0.95f), new Vector3(0.28f, 0.7f, -1.0f), new Vector3(0f, 0.7f, -0.45f), new Vector3(-0.28f, 1.05f, -0.9f),
            new Vector3(0.3f, 1.1f, -0.85f), new Vector3(0f, 1.4f, -0.95f), new Vector3(0.2f, 0.72f, -0.0f), new Vector3(-0.3f, 0.72f, -0.05f)
        };
        Vector3[] boxScale =
        {
            new Vector3(0.5f, 0.5f, 0.5f), new Vector3(0.45f, 0.55f, 0.45f), new Vector3(0.55f, 0.45f, 0.5f), new Vector3(0.45f, 0.5f, 0.45f),
            new Vector3(0.5f, 0.4f, 0.5f), new Vector3(0.45f, 0.45f, 0.45f), new Vector3(0.35f, 0.35f, 0.35f), new Vector3(0.38f, 0.32f, 0.38f)
        };
        for (int i = 0; i < boxPos.Length; i++)
        {
            P("Gift", PrimitiveType.Cube, t, boxPos[i], boxScale[i], wraps[i % wraps.Length], new Vector3(0f, i * 23f, i % 3 == 0 ? 6f : 0f));
            P("Ribbon", PrimitiveType.Cube, t, boxPos[i] + new Vector3(0f, boxScale[i].y * 0.02f, 0f), new Vector3(boxScale[i].x * 1.02f, boxScale[i].y * 1.02f, 0.07f), gold, new Vector3(0f, i * 23f, i % 3 == 0 ? 6f : 0f));
        }

        P("Sack", PrimitiveType.Sphere, t, new Vector3(0f, 0.9f, -1.15f), new Vector3(0.9f, 0.9f, 0.7f), M(0.55f, 0.35f, 0.18f, 0.2f));

        // Упряжка: два оленя из модели Blender и ремни.
        float[] sides = { -0.62f, 0.62f };
        for (int i = 0; i < 2; i++)
        {
            DeerRig rig = new DeerRig();
            GameObject deer = SleighTeam.CreateStaticDeer(t, i == 0, M(0.78f, 0.08f, 0.08f, 0.35f), white, gold);
            if (deer == null)
            {
                // Модели нет: простой олень из примитивов.
                deer = new GameObject("Reindeer");
                deer.transform.SetParent(t, false);
                Material fur = M(0.36f, 0.23f, 0.13f, 0.1f);
                P("Body", PrimitiveType.Capsule, deer.transform, new Vector3(0f, 0.85f, 0f), new Vector3(0.5f, 0.75f, 0.5f), fur, new Vector3(90f, 0f, 0f));
                P("Head", PrimitiveType.Sphere, deer.transform, new Vector3(0f, 1.25f, 0.8f), Vector3.one * 0.35f, fur);
            }

            deer.transform.localPosition = new Vector3(sides[i], 0f, 4.3f + (i == 0 ? 0.25f : -0.1f));
            rig.holder = deer.transform;
            rig.head = SleighTeam.FindPart(deer.transform, "Head");
            rig.bridle = SleighTeam.FindPart(deer.transform, "Bridle");
            for (int h = 0; h < 4; h++)
            {
                rig.hips[h] = SleighTeam.FindPart(deer.transform, "Hip" + h);
                if (rig.hips[h] != null) rig.hipRest[h] = rig.hips[h].localRotation;
            }

            if (rig.head != null) rig.headRest = rig.head.localRotation;
            CalibrateDeer(rig);
            _deer[i] = rig;
        }

        P("TraceL", PrimitiveType.Cube, t, new Vector3(-0.5f, 0.62f, 2.45f), new Vector3(0.04f, 0.04f, 3.0f), leather);
        P("TraceR", PrimitiveType.Cube, t, new Vector3(0.5f, 0.62f, 2.45f), new Vector3(0.04f, 0.04f, 3.0f), leather);
    }

    /// <summary>Находит, в какую сторону поворачивать голову оленя (оси модели из Blender повёрнуты).</summary>
    private static void CalibrateDeer(DeerRig d)
    {
        if (d.head == null || d.bridle == null || d.holder == null) return;

        Vector3 before = d.bridle.position;
        d.head.localRotation = d.headRest * Quaternion.Euler(20f, 0f, 0f);
        d.nodSign = Mathf.Sign(-Vector3.Dot(d.bridle.position - before, Vector3.up));
        d.head.localRotation = d.headRest * Quaternion.Euler(0f, 0f, 20f);
        d.turnSign = Mathf.Sign(Vector3.Dot(d.bridle.position - before, d.holder.right));
        d.head.localRotation = d.headRest;
        if (d.nodSign == 0f) d.nodSign = 1f;
        if (d.turnSign == 0f) d.turnSign = 1f;
    }

    private void BuildSantaRig()
    {
        Material red = M(0.78f, 0.08f, 0.08f, 0.3f);
        Material white = M(0.96f, 0.96f, 0.98f, 0.2f);
        Material skin = M(1f, 0.74f, 0.62f, 0.2f);
        Material dark = M(0.08f, 0.08f, 0.10f, 0.4f);
        Material gold = M(0.95f, 0.75f, 0.15f, 0.6f);
        Material noseM = M(0.98f, 0.28f, 0.30f, 0.5f);
        Material cheek = M(1f, 0.45f, 0.52f, 0.3f);

        var s = new SantaRig();
        s.holder = Pivot("SantaHolder", _stage, Vector3.zero);
        s.root = Pivot("Santa", s.holder, Vector3.zero);

        // Ноги.
        s.legL = Pivot("LegL", s.root, new Vector3(-0.15f, 0.85f, 0f));
        s.legR = Pivot("LegR", s.root, new Vector3(0.15f, 0.85f, 0f));
        foreach (Transform leg in new[] { s.legL, s.legR })
        {
            P("Thigh", PrimitiveType.Cylinder, leg, new Vector3(0f, -0.3f, 0f), new Vector3(0.25f, 0.3f, 0.25f), red);
            P("Cuff", PrimitiveType.Cylinder, leg, new Vector3(0f, -0.62f, 0f), new Vector3(0.29f, 0.04f, 0.29f), white);
            P("Boot", PrimitiveType.Cube, leg, new Vector3(0f, -0.74f, 0.05f), new Vector3(0.27f, 0.17f, 0.42f), dark);
        }

        // Туловище.
        s.torso = Pivot("Torso", s.root, new Vector3(0f, 0.85f, 0f));
        P("Belly", PrimitiveType.Sphere, s.torso, new Vector3(0f, 0.36f, 0.04f), new Vector3(0.95f, 0.82f, 0.85f), red);
        P("Chest", PrimitiveType.Sphere, s.torso, new Vector3(0f, 0.64f, 0f), new Vector3(0.78f, 0.6f, 0.6f), red);
        P("Belt", PrimitiveType.Cylinder, s.torso, new Vector3(0f, 0.27f, 0.04f), new Vector3(0.9f, 0.04f, 0.8f), dark);
        P("Buckle", PrimitiveType.Cube, s.torso, new Vector3(0f, 0.27f, 0.44f), new Vector3(0.15f, 0.13f, 0.04f), gold);
        P("CoatTrim", PrimitiveType.Cube, s.torso, new Vector3(0f, 0.45f, 0.43f), new Vector3(0.1f, 0.62f, 0.04f), white);

        // Руки.
        s.armL = Pivot("ArmL", s.torso, new Vector3(-0.44f, 0.7f, 0f));
        s.armR = Pivot("ArmR", s.torso, new Vector3(0.44f, 0.7f, 0f));
        foreach (Transform arm in new[] { s.armL, s.armR })
        {
            P("Sleeve", PrimitiveType.Capsule, arm, new Vector3(0f, -0.27f, 0f), new Vector3(0.2f, 0.3f, 0.2f), red);
            P("Fur", PrimitiveType.Cylinder, arm, new Vector3(0f, -0.55f, 0f), new Vector3(0.23f, 0.03f, 0.23f), white);
            P("Glove", PrimitiveType.Sphere, arm, new Vector3(0f, -0.63f, 0f), Vector3.one * 0.19f, dark);
        }

        // Кружка с глинтвейном в правой руке.
        s.mug = Pivot("Mug", s.armR, new Vector3(0f, -0.66f, 0.1f));
        P("Cup", PrimitiveType.Cylinder, s.mug, Vector3.zero, new Vector3(0.15f, 0.1f, 0.15f), M(0.8f, 0.7f, 0.5f, 0.5f));
        P("Wine", PrimitiveType.Cylinder, s.mug, new Vector3(0f, 0.09f, 0f), new Vector3(0.13f, 0.01f, 0.13f), M(0.45f, 0.05f, 0.1f, 0.8f));
        P("Handle", PrimitiveType.Cube, s.mug, new Vector3(0.1f, 0f, 0f), new Vector3(0.04f, 0.09f, 0.03f), M(0.8f, 0.7f, 0.5f, 0.5f));

        // Голова: красный нос и щёки, полузакрытые глаза, шапка набекрень.
        s.head = Pivot("Head", s.torso, new Vector3(0f, 0.8f, 0.02f));
        P("Face", PrimitiveType.Sphere, s.head, new Vector3(0f, 0.17f, 0.04f), Vector3.one * 0.44f, skin);
        P("Beard", PrimitiveType.Sphere, s.head, new Vector3(0f, 0.03f, 0.17f), new Vector3(0.48f, 0.4f, 0.28f), white);
        P("MustacheL", PrimitiveType.Sphere, s.head, new Vector3(-0.08f, 0.12f, 0.27f), new Vector3(0.17f, 0.08f, 0.1f), white, new Vector3(0f, 0f, 14f));
        P("MustacheR", PrimitiveType.Sphere, s.head, new Vector3(0.08f, 0.12f, 0.27f), new Vector3(0.17f, 0.08f, 0.1f), white, new Vector3(0f, 0f, -14f));
        P("Nose", PrimitiveType.Sphere, s.head, new Vector3(0f, 0.17f, 0.28f), Vector3.one * 0.13f, noseM);
        P("CheekL", PrimitiveType.Sphere, s.head, new Vector3(-0.14f, 0.15f, 0.2f), new Vector3(0.13f, 0.1f, 0.06f), cheek);
        P("CheekR", PrimitiveType.Sphere, s.head, new Vector3(0.14f, 0.15f, 0.2f), new Vector3(0.13f, 0.1f, 0.06f), cheek);
        P("EyeL", PrimitiveType.Cube, s.head, new Vector3(-0.09f, 0.23f, 0.235f), new Vector3(0.09f, 0.02f, 0.02f), dark, new Vector3(0f, 0f, 12f));
        P("EyeR", PrimitiveType.Cube, s.head, new Vector3(0.09f, 0.25f, 0.235f), new Vector3(0.09f, 0.035f, 0.02f), dark, new Vector3(0f, 0f, -8f));
        P("BrowL", PrimitiveType.Cube, s.head, new Vector3(-0.09f, 0.3f, 0.225f), new Vector3(0.11f, 0.03f, 0.03f), white, new Vector3(0f, 0f, -18f));
        P("BrowR", PrimitiveType.Cube, s.head, new Vector3(0.09f, 0.31f, 0.225f), new Vector3(0.11f, 0.03f, 0.03f), white, new Vector3(0f, 0f, 22f));

        s.hat = Pivot("Hat", s.head, new Vector3(0f, 0.34f, 0f));
        s.hat.localRotation = Quaternion.Euler(-12f, 0f, 16f);
        P("HatTrim", PrimitiveType.Cylinder, s.hat, Vector3.zero, new Vector3(0.5f, 0.05f, 0.5f), white);
        P("HatBody", PrimitiveType.Sphere, s.hat, new Vector3(0f, 0.14f, -0.02f), new Vector3(0.44f, 0.36f, 0.44f), red);
        P("HatTip", PrimitiveType.Sphere, s.hat, new Vector3(0f, 0.28f, -0.14f), new Vector3(0.28f, 0.26f, 0.28f), red);
        P("Pompom", PrimitiveType.Sphere, s.hat, new Vector3(0f, 0.32f, -0.3f), Vector3.one * 0.14f, white);

        _santa = s;
    }

    private void BuildGift()
    {
        _gift = new GameObject("CarriedGift");
        _gift.transform.SetParent(_stage, false);
        P("Box", PrimitiveType.Cube, _gift.transform, Vector3.zero, new Vector3(0.5f, 0.4f, 0.4f), M(0.2f, 0.4f, 0.9f, 0.3f));
        P("RibbonA", PrimitiveType.Cube, _gift.transform, Vector3.zero, new Vector3(0.52f, 0.42f, 0.07f), M(0.95f, 0.8f, 0.2f, 0.4f));
        P("RibbonB", PrimitiveType.Cube, _gift.transform, Vector3.zero, new Vector3(0.07f, 0.42f, 0.42f), M(0.95f, 0.8f, 0.2f, 0.4f));
        P("Bow", PrimitiveType.Sphere, _gift.transform, new Vector3(0f, 0.24f, 0f), new Vector3(0.18f, 0.1f, 0.12f), M(0.95f, 0.8f, 0.2f, 0.4f));
        _gift.SetActive(false);
    }

    private void BuildSun()
    {
        _sun = P("Sun", PrimitiveType.Sphere, _stage, new Vector3(-30f, 14f, 160f), Vector3.one * 26f, Glow(1f, 0.78f, 0.45f)).transform;
        _sun.gameObject.SetActive(false);
    }
}
