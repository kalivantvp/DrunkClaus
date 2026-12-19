using LogitechG29.Sample.Input;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Управление санями: руль и педали Logitech G29 (плагин LogitechG29) или клавиатура WASD / стрелки.
/// Руль (A/D) отвечает за повороты, педаль газа (W / стрелка вверх) ускоряет спуск,
/// педаль тормоза (S / стрелка вниз / пробел) притормаживает сани; без нажатия педалей сани сами едут по склону.
/// Для меню: W/S и стрелки вверх/вниз, A/D и стрелки влево/вправо (или поворот руля) меняют значение,
/// Enter, пробел или крестик на руле выбирают, Esc или круг на руле назад, Esc/P/Options на руле: пауза.
/// </summary>
public class SleighInput : MonoBehaviour
{
    [Header("Руль и педали Logitech G29")]
    [Tooltip("Оставь пустым: ридер создастся сам. Можно подставить свой InputControllerReader.")]
    [SerializeField] private InputControllerReader wheelReader;
    [Tooltip("Чувствительность руля (для 900-градусного G29 значение ~2.7 даёт послушный поворот без выкручивания на два оборота).")]
    [SerializeField] private float wheelSensitivity = 2.7f;
    [SerializeField] private float wheelDeadzone = 0.01f;
    [SerializeField] private float pedalDeadzone = 0.06f;
    [SerializeField] private bool invertWheel;

    [Header("Клавиатура")]
    [Tooltip("Как быстро клавиатурный руль доворачивается до упора, 1/с.")]
    [SerializeField] private float keyboardTurnSpeed = 4.2f;
    [Tooltip("Как быстро руль возвращается в центр, 1/с.")]
    [SerializeField] private float keyboardReturnSpeed = 7.5f;

    private bool _createdReader;
    private bool _cameraButtonWasDown;
    private float _keyboardSteer;
    private float _keyboardThrottle;
    private float _keyboardBrake;
    private bool _wheelThrottleActive;
    private bool _wheelBrakeActive;
    private float _wheelThrottleTarget;
    private float _wheelBrakeTarget;
    private float _wheelThrottleSmooth;
    private float _wheelBrakeSmooth;
    private bool _throttleHasRest;
    private float _throttleRest;
    private bool _brakeHasRest;
    private float _brakeRest;

    // Меню: нажатия считаются один раз за кадр (по фронту), поэтому читает их только GameMenu.
    private bool _menuConfirmWas, _menuBackWas, _pauseWas;
    private int _menuVerticalWas, _menuHorizontalWas;

    /// <summary>Поворот руля от -1 (влево) до +1 (вправо). Послушный отклик с мягкой точностью около центра.</summary>
    public float Steering
    {
        get
        {
            float sens = GameSettings.SteerSensitivity;
            if (Mathf.Abs(_keyboardSteer) > 0.001f) return Mathf.Clamp(_keyboardSteer * sens, -1f, 1f);

            float wheel = wheelReader != null ? wheelReader.Steering : 0f;
            if (invertWheel) wheel = -wheel;
            float abs = Mathf.Abs(wheel);
            if (abs < wheelDeadzone) return 0f;

            float scaled = Mathf.Clamp01((abs - wheelDeadzone) / (1f - wheelDeadzone) * wheelSensitivity * sens);
            // Лёгкая нелинейность для точности в центре и уверенного руления на углах 45–135°.
            float curved = Mathf.Pow(scaled, 0.92f);
            return Mathf.Sign(wheel) * curved;
        }
    }

    /// <summary>Педаль газа (0..1, сглаженная): педаль Logitech G29 или W / стрелка вверх.</summary>
    public float Throttle => Mathf.Max(_keyboardThrottle, _wheelThrottleActive ? _wheelThrottleSmooth : 0f);

    /// <summary>Педаль тормоза (0..1, сглаженная): педаль Logitech G29 или S / стрелка вниз / пробел.</summary>
    public float Brake => Mathf.Max(_keyboardBrake, _wheelBrakeActive ? _wheelBrakeSmooth : 0f);

    private void OnEnable()
    {
        if (wheelReader == null)
        {
            wheelReader = ScriptableObject.CreateInstance<InputControllerReader>();
            _createdReader = true;
        }

        if (wheelReader != null)
        {
            wheelReader.ThrottleCallback += OnWheelThrottle;
            wheelReader.BrakeCallback += OnWheelBrake;
        }
    }

