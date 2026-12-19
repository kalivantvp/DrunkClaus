using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Правила бесконечного заезда и вся мотивация игрока:
/// счёт с множителем (серия подарков x градус x глинтвейн), бонусы за "чуть не задел" и за дрифт,
/// задания на каждый отрезок до деревни, деревни каждые 500 м (бонус, согрев, салют), ранги, рекорд и реплики Деда.
/// Главная угроза: холод. Без подарков Дед теряет тепло и замерзает насмерть. Подарки, глинтвейн и деревни согревают.
/// Перезапуск: R или кнопка на руле, а также меню (GameMenu). Все надписи рисует WorldHud (в 3D, видно в шлеме).
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }
    /// <summary>Лучший счёт. Хранится между запусками игры.</summary>
    public static int BestScore { get; private set; }
    /// <summary>Лучшая дистанция заезда, м. На склоне стоит знак рекорда.</summary>
    public static float BestDistance { get; private set; }

    /// <summary>Очки, при которых запускается катсцена.</summary>
    public const int CutsceneScore = 300000;
    /// <summary>Срабатывает один раз за игру, когда счёт дошёл до CutsceneScore. Сюда подключается катсцена.</summary>
    public static event System.Action CutsceneRequested;

    /// <summary>Почему закончилась игра.</summary>
    public enum DeathCause { None, Cold, SleighBroken }

    private const string BestKey = "DC_Best";
    private const string BestDistanceKey = "DC_BestDist";

    public DrunkSleighController sleigh;
    public SleighInput input;
    public SlopeWorld world;

    [Header("Сложность растёт с дистанцией")]
    public float rampDistance = 6500f;
    [Tooltip("Крейсерская скорость в начале, м/с (9 = ~32 км/ч — плавный комфортный старт для 2DOF).")]
    public float startSpeed = 9f;
    [Tooltip("Крейсерская скорость в конце разгона, м/с (16.5 = ~60 км/ч).")]
    public float endSpeed = 16.5f;
    public float baseDrunkStart = 0.12f;
    public float baseDrunkEnd = 0.28f;

    [Header("Холод")]
    [Tooltip("На скольких метрах без подарков Дед замёрзнет полностью. Деревни стоят через 500 м, поэтому без подарков он гибнет примерно на 220-й метре.")]
    public float coldMeters = 200f;
    [Tooltip("Первые метры после старта и после деревни холод не действует.")]
    public float coldGraceMeters = 20f;
    [Tooltip("Тепло в секунду, которое уходит независимо от дороги (чтобы нельзя было переждать, стоя на месте).")]
    public float coldIdleDrain = 0.008f;
    public float giftWarmth = 0.15f;
    public float mugWarmth = 0.2f;
    [Tooltip("Тепло за выполненное задание на подарки (остальные задания не греют).")]
    public float missionWarmth = 0.2f;
    [Tooltip("Через сколько секунд после смерти можно перезапустить.")]
    public float restartDelay = 1.2f;

    [Header("Повреждение саней")]
    [Tooltip("Сколько прочности (от 1) снимает самый слабый удар о ёлку или пенёк.")]
    public float hitDamageMin = 0.05f;
    [Tooltip("Сколько прочности снимает самый сильный удар (на полной скорости). Примерно 10-20 ударов до поломки.")]
    public float hitDamageMax = 0.10f;

    [Header("Очки")]
    public int giftPoints = 50;
    public int nearMissPoints = 25;
    public int checkpointPoints = 500;
    public int missionPoints = 300;
    public int hitPenalty = 50;
    [Tooltip("Как близко (м от центра саней до центра ёлки) надо проехать, чтобы засчиталось 'чуть не задел'.")]
    public float nearMissDistance = 3.1f;
    [Tooltip("Сколько очков в секунду даёт дрифт, до множителя.")]
    public float driftPointsPerSecond = 30f;
    public float mugDuration = 10f;
    [Tooltip("Сколько подарков подряд нужно, чтобы поднять серию на один уровень.")]
    public int comboStep = 3;

    public int Gifts { get; private set; }
    public int Hits { get; private set; }
    public int NearMisses { get; private set; }
    public int Villages { get; private set; }
    public int Combo { get; private set; }
    public int GoldGifts { get; private set; }
    public float Distance { get; private set; }
    public float MugTimeLeft { get; private set; }
    /// <summary>Тепло Деда от 0 (замёрз) до 1.</summary>
    public float Warmth { get; private set; } = 1f;
    /// <summary>Прочность саней от 0 (сломаны, игра окончена) до 1.</summary>
    public float SleighHealth { get; private set; } = 1f;
    public DeathCause Cause { get; private set; }
    public bool CutsceneShown { get; private set; }
    public bool Dead { get; private set; }
    /// <summary>true, пока открыто меню или пауза: счёт, холод и время не идут.</summary>
    public bool Frozen { get; set; }
    public bool CanRestart => Dead && Time.time - _deadTime > restartDelay;
    public string MissionText { get; private set; } = string.Empty;
    public string MissionBonus { get; private set; } = string.Empty;

    public int Score => Mathf.RoundToInt(_score);
    public int ComboLevel => 1 + Mathf.Min(4, Combo / Mathf.Max(1, comboStep));
    public float DrunkFactor => 1f + (sleigh != null ? sleigh.drunkLevel : 0f);
    public float Multiplier => ComboLevel * DrunkFactor * (MugTimeLeft > 0f ? 2f : 1f);
    public float ToVillage => (Villages + 1) * SlopeWorld.CheckpointInterval - Distance;

    public int RankIndexNow => RankIndex(Score);
    public string RankName => RankNames[RankIndexNow];
    public string NextRankName => RankIndexNow < RankNames.Length - 1 ? RankNames[RankIndexNow + 1] : string.Empty;
    public int PointsToNextRank => RankIndexNow < RankScores.Length - 1 ? RankScores[RankIndexNow + 1] - Score : 0;
    public float RankProgress
    {
        get
        {
            int rank = RankIndexNow;
            if (rank >= RankScores.Length - 1) return 1f;
            return (float)(Score - RankScores[rank]) / (RankScores[rank + 1] - RankScores[rank]);
        }
    }

    /// <summary>Красная вспышка при ударе, 1 -> 0.</summary>
    public float FlashAmount => Mathf.Clamp01(1f - (Time.time - _flashStart) / 0.45f);

    /// <summary>Ледяная рамка по краям экрана: растёт, когда тепла мало.</summary>
    public float FrostAmount
    {
        get
        {
            if (Dead) return Cause == DeathCause.Cold ? 1f : 0f;
            float frost = Mathf.Clamp01((0.45f - Warmth) / 0.45f);
            if (Warmth < 0.2f) frost = Mathf.Clamp01(frost + 0.12f * Mathf.Sin(Time.time * 6f));
            return frost;
        }
    }

    public class HudPopup
    {
        public string text;
        public Color color;
        public float start;
        public float life;
        public int size;
    }

    public IReadOnlyList<HudPopup> Popups => _popups;

    private static readonly int[] RankScores = { 0, 1000, 3000, 7000, 15000 };
    private static readonly string[] RankNames =
    {
        "Пьяный стажёр", "Дед-новичок", "Дед Мороз", "Мороз по коже", "Легенда Нового года"
    };

    private static readonly string[] DistanceQuips =
    {
        "Дед ещё в седле!", "Ёлки в панике!", "Олени бы не угнались!", "Подарки целы, Дед тоже... почти",
        "Это не занос, это стиль!", "Кто разрешил ёлкам тут расти?", "Новый год будет! Наверное..."
    };

    private static readonly string[] HitQuips =
    {
        "Бам! Ёлка 1 : 0 Дед", "Пенёк не пропустил", "Дед целовался с деревом", "Ик... а так можно было?"
    };

    private static readonly float[] DrunkMarks = { 0.4f, 0.6f, 0.8f };
    private static readonly string[] DrunkQuips =
    {
        "Дед: ик... ёлки сегодня какие-то подвижные",
        "Дед: Я ТРЕЗВ КАК СТЁКЛЫШКО!",
        "Дед видит две дороги. Выбирай любую!"
    };

    private readonly List<HudPopup> _popups = new List<HudPopup>();
    private readonly bool[] _drunkMarkShown = new bool[3];
    private readonly Collider[] _buffer = new Collider[48];
    private readonly List<Obstacle> _tracked = new List<Obstacle>();

    private Vector3 _startPosition;
    private Quaternion _startRotation;
    private float _startS;
    private float _score;
    private int _bestAtRunStart;
    private float _bestDistanceAtRunStart;
    private bool _recordAnnounced;
    private int _lastRank;
    private int _lastQuipStep;
    private int _lastVillage;
    private bool _slipping;
    private float _nextScan;
    private float _flashStart = -10f;
    private float _runStartTime;
    private float _warmStartDistance;
    private float _deadTime;
    private bool _coldWarned50;
    private bool _coldWarned25;
    private bool _sleighWarned50;
    private bool _sleighWarned25;
    private GameObject _recordMarker;

    // Задание на отрезок до деревни.
    private int _missionsGiven;
    private int _missionKind;
    private int _missionGoal;
    private float _missionProgress;
    private float _missionStartDistance;
    private int _missionTextKey = -1;

    // ---------------------------------------------------------------- жизненный цикл

    private void Awake()
    {
        Instance = this;
        // Рекорды читаются только если включено сохранение прогресса (по умолчанию выключено).
        BestScore = GameSettings.SaveProgress ? PlayerPrefs.GetInt(BestKey, 0) : 0;
        BestDistance = GameSettings.SaveProgress ? PlayerPrefs.GetFloat(BestDistanceKey, 0f) : 0f;
        PlayerProgress.TouchDay();
        PlayerProgress.ApplySkin();
    }

    private void OnDestroy()
    {
        SaveBest();
        if (Instance == this) Instance = null;
    }

    private void OnApplicationQuit()
    {
        SaveBest();
    }

    private void Start()
    {
        _startPosition = sleigh.transform.position;
        _startRotation = sleigh.transform.rotation;
        _startS = world.SlopeS(_startPosition);
        ResetRun();
    }

    private void Update()
    {
#if UNITY_EDITOR
        // Для проверки катсцены: F9 сразу даёт 300000 очков.
        if (!Dead && !Frozen && Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame) _score = CutsceneScore;
#endif

        // Перезапуск и меню обрабатывает GameMenu.
        if (Dead || Frozen) return;

        float dt = Time.deltaTime;

        float previous = Distance;
        Distance = Mathf.Max(Distance, world.SlopeS(sleigh.transform.position) - _startS);

        // Сложность растёт с дистанцией.
        float t = Mathf.Clamp01(Distance / rampDistance);
        sleigh.maxSpeed = Mathf.Lerp(startSpeed, endSpeed, t);
        sleigh.baseDrunk = Mathf.Lerp(baseDrunkStart, baseDrunkEnd, t);

        if (MugTimeLeft > 0f)
        {
            MugTimeLeft -= dt;
            if (MugTimeLeft <= 0f)
            {
                MugTimeLeft = 0f;
                Popup("Глинтвейн закончился", new Color(1f, 0.7f, 0.4f), 1.6f, 30);
            }
        }

        // Очки за дистанцию и за дрифт: чем пьянее Дед и длиннее серия, тем больше.
        _score += (Distance - previous) * 0.25f * Multiplier;
        if (sleigh.Grounded && Mathf.Abs(sleigh.LateralSpeed) > 2f) _score += driftPointsPerSecond * Multiplier * dt;

        UpdateCold(dt, Distance - previous);
        if (Dead) return;

        UpdateSlip();
        UpdateMilestones();
        UpdateMission();
        UpdateRecordsAndDaily();

        if (Time.time >= _nextScan)
        {
            _nextScan = Time.time + 0.08f;
            ScanNearMisses();
        }

        if (!CutsceneShown && Score >= CutsceneScore) TriggerCutscene();

        if (Score > BestScore) BestScore = Score;
        if (!_recordAnnounced && _bestAtRunStart > 0 && Score > _bestAtRunStart)
        {
            _recordAnnounced = true;
            Popup("НОВЫЙ РЕКОРД!", new Color(1f, 0.85f, 0.2f), 3f, 56);
            Celebrate();
        }

        int rank = RankIndex(Score);
        if (rank > _lastRank)
        {
            _lastRank = rank;
            Popup("РАНГ: " + RankNames[rank], new Color(0.6f, 1f, 0.7f), 3.5f, 52);
            Celebrate();
        }

        _popups.RemoveAll(p => Time.time - p.start > p.life);
    }

    // ---------------------------------------------------------------- рекорд дистанции и задание дня

    private bool _distNearShown;
    private bool _distRecordShown;
    private float _nextDailyCheck;

    private void UpdateRecordsAndDaily()
    {
        if (_bestDistanceAtRunStart > 150f)
        {
            float left = _bestDistanceAtRunStart - Distance;
            if (!_distNearShown && left > 0f && left < 60f)
            {
                _distNearShown = true;
                Popup("До рекорда дистанции " + Mathf.RoundToInt(left) + " м!", new Color(1f, 0.85f, 0.4f), 2.5f, 42);
            }

            if (!_distRecordShown && left <= 0f)
            {
                _distRecordShown = true;
                Popup("РЕКОРД ДИСТАНЦИИ!", new Color(1f, 0.85f, 0.2f), 3f, 52);
                if (GameAudio.Instance != null) GameAudio.Instance.PlayGatePass();
                Celebrate();
            }
        }

        if (Time.time >= _nextDailyCheck)
        {
            _nextDailyCheck = Time.time + 0.5f;
            if (PlayerProgress.CheckDaily(this))
            {
                Popup("ЗАДАНИЕ ДНЯ ВЫПОЛНЕНО!  +" + PlayerProgress.DailyRewardXp + " опыта", new Color(0.6f, 1f, 0.7f), 4f, 40);
                Celebrate();
            }

            string achievement = PlayerProgress.CheckAchievements(this);
            if (achievement != null)
            {
                Popup("ДОСТИЖЕНИЕ: " + achievement + "  +" + PlayerProgress.AchievementXp + " опыта", new Color(1f, 0.8f, 1f), 4f, 38);
                Celebrate();
            }
        }
    }

    // ---------------------------------------------------------------- холод

    private void UpdateCold(float dt, float metersTravelled)
    {
        // Тепло уходит с каждым метром (и чуть-чуть со временем): без подарков до следующей деревни не доехать.
        if (Distance - _warmStartDistance > coldGraceMeters)
        {
            float drain = Mathf.Max(0f, metersTravelled) / Mathf.Max(50f, coldMeters) + coldIdleDrain * dt;
            Warmth = Mathf.Max(0f, Warmth - drain);
        }

        // Замёрзший Дед трясётся: сани виляют сильнее, жилет даёт зябкую дрожь.
        if (Warmth < 0.35f && VestHaptics.Instance != null)
        {
            VestHaptics.Instance.ColdShiver(Mathf.Clamp01((0.35f - Warmth) / 0.35f));
        }

        if (Warmth < 0.3f) sleigh.baseDrunk += (0.3f - Warmth) * 0.5f;

        if (Warmth < 0.5f && !_coldWarned50)
        {
            _coldWarned50 = true;
            Popup("Дед дрожит! Подарки согревают!", new Color(0.6f, 0.85f, 1f), 3f, 38);
        }

        if (Warmth < 0.25f && !_coldWarned25)
        {
            _coldWarned25 = true;
            Popup("ХОЛОДНО! ДЕД ЗАМЕРЗАЕТ!", new Color(0.55f, 0.8f, 1f), 3.2f, 52);
        }

        if (Warmth > 0.6f)
        {
            _coldWarned50 = false;
            _coldWarned25 = false;
        }

        if (Warmth <= 0f) Die();
    }

    /// <summary>
    /// Катсцена (см. Cutscene.cs) запускается событием CutsceneRequested, когда счёт дошёл до CutsceneScore.
    /// Когда Лиза опишет сцену, она подключается к событию (или сюда): game.Frozen = true останавливает игру на время ролика.
    /// </summary>
    private void TriggerCutscene()
    {
        CutsceneShown = true;
        CutsceneRequested?.Invoke();
    }

    private void AddWarmth(float amount)
    {
        Warmth = Mathf.Clamp01(Warmth + amount);
    }

    private void Die(DeathCause cause = DeathCause.Cold)
    {
        if (Dead) return;

        Dead = true;
        Cause = cause;
        _deadTime = Time.time;
        if (cause == DeathCause.Cold) Warmth = 0f;
        else SleighHealth = 0f;
        sleigh.controlEnabled = false;
        _popups.Clear();
        bool newRecord = Score > 0 && Score > _bestAtRunStart;
        if (Score > BestScore) BestScore = Score;
        PlayerProgress.OnRunEnd(this, newRecord, _bestDistanceAtRunStart);
        SaveBest();
        if (GameAudio.Instance != null) GameAudio.Instance.PlayGameOver();
        if (VestHaptics.Instance != null)
        {
            if (cause == DeathCause.Cold) VestHaptics.Instance.Freeze();
            else if (cause == DeathCause.SleighBroken) VestHaptics.Instance.SleighBroken();
        }
    }

    // ---------------------------------------------------------------- события

    /// <summary>Вызывается подарком или кружкой при подборе.</summary>
    public void RegisterPickup(PickupKind kind, Vector3 position)
    {
        if (Dead) return;

        if (kind == PickupKind.Mug)
        {
            MugTimeLeft = mugDuration;
            AddWarmth(mugWarmth);
            if (GameAudio.Instance != null) GameAudio.Instance.PlayGiftPickup(true);
            if (VestHaptics.Instance != null) VestHaptics.Instance.MulledWinePickup();
            if (SleighTelemetry.Instance != null) SleighTelemetry.Instance.TriggerBoost(0.85f);
            Popup("ГЛИНТВЕЙН! Очки x2 на " + Mathf.RoundToInt(mugDuration) + " с, и согрелся", new Color(1f, 0.6f, 0.2f), 3f, 38);
            Effects.Burst(position, new Color(1f, 0.5f, 0.1f), new Color(1f, 0.85f, 0.3f), 50);
            return;
        }

        bool gold = kind == PickupKind.GoldGift;
        if (GameAudio.Instance != null) GameAudio.Instance.PlayGiftPickup(gold);
        if (VestHaptics.Instance != null)
        {
            if (gold) VestHaptics.Instance.GoldGiftPickup();
            else VestHaptics.Instance.GiftPickup();
        }
        if (gold && SleighTelemetry.Instance != null) SleighTelemetry.Instance.TriggerBoost(1.0f);
        Gifts++;
        Combo++;
        if (gold) GoldGifts++;
        AddWarmth(gold ? 0.6f : giftWarmth);
        int points = Mathf.RoundToInt(giftPoints * Multiplier * (gold ? 6f : 1f));
        _score += points;
        if (gold)
        {
            Popup("ЗОЛОТОЙ ПОДАРОК! +" + points, new Color(1f, 0.85f, 0.2f), 3f, 44);
            Effects.Burst(position, new Color(1f, 0.8f, 0.1f), Color.white, 90);
            Celebrate();
        }
        else
        {
            Popup("+" + points, new Color(1f, 0.85f, 0.25f), 1.4f, 34);
            Effects.Burst(position, new Color(1f, 0.85f, 0.2f), Color.white, 30);
        }

        if (_missionKind == 0) _missionProgress += 1f;

        if (Combo % Mathf.Max(1, comboStep) == 0 && Combo / Mathf.Max(1, comboStep) <= 4)
        {
            Popup("СЕРИЯ x" + ComboLevel + "!", new Color(1f, 0.5f, 0.3f), 2f, 46);
        }
        else if (Combo >= 12 && Combo % 6 == 0)
        {
            Popup(Combo + " ПОДАРКОВ ПОДРЯД!", new Color(1f, 0.5f, 0.3f), 2.2f, 44);
        }
    }

    /// <summary>Вызывается санями при ударе о ёлку или пенёк.</summary>
    public void RegisterHit(Obstacle obstacle, float impactSpeed = 10f)
    {
        if (Dead) return;
        if (obstacle != null)
        {
            if (obstacle.hit) return;
            obstacle.hit = true;
        }

        Hits++;
        bool lostCombo = Combo >= comboStep;
        Combo = 0;
        _score = Mathf.Max(0f, _score - hitPenalty);
        _flashStart = Time.time;
        if (GameAudio.Instance != null) GameAudio.Instance.PlayCrash(impactSpeed);
        Popup(HitQuips[Random.Range(0, HitQuips.Length)] + (lostCombo ? "  (серия сгорела)" : ""), new Color(1f, 0.4f, 0.4f), 2f, 34);

        // Задание "без ударов" начинается заново.
        if (_missionKind == 2) _missionStartDistance = Distance;

        // Жилет bHaptics и 2DOF-платформа: удар чувствуется с той стороны, где дерево.
        Vector3 localImpact = obstacle != null ? sleigh.transform.InverseTransformPoint(obstacle.transform.position) : Vector3.forward;
        float impactStrength = Mathf.Clamp01(0.35f + impactSpeed / 20f);
        if (VestHaptics.Instance != null) VestHaptics.Instance.Hit(localImpact.x, localImpact.z, impactStrength);
        if (SleighTelemetry.Instance != null) SleighTelemetry.Instance.TriggerImpact(localImpact.x, impactStrength);

        // Повреждение саней: небольшое, сильнее при быстром ударе.
        float damage = Mathf.Lerp(hitDamageMin, hitDamageMax, Mathf.Clamp01(impactSpeed / 22f));
        SleighHealth = Mathf.Max(0f, SleighHealth - damage);
        if (SleighHealth <= 0f)
        {
            Die(DeathCause.SleighBroken);
            return;
        }

        if (SleighHealth < 0.5f && !_sleighWarned50)
        {
            _sleighWarned50 = true;
            Popup("Сани трещат! Осторожнее с ёлками", new Color(1f, 0.75f, 0.35f), 3f, 38);
        }
        else if (SleighHealth < 0.25f && !_sleighWarned25)
        {
            _sleighWarned25 = true;
            Popup("САНИ РАЗВАЛИВАЮТСЯ!", new Color(1f, 0.4f, 0.3f), 3.2f, 50);
        }
    }

    private void NearMiss(float sideX)
    {
        NearMisses++;
        Combo++;
        int points = Mathf.RoundToInt(nearMissPoints * Multiplier);
        _score += points;
        if (GameAudio.Instance != null) GameAudio.Instance.PlayNearMiss();
        if (VestHaptics.Instance != null) VestHaptics.Instance.NearMiss(sideX);
        Popup("Чуть не задел! +" + points, new Color(0.5f, 0.9f, 1f), 1.5f, 32);
        if (_missionKind == 1) _missionProgress += 1f;
    }

    private void UpdateSlip()
    {
        float lateral = Mathf.Abs(sleigh.LateralSpeed);
        if (!_slipping && lateral > 3f)
        {
            _slipping = true;
            Popup("ЗАНОС!", new Color(1f, 0.45f, 0.2f), 1.1f, 48);
        }
        else if (_slipping && lateral < 1.2f)
        {
            _slipping = false;
        }
    }

    private void UpdateMilestones()
    {
        // Реплики Деда по мере роста градуса.
        for (int i = 0; i < DrunkMarks.Length; i++)
        {
            if (sleigh.drunkLevel >= DrunkMarks[i] && !_drunkMarkShown[i])
            {
                _drunkMarkShown[i] = true;
                Popup(DrunkQuips[i], new Color(1f, 0.8f, 0.5f), 3f, 32);
            }
            else if (sleigh.drunkLevel < DrunkMarks[i] - 0.1f)
            {
                _drunkMarkShown[i] = false;
            }
        }

        // Деревни: каждые 500 м, ворота стоят на склоне.
        int village = Mathf.FloorToInt(Distance / SlopeWorld.CheckpointInterval);
        if (village > _lastVillage)
        {
            _lastVillage = village;
            Villages = village;
            int bonus = checkpointPoints * ComboLevel;
            _score += bonus;
            sleigh.AddDrunk(-0.15f);
            Warmth = 1f;
            _warmStartDistance = Distance;
            if (GameAudio.Instance != null) GameAudio.Instance.PlayGatePass();
            if (VestHaptics.Instance != null) VestHaptics.Instance.VillageGate();
            if (SleighTelemetry.Instance != null) SleighTelemetry.Instance.TriggerGatePass();
            Popup("ДЕРЕВНЯ №" + village + "! +" + bonus, new Color(0.6f, 1f, 0.6f), 3.5f, 54);
            Popup("Дед выпил чаю: согрелся и стал чуть трезвее", new Color(0.8f, 1f, 0.9f), 3f, 28);

            float gateS = _startS + village * SlopeWorld.CheckpointInterval;
            Vector3 gate = world.SlopePoint(SlopeWorld.Corridor(gateS), gateS) + world.Up * 7f;
            Effects.Burst(gate + Vector3.left * 12f, Color.red, Color.yellow);
            Effects.Burst(gate, Color.green, Color.white);
            Effects.Burst(gate + Vector3.right * 12f, new Color(0.3f, 0.5f, 1f), Color.white);

            NewMission();
            return;
        }

        // Короткие подбадривания каждые 500 м между деревнями (на нечётных 250 м).
        int step = Mathf.FloorToInt(Distance / 250f);
        if (step > _lastQuipStep)
        {
            _lastQuipStep = step;
            if (step % 2 == 1)
            {
                Popup(Mathf.RoundToInt(step * 250f) + " м! " + DistanceQuips[(step / 2) % DistanceQuips.Length], Color.white, 2.5f, 34);
            }
        }
    }

    // ---------------------------------------------------------------- задания

    /// <summary>Новое задание на следующий отрезок: подарки, пролёты вплотную или проезд без ударов.</summary>
    private void NewMission()
    {
        _missionKind = _missionsGiven % 3;
        _missionsGiven++;
        _missionProgress = 0f;
        _missionStartDistance = Distance;

        switch (_missionKind)
        {
            case 0: _missionGoal = Mathf.Min(8 + Villages * 2, 20); break;
            case 1: _missionGoal = Mathf.Min(3 + Villages, 10); break;
            default: _missionGoal = 250; break;
        }

        _missionTextKey = -1;
        RefreshMissionText();
    }

    private void UpdateMission()
    {
        if (_missionKind == 2) _missionProgress = Mathf.Max(0f, Distance - _missionStartDistance);

        if (_missionProgress >= _missionGoal)
        {
            int bonus = missionPoints * ComboLevel;
            _score += bonus;
            if (_missionKind == 0) AddWarmth(missionWarmth);
            Popup("ЗАДАНИЕ ВЫПОЛНЕНО! +" + bonus, new Color(0.7f, 1f, 0.8f), 3f, 46);
            Celebrate();
            NewMission();
            return;
        }

        RefreshMissionText();
    }

    private void RefreshMissionText()
    {
        int progress = _missionKind == 2 ? Mathf.FloorToInt(_missionProgress / 5f) * 5 : Mathf.FloorToInt(_missionProgress);
        int key = _missionKind * 100000 + progress * 100 + _missionGoal + ComboLevel * 10000000;
        if (key == _missionTextKey) return;
        _missionTextKey = key;

        int bonus = missionPoints * ComboLevel;
        MissionBonus = "+" + bonus;
        switch (_missionKind)
        {
            case 0: MissionText = "Подарков: " + progress + " из " + _missionGoal; break;
            case 1: MissionText = "Впритирку к ёлкам: " + progress + " из " + _missionGoal; break;
            default: MissionText = "Без ударов: " + Mathf.Min(progress, _missionGoal) + " из " + _missionGoal + " м"; break;
        }
    }

    /// <summary>Ищет ёлки и пеньки, мимо которых сани проехали вплотную и не задели.</summary>
    private void ScanNearMisses()
    {
        Vector3 pos = sleigh.transform.position;
        Vector3 fwd = sleigh.transform.forward;
        Vector3 up = sleigh.transform.up;

        int count = Physics.OverlapSphereNonAlloc(pos, nearMissDistance + 1f, _buffer, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Obstacle obstacle = _buffer[i].GetComponentInParent<Obstacle>();
            if (obstacle == null) continue;

            float distance = Vector3.ProjectOnPlane(obstacle.transform.position - pos, up).magnitude;
            obstacle.closest = Mathf.Min(obstacle.closest, distance);
            if (!_tracked.Contains(obstacle)) _tracked.Add(obstacle);
        }

        for (int i = _tracked.Count - 1; i >= 0; i--)
        {
            Obstacle obstacle = _tracked[i];
            if (obstacle == null)
            {
                _tracked.RemoveAt(i);
                continue;
            }

            // Препятствие осталось позади: решаем, считать ли его.
            if (Vector3.Dot(obstacle.transform.position - pos, fwd) < -3f)
            {
                if (!obstacle.hit && !obstacle.awarded && obstacle.closest < nearMissDistance && sleigh.Speed > 6f)
                {
                    obstacle.awarded = true;
                    float sideX = sleigh.transform.InverseTransformPoint(obstacle.transform.position).x;
                    NearMiss(sideX);
                }

                _tracked.RemoveAt(i);
            }
        }
    }

    private void Celebrate()
    {
        if (VestHaptics.Instance != null) VestHaptics.Instance.Celebration();
        Vector3 center = sleigh.transform.position + sleigh.transform.forward * 28f + Vector3.up * 8f;
        Effects.Burst(center + Vector3.left * 6f, Color.red, Color.yellow);
        Effects.Burst(center + Vector3.right * 6f, new Color(0.3f, 0.6f, 1f), Color.white);
    }

    private void Popup(string text, Color color, float life, int size)
    {
        _popups.Insert(0, new HudPopup { text = text, color = color, start = Time.time, life = life, size = size });
        if (_popups.Count > 5) _popups.RemoveAt(_popups.Count - 1);
    }

    private static int RankIndex(int score)
    {
        int rank = 0;
        for (int i = 0; i < RankScores.Length; i++)
        {
            if (score >= RankScores[i]) rank = i;
        }

        return rank;
    }

    private void SaveBest()
    {
        // Без сохранения прогресса рекорды живут только в одной игре и на диск не пишутся.
        if (!GameSettings.SaveProgress) return;

        bool changed = false;
        if (BestScore > PlayerPrefs.GetInt(BestKey, 0))
        {
            PlayerPrefs.SetInt(BestKey, BestScore);
            changed = true;
        }

        if (Distance > BestDistance)
        {
            BestDistance = Distance;
            PlayerPrefs.SetFloat(BestDistanceKey, BestDistance);
            changed = true;
        }

        if (changed) PlayerPrefs.Save();
    }

    // ---------------------------------------------------------------- знак рекорда на склоне

    /// <summary>Арка с надписью стоит там, докуда ты доехал в лучшем заезде: есть что догонять.</summary>
    private void BuildRecordMarker()
    {
        if (_recordMarker != null) Destroy(_recordMarker);
        _recordMarker = null;
        if (_bestDistanceAtRunStart < 120f) return;

        float s = _startS + _bestDistanceAtRunStart;
        float x = SlopeWorld.Corridor(s);

        _recordMarker = new GameObject("RecordMarker");
        _recordMarker.transform.SetPositionAndRotation(world.SlopePoint(x, s), world.Rotation);
        Transform t = _recordMarker.transform;

        Material gold = SlopeWorld.MakeGlowMaterial(new Color(1f, 0.8f, 0.2f));
        Material red = SlopeWorld.MakeMaterial(new Color(0.85f, 0.1f, 0.1f), 0.3f);
        SlopeWorld.AddPart("PostL", PrimitiveType.Cube, t, new Vector3(-8f, 4f, 0f), new Vector3(0.7f, 8f, 0.7f), red);
        SlopeWorld.AddPart("PostR", PrimitiveType.Cube, t, new Vector3(8f, 4f, 0f), new Vector3(0.7f, 8f, 0.7f), red);
        SlopeWorld.AddPart("Banner", PrimitiveType.Cube, t, new Vector3(0f, 8f, 0f), new Vector3(17f, 2.4f, 0.4f), gold);

        TextMesh label = WorldHud.MakeText(t, "RecordText", new Vector3(0f, 8f, 0.35f), 1.0f, new Color(0.35f, 0.05f, 0.05f), TextAnchor.MiddleCenter, false);
        label.text = "ТВОЙ РЕКОРД  " + Mathf.RoundToInt(_bestDistanceAtRunStart) + " м";
    }

    // ---------------------------------------------------------------- перезапуск

    public void Restart()
    {
        SaveBest();
        world.ResetWorld();
        ResetRun();
    }

    private void ResetRun()
    {
        Gifts = 0;
        GoldGifts = 0;
        PlayerProgress.BeginRun();
        Hits = 0;
        NearMisses = 0;
        Villages = 0;
        Combo = 0;
        Distance = 0f;
        MugTimeLeft = 0f;
        Warmth = 1f;
        SleighHealth = 1f;
        Cause = DeathCause.None;
        CutsceneShown = false;
        _sleighWarned50 = false;
        _sleighWarned25 = false;
        Dead = false;
        _score = 0f;
        if (!GameSettings.SaveProgress)
        {
            // Игра началась с начала: никаких рекордов с прошлых заездов.
            BestScore = 0;
            BestDistance = 0f;
        }

        _bestAtRunStart = BestScore;
        _bestDistanceAtRunStart = BestDistance;
        _recordAnnounced = false;
        _distNearShown = false;
        _distRecordShown = false;
        _lastRank = 0;
        _lastQuipStep = 0;
        _lastVillage = 0;
        _slipping = false;
        _coldWarned50 = false;
        _coldWarned25 = false;
        _runStartTime = Time.time;
        _warmStartDistance = 0f;
        _tracked.Clear();
        _popups.Clear();
        for (int i = 0; i < _drunkMarkShown.Length; i++) _drunkMarkShown[i] = false;

        sleigh.maxSpeed = startSpeed;
        sleigh.baseDrunk = baseDrunkStart;
        sleigh.ResetTo(_startPosition, _startRotation);
        sleigh.drunkLevel = baseDrunkStart;
        if (SleighTelemetry.Instance != null) SleighTelemetry.Instance.ResetTelemetry();
        if (VestHaptics.Instance != null) VestHaptics.Instance.StopAll();

        _missionsGiven = 0;
        NewMission();
        BuildRecordMarker();

        Popup("Собирай подарки: они согревают!", new Color(1f, 0.9f, 0.5f), 4f, 38);
        Popup("Без подарков Дед замёрзнет до деревни", new Color(0.55f, 0.8f, 1f), 4f, 30);
    }
}
