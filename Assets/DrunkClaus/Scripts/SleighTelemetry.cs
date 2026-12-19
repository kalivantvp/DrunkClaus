using UnityEngine;
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
using _2DOF;
using _4DOF;
#endif

/// <summary>
/// Ультра-плавная авторская телеметрия для мехатронной VR-платформы 2DOF (X-DOF, канал "2DOFMemoryDataGrabber").
/// Особенности настройки под реальную 2DOF-капсулу:
///   - Нулевой рывок на старте: первые 3 секунды после старта/рестарта амплитуда плавно нарастает от 0 до 100%.
///   - Мягкие пределы тангажа (±3.2°) и крена (±4.5°) + жёсткий лимит скорости наклона (8°/с).
///   - Минимальный канал surge/sway/heave (×0.08), чтобы микшер X-DOF не удваивал наклон при газе/тормозе.
///   - Живая реакция на повороты руля, мягкий газ/тормоз, лёгкое покачивание, удары и ворота деревни.
///   - Плавный возврат в горизонт (0°) в меню, на паузе и после конца заезда.
/// </summary>
public class SleighTelemetry : MonoBehaviour
{
    public static SleighTelemetry Instance { get; private set; }

    public enum PlatformMode
    {
        /// <summary>Универсальный протокол X-DOF ("2DOFMemoryDataGrabber", подходит для 2DOF и 4DOF).</summary>
        Platform2DOF_XDOF,
        /// <summary>Альтернативный legacy-отправитель из папки Plugins/2DOF.</summary>
        Platform2DOF_Legacy,
        Off
    }

    public PlatformMode mode = PlatformMode.Platform2DOF_XDOF;
    public DrunkSleighController sleigh;
    [Tooltip("Объект, чей наклон учитывается как рельеф (Seat саней).")]
    public Transform seat;

    [Header("Комфортные рабочие пределы 2DOF (градусы)")]
    public float maxPitchAngle = 8.5f;
    public float maxRollAngle = 10.5f;
    [Tooltip("Постоянная времени сглаживания, с (чем больше — тем плавнее).")]
    public float smoothing = 0.22f;
    [Tooltip("Максимальная скорость наклона капсулы, град/с (защита от рывков).")]
    public float maxDegreesPerSecond = 18.0f;
    [Tooltip("Сколько секунд после старта заезда платформа плавно выходит на рабочий режим.")]
    public float startSoftFadeSeconds = 2.0f;
    [Tooltip("Крутизна склона, град. Вычитается, чтобы на старте капсула не клевала носом.")]
    public float slopeAngleDeg;
    [Range(0f, 1f)] public float slopeTiltShare = 0.0f;

    [Header("Ощущения на платформе (2DOF)")]
    [Tooltip("Тангаж от продольного ускорения/торможения (град на м/с^2).")]
    public float pitchPerLongitudinalAccel = 0.35f;
    [Tooltip("Наклон вперёд при нажатии педали тормоза (град).")]
    public float brakePitchBonus = 4.2f;
    [Tooltip("Наклон назад при нажатии педали газа (град).")]
    public float throttlePitchBonus = 3.0f;
    [Tooltip("Крен от поворота руля (град при полном руле).")]
    public float rollPerSteer = 6.8f;
    [Tooltip("Центробежный крен от бокового скольжения (град на м/с).")]
    public float rollPerDrift = 0.65f;
    [Tooltip("Амплитуда снежной дороги (град).")]
    public float snowTurbulenceDeg = 0.45f;
    [Tooltip("Амплитуда «пьяного покачивания» (град при drunkLevel = 1).")]
    public float drunkSwayDeg = 1.2f;
    [Tooltip("Масштаб линейных ускорений (surge/sway/heave) для X-DOF.")]
    public float linearAccelScale = 0.45f;

    public bool logToConsole;

    public float CurrentPitch { get; private set; }
    public float CurrentRoll { get; private set; }

    private float _startElapsed;
    private bool _wasFrozen = true;

    private float _impactTimer;
    private const float ImpactDuration = 0.45f;
    private float _impactSide;
    private float _impactStrength;

    private float _boostTimer;
    private float _boostStrength;

    private float _gateTimer;

#if UNITY_EDITOR || UNITY_STANDALONE_WIN
    private MotionTelemetrySender _senderXdof;
    private SendingData _senderLegacy;
#endif

    private Vector3 _lastVelocity;
    private Vector3 _accel;
    private float _yawRate;
    private float _heave;
    private float _smoothPitch;
    private float _smoothRoll;

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- события для 2DOF

    /// <summary>Мягкий толчок при столкновении с ёлкой или пеньком (без жёсткой тряски).</summary>
    public void TriggerImpact(float sideX, float intensity01)
    {
        _impactStrength = Mathf.Clamp01(intensity01);
        _impactSide = Mathf.Clamp(sideX, -1.5f, 1.5f);
        _impactTimer = ImpactDuration;
    }