    private void OnDisable()
    {
        if (wheelReader != null)
        {
            wheelReader.ThrottleCallback -= OnWheelThrottle;
            wheelReader.BrakeCallback -= OnWheelBrake;
        }

        if (_createdReader && wheelReader != null)
        {
            Destroy(wheelReader);
            wheelReader = null;
            _createdReader = false;
        }
    }

    private void OnWheelThrottle(float raw)
    {
        _wheelThrottleActive = true;
        _wheelThrottleTarget = NormalizePedal(raw, ref _throttleHasRest, ref _throttleRest);
    }

    private void OnWheelBrake(float raw)
    {
        _wheelBrakeActive = true;
        _wheelBrakeTarget = NormalizePedal(raw, ref _brakeHasRest, ref _brakeRest);
    }

    /// <summary>
    /// Автоматически нормализует педаль в [0..1] независимо от драйвера руля:
    /// [-1..+1] (G29 по умолчанию), [+1..-1] (инверт) или [0..1].
    /// </summary>
    private float NormalizePedal(float raw, ref bool hasRest, ref float rest)
    {
        if (!hasRest)
        {
            hasRest = true;
            rest = raw;
        }

        float norm;
        if (rest < -0.45f)
            norm = Mathf.InverseLerp(rest, 1f, raw);
        else if (rest > 0.45f)
            norm = Mathf.InverseLerp(rest, -1f, raw);
        else
            norm = Mathf.Clamp01(Mathf.Abs(raw - rest));

        return norm < pedalDeadzone ? 0f : Mathf.InverseLerp(pedalDeadzone, 1f, norm);
    }

