using UnityEngine;

/// <summary>
/// Пьяная физика саней.
/// Сани сами набирают скорость до "крейсерской" и едут вниз по склону, игрок только рулит.
/// Занос получается так: скорость раскладывается на "вдоль саней" и "вбок", а боковая часть гасится
/// не сразу, поэтому после поворота сани ещё скользят. Чем выше "градус", тем больше руль запаздывает,
/// виляет сам и тем слабее сцепление.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class DrunkSleighController : MonoBehaviour
{
    [Header("Ссылки")]
    public SleighInput input;
    [Tooltip("Дочерний объект, который наклоняется (крен). Камера и модель сидят внутри него.")]
    public Transform seat;

    [Header("Скорость")]
    [Tooltip("Крейсерская скорость, м/с. Её ставит GameManager и увеличивает с дистанцией.")]
    public float maxSpeed = 12f;
    [Tooltip("Как плавно сани разгоняются до крейсерской скорости, м/с за секунду.")]
    public float pushAcceleration = 1.5f;
    [Tooltip("Как плавно гасится лишняя скорость, м/с за секунду.")]
    public float brakeDeceleration = 3.0f;
    [Tooltip("Начальная скорость при старте (0 = абсолютно плавный разгон с места без рывка).")]
    public float launchSpeed = 0f;

    [Header("Руление и занос")]
    [Tooltip("Скорость поворота при полностью вывернутом руле, град/с.")]
    public float maxYawRate = 80f;
    [Tooltip("Отзывчивость руля (чем больше — тем послушнее сани слушаются руль).")]
    public float steerResponse = 15f;
    [Tooltip("Боковое сцепление (чем больше — тем послушнее траектория и меньше неконтролируемый снос).")]
    public float lateralGrip = 6.2f;
    [Tooltip("Сани сами плавно выравниваются носом вниз по склону, когда руль в центре, град/с.")]
    public float downhillAlign = 14f;
    [Tooltip("Насколько сани могут повернуться от направления вниз по склону, град.")]
    public float maxHeadingOffset = 68f;
    [Tooltip("Наклон корпуса в повороте, град (мягкий для комфорта на 2DOF и в VR).")]
    public float maxLean = 2.8f;
    [Tooltip("Как плавно корпус подстраивается под наклон склона (1/с).")]
    public float groundFollow = 6f;

    [Header("Пьяность (0..1)")]
    [Range(0f, 1f)] public float drunkLevel = 0.15f;
    [Tooltip("Уровень, к которому градус возвращается сам.")]
    [Range(0f, 1f)] public float baseDrunk = 0.15f;
    [Tooltip("Как быстро градус возвращается к базовому, в единицах в секунду.")]
    public float drunkDecay = 0.025f;
    [Tooltip("На сколько растёт градус за каждый подобранный подарок.")]
    public float drunkPerGift = 0.035f;
    public float wobbleSpeed = 0.5f;
    [Tooltip("Насколько слегка Дед сам виляет рулём (мягко, чтобы не мешать рулению).")]
    public float wobbleSteer = 0.06f;
    [Tooltip("Сила лёгких случайных подталкиваний вбок, м/с.")]
    public float shoveStrength = 0.28f;

    [Header("Педали (отчётливый газ и тормоз)")]
    [Tooltip("Во сколько раз увеличивается целевая скорость при полностью нажатой педали газа.")]
    public float throttleSpeedMultiplier = 1.55f;
    [Tooltip("До какой доли крейсерской скорости можно замедлиться педалью тормоза.")]
    public float brakeMinSpeedFraction = 0.12f;
    [Tooltip("Дополнительное ускорение при нажатом газе, м/с^2.")]
    public float throttleAccelBonus = 4.5f;
    [Tooltip("Торможение при нажатой педали тормоза, м/с^2.")]
    public float brakePedalDecel = 11.0f;

    [Header("Состояние")]
    public bool controlEnabled = true;

    public Rigidbody Body { get; private set; }
    public float Speed => Body.linearVelocity.magnitude;
    /// <summary>Скорость рыскания, град/с (вправо — плюс).</summary>
    public float YawRateDeg { get; private set; }
    public float Steer { get; private set; }
    /// <summary>Текущее нажатие педали газа (0..1).</summary>
    public float ThrottleInput { get; private set; }
    /// <summary>Текущее нажатие педали тормоза (0..1).</summary>
    public float BrakeInput { get; private set; }
    /// <summary>Боковая скорость (вправо — плюс). Чем больше, тем сильнее занос.</summary>
    public float LateralSpeed { get; private set; }
    public bool Grounded => _grounded;

    private readonly RaycastHit[] _hits = new RaycastHit[8];
    private Vector3 _groundNormal = Vector3.up;
    private bool _grounded;
    private float _headingYaw;
    private float _downhillYaw;
    private bool _frozen;
    private Vector3 _savedVelocity;
    private Obstacle _pushObstacle;
    private float _pushSide = 1f;
    private float _lean;
    private float _nextShove;

    private void Awake()
    {
        Body = GetComponent<Rigidbody>();
        Body.constraints = RigidbodyConstraints.FreezeRotation;
        Body.interpolation = RigidbodyInterpolation.Interpolate;
        Body.collisionDetectionMode = CollisionDetectionMode.Continuous;
        _headingYaw = transform.eulerAngles.y;
        _downhillYaw = _headingYaw;
    }

    /// <summary>Заморозка для меню и паузы: сани стоят на месте, при снятии продолжают с той же скоростью.</summary>
    public bool Frozen => _frozen;

    public void SetFrozen(bool frozen)
    {
        if (frozen == _frozen || Body == null) return;
        _frozen = frozen;

        if (frozen)
        {
            _savedVelocity = Body.linearVelocity;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            Body.isKinematic = true;
            YawRateDeg = 0f;
            LateralSpeed = 0f;
            Steer = 0f;
            ThrottleInput = 0f;
            BrakeInput = 0f;
            _lean = 0f;
            if (seat != null) seat.localRotation = Quaternion.identity;
        }
        else
        {
            Body.isKinematic = false;
            Body.linearVelocity = _savedVelocity;
            _savedVelocity = Vector3.zero;
        }
    }

    private void FixedUpdate()
    {
        if (_frozen) return;

        float dt = Time.fixedDeltaTime;
        UpdateGround();
        Vector3 up = _groundNormal;

        drunkLevel = Mathf.MoveTowards(drunkLevel, baseDrunk, drunkDecay * dt);

        // 1. Послушный руль с минимальной задержкой и очень лёгким пьяным покачиванием.
        float wanted = controlEnabled && input != null ? Mathf.Clamp(input.Steering, -1f, 1f) : 0f;
        float wobble = 0f;
        if (controlEnabled)
        {
            // Когда игрок активно держит руль, пьяное виляние ослабевает, чтобы руль слушался чётко.
            float playerControl = 1f - Mathf.Clamp01(Mathf.Abs(wanted) * 1.2f) * 0.7f;
            wobble = (Mathf.PerlinNoise(Time.time * wobbleSpeed, 11.3f) * 2f - 1f) * drunkLevel * wobbleSteer * playerControl;
        }

        float response = steerResponse * (1f - 0.12f * drunkLevel);
        float target = Mathf.Clamp(wanted + wobble, -1.05f, 1.05f);
        Steer += (target - Steer) * (1f - Mathf.Exp(-response * dt));

        // 2. Поворот носа саней. Чёткий отклик даже на умеренной скорости.
        Vector3 fwd = Vector3.ProjectOnPlane(Quaternion.Euler(0f, _headingYaw, 0f) * Vector3.forward, up).normalized;
        Vector3 velocity = Body.linearVelocity;
        float speedFactor = Mathf.Max(0.6f, Mathf.Clamp01(Mathf.Abs(Vector3.Dot(velocity, fwd)) / 5f));

        float sensScale = Mathf.Lerp(0.65f, 1.45f, Mathf.InverseLerp(0.3f, 2.0f, GameSettings.SteerSensitivity));
        YawRateDeg = Steer * maxYawRate * sensScale * speedFactor;
        _headingYaw += YawRateDeg * dt;

        // Полозья тянут сани носом вниз по склону: без руля они плавно выравниваются, а боком не развернуться.
        if (controlEnabled)
        {
            float align = downhillAlign * speedFactor * (1f - Mathf.Clamp01(Mathf.Abs(wanted) * 1.5f));
            _headingYaw = Mathf.MoveTowardsAngle(_headingYaw, _downhillYaw, align * dt);
        }

        float offset = Mathf.Clamp(Mathf.DeltaAngle(_downhillYaw, _headingYaw), -maxHeadingOffset, maxHeadingOffset);
        _headingYaw = _downhillYaw + offset;

        fwd = Vector3.ProjectOnPlane(Quaternion.Euler(0f, _headingYaw, 0f) * Vector3.forward, up).normalized;
        Vector3 right = Vector3.Cross(up, fwd);

        // 3. Скорость: адаптивное управление педалями (газ ускоряет, тормоз замедляет; без педалей — автоспуск).
        ThrottleInput = controlEnabled && input != null ? input.Throttle : 0f;
        BrakeInput = controlEnabled && input != null ? input.Brake : 0f;

        if (_grounded)
        {
            float vf = Vector3.Dot(velocity, fwd);
            float vr = Vector3.Dot(velocity, right);
            float vn = Vector3.Dot(velocity, up);
            LateralSpeed = vr;

            float grip = lateralGrip * (1f - 0.35f * drunkLevel);
            // При сильном торможении слегка усиливаем хватку полозьев, но в повороте занос сохраняется.
            if (BrakeInput > 0.1f) grip *= 1f + 0.35f * BrakeInput;
            vr *= Mathf.Exp(-grip * dt);

            float cruise = 0f;
            if (controlEnabled)
            {
                float throttleBoost = ThrottleInput * (throttleSpeedMultiplier - 1f);
                float brakeDrop = BrakeInput * (1f - brakeMinSpeedFraction);
                cruise = maxSpeed * Mathf.Clamp(1f + throttleBoost - brakeDrop, brakeMinSpeedFraction, throttleSpeedMultiplier);
            }

            float accelRate = pushAcceleration + ThrottleInput * throttleAccelBonus;
            float decelRate = brakeDeceleration + BrakeInput * brakePedalDecel;

            if (vf < cruise) vf = Mathf.Min(vf + accelRate * dt, cruise);
            else vf = Mathf.Max(vf - decelRate * dt, cruise);

            // Скольжение боком немного тормозит.
            vf = Mathf.Max(0f, vf - Mathf.Abs(vr) * 0.2f * dt);

            Body.linearVelocity = fwd * vf + right * vr + up * vn;

            // Тактильная отдача жилета при резком торможении и сильном заносе.
            if (controlEnabled && VestHaptics.Instance != null)
            {
                if (BrakeInput > 0.25f && vf > 5f) VestHaptics.Instance.BrakePulse(BrakeInput);
                if (Mathf.Abs(vr) > 2.4f) VestHaptics.Instance.DriftPulse(vr);
            }
        }
        else
        {
            LateralSpeed = 0f;
        }

        // 4. Случайные толчки: пьяного Деда мотает.
        if (controlEnabled && _grounded && Time.time >= _nextShove)
        {
            float push = Random.Range(-1f, 1f) * shoveStrength * drunkLevel;
            Body.AddForce(right * push, ForceMode.VelocityChange);
            _nextShove = Time.time + Random.Range(2f, 5f);
        }

        // 5. Поворот корпуса вдоль склона и лёгкий крен в повороте.
        Body.MoveRotation(Quaternion.LookRotation(fwd, up));
        if (seat != null)
        {
            float targetLean = -Steer * maxLean * speedFactor;
            _lean = Mathf.Lerp(_lean, targetLean, 1f - Mathf.Exp(-4f * dt));
            seat.localRotation = Quaternion.Euler(0f, 0f, _lean);
        }
    }

    private void UpdateGround()
    {
        Vector3 origin = Body.position + transform.up * 0.5f;
        int count = Physics.RaycastNonAlloc(origin, -transform.up, _hits, 2f, ~0, QueryTriggerInteraction.Ignore);

        float best = float.MaxValue;
        Vector3 hitNormal = _groundNormal;
        _grounded = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = _hits[i];
            if (hit.rigidbody == Body) continue;
            if (hit.distance < best)
            {
                best = hit.distance;
                hitNormal = hit.normal;
                _grounded = true;
            }
        }

        // Сглаживаем нормаль земли: на кочках корпус плавно поднимается и опускается, а не дёргается (комфорт в VR).
        if (_grounded)
        {
            _groundNormal = Vector3.Slerp(_groundNormal, hitNormal, 1f - Mathf.Exp(-groundFollow * Time.fixedDeltaTime)).normalized;
        }

        if (!_grounded)
        {
            _groundNormal = Vector3.Lerp(_groundNormal, Vector3.up, 0.1f).normalized;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        Obstacle obstacle = collision.collider.GetComponentInParent<Obstacle>();
        if (obstacle == null) return;

        // Один и тот же пенёк засчитывается один раз, даже если сани о него долго трутся.
        if (obstacle.hit)
        {
            PushAside(obstacle, 1.6f, ForceMode.VelocityChange);
            return;
        }

        float impactSpeed = Body.linearVelocity.magnitude;
        // Смягчаем гашение скорости при ударе, чтобы 2DOF-платформу не било резким стоп-краном.
        Body.linearVelocity *= Mathf.Max(0.72f, obstacle.speedMultiplier);
        PushAside(obstacle, 1.15f, ForceMode.VelocityChange);
        if (GameManager.Instance != null) GameManager.Instance.RegisterHit(obstacle, impactSpeed);
    }

    private void OnCollisionStay(Collision collision)
    {
        // Прижались к ёлке или пеньку: выталкиваем в сторону, чтобы сани не застряли.
        Obstacle obstacle = collision.collider.GetComponentInParent<Obstacle>();
        if (obstacle != null && controlEnabled) PushAside(obstacle, 5f, ForceMode.Acceleration);
    }

    /// <summary>Подталкивает сани вбок от препятствия: туда, где центр ёлки или пенька левее или правее носа.</summary>
    private void PushAside(Obstacle obstacle, float amount, ForceMode mode)
    {
        Vector3 sideDir = Vector3.Cross(_groundNormal, transform.forward);

        // Сторону выбираем один раз для каждого препятствия, иначе при ударе точно в центр сани дёргались бы туда-сюда.
        if (obstacle != _pushObstacle)
        {
            _pushObstacle = obstacle;
            float offset = Vector3.Dot(transform.position - obstacle.transform.position, sideDir);
            _pushSide = Mathf.Abs(offset) < 0.15f ? (Random.value < 0.5f ? -1f : 1f) : Mathf.Sign(offset);
        }

        Body.AddForce(sideDir * _pushSide * amount, mode);
    }

    public void AddDrunk(float amount)
    {
        drunkLevel = Mathf.Clamp01(drunkLevel + amount);
    }

    public void ResetTo(Vector3 position, Quaternion rotation)
    {
        transform.SetPositionAndRotation(position, rotation);
        Body.position = position;
        Body.rotation = rotation;
        Vector3 initialVelocity = rotation * Vector3.forward * launchSpeed;
        if (Body.isKinematic)
        {
            _savedVelocity = initialVelocity;
        }
        else
        {
            Body.linearVelocity = initialVelocity;
            Body.angularVelocity = Vector3.zero;
        }

        _headingYaw = rotation.eulerAngles.y;
        _downhillYaw = _headingYaw;
        Steer = 0f;
        ThrottleInput = 0f;
        BrakeInput = 0f;
        YawRateDeg = 0f;
        LateralSpeed = 0f;
        _lean = 0f;
        _pushObstacle = null;
        _nextShove = 0f;
        _groundNormal = rotation * Vector3.up;
        drunkLevel = baseDrunk;
        controlEnabled = true;
    }
}