    /// <summary>Деликатное откидывание назад при подборе глинтвейна или золотого подарка.</summary>
    public void TriggerBoost(float strength01 = 0.8f)
    {
        _boostStrength = Mathf.Clamp01(strength01);
        _boostTimer = 0.7f;
    }

    /// <summary>Мягкая праздничная волна при проезде ворот деревни.</summary>
    public void TriggerGatePass()
    {
        _gateTimer = 0.85f;
    }

    /// <summary>Сбрасывает историю скоростей и запускает 3-секундный плавный старт без рывка.</summary>
    public void ResetTelemetry()
    {
        _lastVelocity = sleigh != null && sleigh.Body != null ? sleigh.Body.linearVelocity : Vector3.zero;
        _accel = Vector3.zero;
        _yawRate = 0f;
        _heave = 0f;
        _impactTimer = 0f;
        _boostTimer = 0f;
        _gateTimer = 0f;
        _startElapsed = 0f;
    }

    // ---------------------------------------------------------------- жизненный цикл

    private void OnEnable()
    {
        if (sleigh != null && sleigh.Body != null) _lastVelocity = sleigh.Body.linearVelocity;
        _startElapsed = 0f;

#if UNITY_EDITOR || UNITY_STANDALONE_WIN
        if (mode == PlatformMode.Platform2DOF_XDOF)
        {
            _senderXdof = new MotionTelemetrySender();
            _senderXdof.Start();
        }
        else if (mode == PlatformMode.Platform2DOF_Legacy)
        {
            _senderLegacy = new SendingData();
            _senderLegacy.SendingStart();
        }
#endif
    }

    private void OnDisable()
    {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
        if (_senderXdof != null)
        {
            _senderXdof.Stop();
            _senderXdof = null;
        }

        if (_senderLegacy != null)
        {
            _senderLegacy.ObjectTelemetryData.Reset();
            _senderLegacy.SendingStop();
            _senderLegacy = null;
        }
#endif
    }