    private void Update()
    {
        // Если колбэк педалей ещё не приходил, опрашиваем напрямую свойства wheelReader (поддержка всех версий драйвера G29).
        if (wheelReader != null)
        {
            if (!_wheelThrottleActive && Mathf.Abs(wheelReader.Throttle) > 0.001f) OnWheelThrottle(wheelReader.Throttle);
            else if (_wheelThrottleActive) _wheelThrottleTarget = NormalizePedal(wheelReader.Throttle, ref _throttleHasRest, ref _throttleRest);

            if (!_wheelBrakeActive && Mathf.Abs(wheelReader.Brake) > 0.001f) OnWheelBrake(wheelReader.Brake);
            else if (_wheelBrakeActive) _wheelBrakeTarget = NormalizePedal(wheelReader.Brake, ref _brakeHasRest, ref _brakeRest);
        }

        // Резерв на случай обычного геймпада / курков (если руль видится как Gamepad).
        var pad = Gamepad.current;
        if (pad != null)
        {
            float rt = pad.rightTrigger.ReadValue();
            float lt = pad.leftTrigger.ReadValue();
            if (rt > pedalDeadzone) { _wheelThrottleActive = true; _wheelThrottleTarget = Mathf.Max(_wheelThrottleTarget, rt); }
            if (lt > pedalDeadzone) { _wheelBrakeActive = true; _wheelBrakeTarget = Mathf.Max(_wheelBrakeTarget, lt); }
        }

        // Плавный, но отзывчивый отклик педалей газа и тормоза.
        _wheelThrottleSmooth = Mathf.MoveTowards(_wheelThrottleSmooth, _wheelThrottleTarget, 4.5f * Time.deltaTime);
        _wheelBrakeSmooth = Mathf.MoveTowards(_wheelBrakeSmooth, _wheelBrakeTarget, 5.5f * Time.deltaTime);

        // Пока открыто меню или идёт катсцена, клавиши навигации (W/S/Пробел) не должны срабатывать как газ/тормоз.
        bool blockedByUi = (GameMenu.Instance != null && GameMenu.Instance.IsOpen) || Cutscene.Playing;
        if (blockedByUi)
        {
            _keyboardSteer = 0f;
            _keyboardThrottle = 0f;
            _keyboardBrake = 0f;
            return;
        }

        // Клавиатурный руль и педали срабатывают плавно, а не рывками.
        float rawSteer = 0f;
        float rawThrottle = 0f;
        float rawBrake = 0f;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) rawSteer -= 1f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) rawSteer += 1f;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) rawThrottle = 1f;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed || keyboard.spaceKey.isPressed) rawBrake = 1f;
        }

        float steerSpeed = Mathf.Approximately(rawSteer, 0f) ? keyboardReturnSpeed : keyboardTurnSpeed;
        _keyboardSteer = Mathf.MoveTowards(_keyboardSteer, rawSteer, steerSpeed * Time.deltaTime);
        _keyboardThrottle = Mathf.MoveTowards(_keyboardThrottle, rawThrottle, 4.5f * Time.deltaTime);
        _keyboardBrake = Mathf.MoveTowards(_keyboardBrake, rawBrake, 5.5f * Time.deltaTime);
    }

    /// <summary>true один раз за нажатие: клавиша C или кнопка на руле (квадрат/треугольник).</summary>
    public bool CameraTogglePressed()
    {
        bool keyboardPressed = Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame;

        bool wheelDown = wheelReader != null && (wheelReader.NorthButton || wheelReader.WestButton);
        bool wheelPressed = wheelDown && !_cameraButtonWasDown;
        _cameraButtonWasDown = wheelDown;

        return keyboardPressed || wheelPressed;
    }

    /// <summary>true один раз за нажатие: клавиша R (быстрый рестарт — не конфликтует с Кругом «Назад»).</summary>
    public bool RestartRequested()
    {
        bool keyboardPressed = Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
        return keyboardPressed;
    }

    // ---------------------------------------------------------------- меню

    /// <summary>-1 вверх, +1 вниз, один раз за нажатие: W/S, стрелки или крестовина руля.</summary>
    public int MenuVertical()
    {
        int value = 0;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) value -= 1;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) value += 1;
        }

        if (wheelReader != null)
        {
            if (wheelReader.HatSwitch.y > 0.5f) value -= 1;
            if (wheelReader.HatSwitch.y < -0.5f) value += 1;
        }

        value = Mathf.Clamp(value, -1, 1);
        int pressed = value != 0 && value != _menuVerticalWas ? value : 0;
        _menuVerticalWas = value;
        return pressed;
    }

    /// <summary>-1 влево, +1 вправо, один раз за нажатие: A/D, стрелки, крестовина или резкий поворот руля.</summary>
    public int MenuHorizontal()
    {
        int value = 0;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) value -= 1;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) value += 1;
        }

        if (wheelReader != null)
        {
            if (wheelReader.HatSwitch.x > 0.5f) value += 1;
            if (wheelReader.HatSwitch.x < -0.5f) value -= 1;
            if (wheelReader.Steering > 0.6f) value += 1;
            if (wheelReader.Steering < -0.6f) value -= 1;
        }

        value = Mathf.Clamp(value, -1, 1);
        int pressed = value != 0 && value != _menuHorizontalWas ? value : 0;
        _menuHorizontalWas = value;
        return pressed;
    }

    /// <summary>Выбрать пункт: Enter, пробел или крестик на руле.</summary>
    public bool MenuConfirm()
    {
        Keyboard keyboard = Keyboard.current;
        bool down = (keyboard != null && (keyboard.enterKey.isPressed || keyboard.spaceKey.isPressed || keyboard.numpadEnterKey.isPressed))
            || (wheelReader != null && wheelReader.SouthButton);
        bool pressed = down && !_menuConfirmWas;
        _menuConfirmWas = down;
        return pressed;
    }

    /// <summary>Назад: Backspace или круг / Return на руле.</summary>
    public bool MenuBack()
    {
        Keyboard keyboard = Keyboard.current;
        bool down = (keyboard != null && keyboard.backspaceKey.isPressed)
            || (wheelReader != null && (wheelReader.EastButton || wheelReader.Return));
        bool pressed = down && !_menuBackWas;
        _menuBackWas = down;
        return pressed;
    }

    /// <summary>Пауза / меню: Esc, P, M или Options / Share / Return / Home на руле.</summary>
    public bool PausePressed()
    {
        Keyboard keyboard = Keyboard.current;
        bool down = (keyboard != null && (keyboard.escapeKey.isPressed || keyboard.pKey.isPressed || keyboard.mKey.isPressed))
            || (wheelReader != null && (wheelReader.Options || wheelReader.Share || wheelReader.Return || wheelReader.Home));
        bool pressed = down && !_pauseWas;
        _pauseWas = down;
        return pressed;
    }
}