    private void FixedUpdate()
    {
        if (sleigh == null || seat == null) return;

        float dt = Time.fixedDeltaTime;
        float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.08f, smoothing));
        float maxStep = maxDegreesPerSecond * dt;

        // В меню / паузе / после конца заезда плавно выравниваем капсулу в горизонт.
        bool deadAndSettled = GameManager.Instance != null && GameManager.Instance.Dead && _impactTimer <= 0f;
        if (sleigh.Frozen || deadAndSettled)
        {
            _wasFrozen = true;
            _smoothPitch = Mathf.MoveTowards(_smoothPitch, 0f, maxStep * 0.6f);
            _smoothRoll = Mathf.MoveTowards(_smoothRoll, 0f, maxStep * 0.6f);
            _accel = Vector3.Lerp(_accel, Vector3.zero, k);
            _yawRate = Mathf.Lerp(_yawRate, 0f, k);
            _heave = Mathf.Lerp(_heave, 0f, k);
            _lastVelocity = sleigh.Body != null ? sleigh.Body.linearVelocity : Vector3.zero;
            Send(_smoothPitch, _smoothRoll, 0f, 0f, 0f, 0f, Vector3.zero);
            return;
        }

        // При выходе из меню/паузы сбрасываем дельту скорости и включаем плавное нарастание амплитуды.
        if (_wasFrozen)
        {
            _wasFrozen = false;
            _lastVelocity = sleigh.Body.linearVelocity;
            _accel = Vector3.zero;
            _startElapsed = 0f;
        }

        _startElapsed += dt;
        float startFade = startSoftFadeSeconds > 0.01f
            ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_startElapsed / startSoftFadeSeconds))
            : 1f;

        // 1. Сильно сглаженное ускорение в осях саней.
        Vector3 velocity = sleigh.Body.linearVelocity;
        Vector3 rawAccel = Vector3.ClampMagnitude(sleigh.transform.InverseTransformDirection((velocity - _lastVelocity) / dt), 6f);
        _lastVelocity = velocity;
        _accel = Vector3.Lerp(_accel, rawAccel, k);
        _heave = Mathf.Lerp(_heave, Mathf.Clamp(rawAccel.y, -2.5f, 2.5f), k);
        _yawRate = Mathf.Lerp(_yawRate, sleigh.YawRateDeg * 0.3f, k);

        float bumpScale = GameSettings.BumpStrength;

        // 2. Рельеф кочек (масштабируется настройкой «Сила кочек», без постоянного наклона на старте).
        Vector3 euler = seat.eulerAngles;
        float terrainPitch = Mathf.Clamp((Mathf.DeltaAngle(0f, euler.x) - slopeAngleDeg * (1f - slopeTiltShare)) * 0.25f * bumpScale, -4.0f, 4.0f);
        float terrainRoll = Mathf.Clamp(Mathf.DeltaAngle(0f, euler.z) * 0.30f * bumpScale, -4.5f, 4.5f);

        // 3. Тангаж (Pitch): откидывание на газе, наклон вперёд при тормозе.
        float speed01 = Mathf.Clamp01(sleigh.Speed / 16f);
        float accelPitch = Mathf.Clamp(-_accel.z * pitchPerLongitudinalAccel, -3.0f, 3.0f);
        float pedalPitch = -sleigh.ThrottleInput * throttlePitchBonus + sleigh.BrakeInput * brakePitchBonus * (0.3f + 0.7f * speed01);

        // 4. Крен (Roll): отчётливый плавный наклон при рулении.
        float steerRoll = -sleigh.Steer * rollPerSteer * (0.35f + 0.65f * speed01);
        float driftRoll = Mathf.Clamp(-sleigh.LateralSpeed * rollPerDrift, -3.5f, 3.5f);

        // 5. Снежная дорога (кочки) и покачивание — масштабируются настройкой «Сила кочек».
        float time = Time.time;
        float turbPitch = (Mathf.PerlinNoise(time * 1.6f, 1.7f) * 2f - 1f) * snowTurbulenceDeg * bumpScale * speed01;
        float turbRoll = (Mathf.PerlinNoise(time * 1.5f, 9.3f) * 2f - 1f) * snowTurbulenceDeg * bumpScale * speed01;
        float sway = Mathf.Sin(time * 1.05f) * drunkSwayDeg * bumpScale * sleigh.drunkLevel * speed01;

        // 6. Мягкие игровые импульсы (одна спокойная волна).
        float eventPitch = 0f;
        float eventRoll = 0f;

        if (_impactTimer > 0f)
        {
            _impactTimer = Mathf.Max(0f, _impactTimer - dt);
            float p = _impactTimer / ImpactDuration;
            float wave = Mathf.Sin(p * Mathf.PI);
            float impactMult = Mathf.Lerp(0.35f, 1.4f, Mathf.Clamp01(bumpScale * 0.65f));
            eventPitch += 3.5f * wave * _impactStrength * impactMult;
            eventRoll += -Mathf.Sign(_impactSide == 0f ? 1f : _impactSide) * 4.5f * wave * _impactStrength * impactMult;
        }

        if (_boostTimer > 0f)
        {
            _boostTimer = Mathf.Max(0f, _boostTimer - dt);
            float b = Mathf.Sin((_boostTimer / 0.7f) * Mathf.PI);
            eventPitch -= 2.2f * b * _boostStrength;
        }

        if (_gateTimer > 0f)
        {
            _gateTimer = Mathf.Max(0f, _gateTimer - dt);
            float g = _gateTimer / 0.85f;
            eventPitch += Mathf.Sin(g * Mathf.PI) * 1.8f;
            eventRoll += Mathf.Sin(g * Mathf.PI * 2f) * 2.0f * g;
        }

        float targetPitch = Mathf.Clamp((terrainPitch + accelPitch + pedalPitch + turbPitch + eventPitch) * startFade, -maxPitchAngle, maxPitchAngle);
        float targetRoll = Mathf.Clamp((terrainRoll + steerRoll + driftRoll + turbRoll + sway + eventRoll) * startFade, -maxRollAngle, maxRollAngle);

        float nextPitch = Mathf.Lerp(_smoothPitch, targetPitch, k);
        float nextRoll = Mathf.Lerp(_smoothRoll, targetRoll, k);
        _smoothPitch = Mathf.MoveTowards(_smoothPitch, nextPitch, maxStep);
        _smoothRoll = Mathf.MoveTowards(_smoothRoll, nextRoll, maxStep);

        Send(
            _smoothPitch,
            _smoothRoll,
            _yawRate * startFade,
            Mathf.Clamp(_accel.z * linearAccelScale * startFade, -4.0f, 4.0f),
            Mathf.Clamp(_accel.x * linearAccelScale * startFade, -4.0f, 4.0f),
            Mathf.Clamp(_heave * linearAccelScale * bumpScale * startFade, -4.0f, 4.0f),
            velocity * 0.5f * startFade);
    }

    private void Send(float pitch, float roll, float yawRate, float surge, float swayAccel, float heave, Vector3 velocity)
    {
        CurrentPitch = pitch;
        CurrentRoll = roll;

#if UNITY_EDITOR || UNITY_STANDALONE_WIN
        if (_senderXdof != null)
        {
            _senderXdof.Data.Set(pitch, roll, yawRate, surge, swayAccel, heave);
            if (logToConsole) Debug.Log(_senderXdof.Data.ToString());
        }
        else if (_senderLegacy != null)
        {
            float yaw = seat != null ? Mathf.DeltaAngle(0f, seat.eulerAngles.y) : 0f;
            _senderLegacy.ObjectTelemetryData.Angles = new Vector3(pitch, yaw, roll);
            _senderLegacy.ObjectTelemetryData.Velocity = velocity;
            if (logToConsole) Debug.Log(_senderLegacy.ObjectTelemetryData.ToString());
        }
#endif
    }
}
