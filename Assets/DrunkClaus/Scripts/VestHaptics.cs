using System;
using System.Collections;
using BHaptics;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Тактильная отдача жилета bHaptics (TactSuit X40 / X16 / Pro) для Drunk Claus.
/// Использует неблокирующий WebSocket-клиент BHapticsVestClient (ws://127.0.0.1:15881/v2/feedbacks)
/// в фоновом потоке: не зависит от внешних DLL и API-ключей и никогда не вешает запуск игры.
///
/// 10 игровых событий:
///   1. Hit              — столкновение с ёлкой/пеньком (направленный удар)
///   2. GiftPickup       — подбор подарка (тёплый импульс в груди)
///   3. GoldGiftPickup   — золотой подарок (восходящая волна по всему жилету)
///   4. MulledWinePickup — кружка глинтвейна (согревающая волна от груди к плечам и спине)
///   5. VillageGate      — проезд ворот деревни (двойная праздничная волна от центра к краям)
///   6. NearMiss         — «чуть не задел!» (пролёт ветра по левому или правому краю)
///   7. DriftPulse       — занос / дрифт (боковое давление на левый или правый борт)
///   8. BrakePulse       — торможение педалью (давление «ремня безопасности» на грудь)
///   9. Celebration      — задание / новый ранг / рекорд (тройная пульсация)
///  10. ColdShiver / Freeze / SleighBroken — дрожь от холода, замерзание или разлом саней
/// </summary>
public class VestHaptics : MonoBehaviour
{
    public static VestHaptics Instance { get; private set; }

    [Tooltip("Если вибрация идёт не с той стороны (лево/право), поставь галочку.")]
    public bool flipSides;
    [Range(0f, 1f)] [Tooltip("Общая сила вибрации.")]
    public float strength = 1f;

    private const int GridMotors = 32; // 4x4 спереди (0..15) + 4x4 сзади (16..31)

    private float _nextDriftPulse;
    private float _nextBrakePulse;
    private float _nextShiverPulse;

    private static BHapticsVestClient _vestClient;
    private static readonly object _vestClientLock = new object();
    private static readonly int[] _front20Buf = new int[BHapticsVestClient.MotorsPerSide];
    private static readonly int[] _back20Buf = new int[BHapticsVestClient.MotorsPerSide];

    public static bool PluginFound => true;

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            ShutdownClient();
        }
    }

    private void OnApplicationQuit()
    {
        ShutdownClient();
    }

    private void Start()
    {
        EnsureClientStarted();
    }

    private void Update()
    {
        // Быстрая проверка жилета с клавиатуры (клавиша V): удобно тестировать прямо в лабе.
        if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame)
        {
            TestPulse();
        }
    }

    public static void TryConnect(bool launchPlayerIfNeeded = false)
    {
        EnsureClientStarted();
    }

    private static void EnsureClientStarted()
    {
        lock (_vestClientLock)
        {
            if (_vestClient != null) return;
            _vestClient = new BHapticsVestClient("127.0.0.1", 15881, "MechatronicsVR.DrunkClaus", "DrunkClaus", 2000);
            _vestClient.Start();
        }
    }

    private static void ShutdownClient()
    {
        BHapticsVestClient client;
        lock (_vestClientLock)
        {
            client = _vestClient;
            _vestClient = null;
        }
        try { client?.Shutdown(); } catch (Exception) { }
    }

    /// <summary>Живая диагностика жилета одной строкой для экрана настроек.</summary>
    public static string StatusText
    {
        get
        {
            try
            {
                var client = _vestClient;
                bool ws = client != null && client.IsConnected;
                bool paired = client != null && client.VestPaired;
                int count = client != null ? client.ConnectedDeviceCount : 0;

                string pct = GameSettings.VestOn
                    ? (Mathf.RoundToInt(GameSettings.VestStrength * 100f) + "%")
                    : "ВЫКЛ";

                if (ws && paired) return "ПОДКЛЮЧЁН (жилет готов, устр: " + Mathf.Max(1, count) + ", " + pct + ")";
                if (ws) return "связь с bHaptics Player есть (" + pct + ") — подключи жилет по Bluetooth";
                return "запусти bHaptics Player на ПК (:15881)";
            }
            catch (Exception)
            {
                return "состояние неизвестно";
            }
        }
    }

    // Нижняя граница 0.55 при включённом жилете гарантирует, что вибрация всегда отчётливо ощущается через одежду.
    private float EffectiveScale => GameSettings.VestOn
        ? Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(strength * GameSettings.VestStrength))
        : 0f;

    // ---------------------------------------------------------------- тест жилета из меню / клавиши V

    /// <summary>Моментальная проверка жилета: мощный 100% импульс по груди и 85% по спине.</summary>
    public void TestPulse()
    {
        EnsureClientStarted();
        var motors = new int[GridMotors];
        for (int i = 0; i < 16; i++) motors[i] = 100;
        for (int i = 16; i < 32; i++) motors[i] = 85;
        PlayPattern(motors, 550);
    }

    // ---------------------------------------------------------------- 10 тактильных событий

    /// <summary>1. Удар о ёлку/пенёк: направленный удар по груди или спине.</summary>
    public void Hit(float sideX, float forwardZ, float power01)
    {
        float scale = EffectiveScale;
        if (scale <= 0.001f) return;

        float power = Mathf.Clamp(power01, 0.55f, 1f) * scale;
        float side = Mathf.Clamp(sideX, -2f, 2f) / 2f;
        if (flipSides) side = -side;

        var motors = new int[GridMotors];
        bool front = forwardZ >= -0.3f;
        int baseIndex = front ? 0 : 16;

        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                float columnPosition = column / 3f * 2f - 1f;
                float weight = 1f - Mathf.Clamp01(Mathf.Abs(side)) * 0.6f * (Mathf.Sign(columnPosition) == Mathf.Sign(side) ? 0f : 1f);
                float rowWeight = row < 2 ? 1f : 0.85f;
                motors[baseIndex + row * 4 + column] = Mathf.RoundToInt(100f * power * weight * rowWeight);
            }
        }

        PlayPattern(motors, 360);
    }

    /// <summary>2. Подбор обычного подарка: отчётливый тёплый импульс в центре груди.</summary>
    public void GiftPickup()
    {
        float scale = EffectiveScale;
        if (scale <= 0.001f) return;

        var motors = new int[GridMotors];
        int val = Mathf.RoundToInt(80f * scale);
        motors[5] = motors[6] = motors[9] = motors[10] = val;
        PlayPattern(motors, 220);
    }

    /// <summary>3. Подбор золотого подарка: праздничная восходящая волна снизу вверх по груди и спине.</summary>
    public void GoldGiftPickup()
    {
        if (EffectiveScale <= 0.001f) return;
        StartCoroutine(WaveRowsRoutine(bottomToTop: true, intensity: 0.95f, stepMs: 110));
    }

    /// <summary>4. Кружка глинтвейна: тёплая пульсирующая волна от груди к плечам и спине.</summary>
    public void MulledWinePickup()
    {
        if (EffectiveScale <= 0.001f) return;
        StartCoroutine(WarmthSpreadRoutine());
    }

    /// <summary>5. Проезд сквозь ворота деревни: двойная волна от центра к краям жилета.</summary>
    public void VillageGate()
    {
        if (EffectiveScale <= 0.001f) return;
        StartCoroutine(GateWaveRoutine());
    }

    /// <summary>6. «Чуть не задел!»: скользящий порыв ветра с нужного бока.</summary>
    public void NearMiss(float sideX)
    {
        if (EffectiveScale <= 0.001f) return;

        float side = flipSides ? -sideX : sideX;
        bool rightSide = side >= 0f;
        StartCoroutine(SideWhooshRoutine(rightSide));
    }

    /// <summary>7. Занос / дрифт: боковое давление по левому или правому борту саней.</summary>
    public void DriftPulse(float lateralSpeed)
    {
        float scale = EffectiveScale;
        if (scale <= 0.001f || Time.time < _nextDriftPulse) return;

        float mag = Mathf.Clamp01((Mathf.Abs(lateralSpeed) - 2.0f) / 5f);
        if (mag <= 0.08f) return;

        _nextDriftPulse = Time.time + 0.22f;
        float side = flipSides ? -lateralSpeed : lateralSpeed;
        int col = side >= 0f ? 3 : 0;
        int innerCol = side >= 0f ? 2 : 1;

        var motors = new int[GridMotors];
        int outerVal = Mathf.RoundToInt(75f * mag * scale);
        int innerVal = Mathf.RoundToInt(42f * mag * scale);
        for (int row = 1; row < 4; row++)
        {
            motors[row * 4 + col] = outerVal;
            motors[row * 4 + innerCol] = innerVal;
            motors[16 + row * 4 + col] = outerVal;
        }

        PlayPattern(motors, 200);
    }

    /// <summary>8. Торможение: давление «ремня безопасности» на грудь.</summary>
    public void BrakePulse(float brake01)
    {
        float scale = EffectiveScale;
        if (scale <= 0.001f || brake01 < 0.25f || Time.time < _nextBrakePulse) return;

        _nextBrakePulse = Time.time + 0.26f;
        var motors = new int[GridMotors];
        int strong = Mathf.RoundToInt(82f * brake01 * scale);
        int soft = Mathf.RoundToInt(48f * brake01 * scale);

        for (int col = 0; col < 4; col++)
        {
            motors[0 * 4 + col] = strong;
            motors[1 * 4 + col] = strong;
            motors[2 * 4 + col] = soft;
        }

        PlayPattern(motors, 220);
    }

    /// <summary>9. Выполнение задания / Новый ранг / Новый рекорд: тройной ритмичный импульс.</summary>
    public void Celebration()
    {
        if (EffectiveScale <= 0.001f) return;
        StartCoroutine(CelebrationRoutine());
    }

    /// <summary>10a. Дрожь от холода (когда тепло ниже 35%).</summary>
    public void ColdShiver(float cold01)
    {
        float scale = EffectiveScale;
        if (scale <= 0.001f || Time.time < _nextShiverPulse) return;

        _nextShiverPulse = Time.time + Mathf.Lerp(1.6f, 0.7f, Mathf.Clamp01(cold01));
        var motors = new int[GridMotors];
        int val = Mathf.RoundToInt(Mathf.Lerp(38f, 70f, cold01) * scale);
        for (int col = 0; col < 4; col++)
        {
            motors[0 * 4 + col] = val;
            motors[16 + 0 * 4 + col] = val;
            motors[16 + 1 * 4 + col] = Mathf.RoundToInt(val * 0.8f);
        }

        PlayPattern(motors, 240);
    }

    /// <summary>10b. Дед замёрз: долгая дрожь по всему жилету.</summary>
    public void Freeze()
    {
        float scale = EffectiveScale;
        if (scale <= 0.001f) return;

        var motors = new int[GridMotors];
        for (int i = 0; i < GridMotors; i++) motors[i] = Mathf.RoundToInt(80f * scale);
        PlayPattern(motors, 1500);
    }

    /// <summary>10c. Сани сломаны: мощный двойной разлом спереди и сзади.</summary>
    public void SleighBroken()
    {
        if (EffectiveScale <= 0.001f) return;
        StartCoroutine(BrokenRoutine());
    }

    // ---------------------------------------------------------------- многошаговые паттерны

    private IEnumerator WaveRowsRoutine(bool bottomToTop, float intensity, int stepMs)
    {
        float wait = stepMs / 1000f;
        for (int step = 0; step < 4; step++)
        {
            float scale = EffectiveScale;
            if (scale <= 0.001f) yield break;

            int row = bottomToTop ? 3 - step : step;
            var motors = new int[GridMotors];
            int val = Mathf.RoundToInt(100f * intensity * scale);
            for (int col = 0; col < 4; col++)
            {
                motors[row * 4 + col] = val;
                motors[16 + row * 4 + col] = Mathf.RoundToInt(val * 0.85f);
            }

            PlayPattern(motors, stepMs + 80);
            yield return new WaitForSeconds(wait);
        }
    }

    private IEnumerator WarmthSpreadRoutine()
    {
        float scale = EffectiveScale;
        if (scale <= 0.001f) yield break;

        var m1 = new int[GridMotors];
        int v1 = Mathf.RoundToInt(85f * scale);
        m1[5] = m1[6] = m1[9] = m1[10] = v1;
        PlayPattern(m1, 240);
        yield return new WaitForSeconds(0.18f);

        scale = EffectiveScale;
        if (scale <= 0.001f) yield break;
        var m2 = new int[GridMotors];
        int v2 = Mathf.RoundToInt(80f * scale);
        for (int i = 0; i < 16; i++) m2[i] = v2;
        PlayPattern(m2, 280);
        yield return new WaitForSeconds(0.22f);

        scale = EffectiveScale;
        if (scale <= 0.001f) yield break;
        var m3 = new int[GridMotors];
        int v3 = Mathf.RoundToInt(70f * scale);
        for (int i = 16; i < 32; i++) m3[i] = v3;
        PlayPattern(m3, 320);
    }

    private IEnumerator GateWaveRoutine()
    {
        for (int pulse = 0; pulse < 2; pulse++)
        {
            float scale = EffectiveScale;
            if (scale <= 0.001f) yield break;

            var inner = new int[GridMotors];
            int vi = Mathf.RoundToInt(90f * scale);
            for (int r = 0; r < 4; r++)
            {
                inner[r * 4 + 1] = inner[r * 4 + 2] = vi;
                inner[16 + r * 4 + 1] = inner[16 + r * 4 + 2] = vi;
            }

            PlayPattern(inner, 180);
            yield return new WaitForSeconds(0.14f);

            scale = EffectiveScale;
            if (scale <= 0.001f) yield break;
            var outer = new int[GridMotors];
            int vo = Mathf.RoundToInt(95f * scale);
            for (int r = 0; r < 4; r++)
            {
                outer[r * 4 + 0] = outer[r * 4 + 3] = vo;
                outer[16 + r * 4 + 0] = outer[16 + r * 4 + 3] = vo;
            }

            PlayPattern(outer, 220);
            yield return new WaitForSeconds(0.20f);
        }
    }

    private IEnumerator SideWhooshRoutine(bool rightSide)
    {
        int col = rightSide ? 3 : 0;
        for (int row = 0; row < 4; row++)
        {
            float scale = EffectiveScale;
            if (scale <= 0.001f) yield break;

            var motors = new int[GridMotors];
            int val = Mathf.RoundToInt(88f * scale);
            motors[row * 4 + col] = val;
            motors[16 + row * 4 + col] = Mathf.RoundToInt(val * 0.8f);
            PlayPattern(motors, 120);
            yield return new WaitForSeconds(0.065f);
        }
    }

    private IEnumerator CelebrationRoutine()
    {
        for (int beat = 0; beat < 3; beat++)
        {
            float scale = EffectiveScale;
            if (scale <= 0.001f) yield break;

            var motors = new int[GridMotors];
            int val = Mathf.RoundToInt((76f + beat * 12f) * scale);
            for (int col = 0; col < 4; col++)
            {
                motors[0 * 4 + col] = val;
                motors[1 * 4 + col] = Mathf.RoundToInt(val * 0.8f);
                motors[16 + 0 * 4 + col] = val;
            }

            PlayPattern(motors, 180);
            yield return new WaitForSeconds(0.19f);
        }
    }

    private IEnumerator BrokenRoutine()
    {
        for (int i = 0; i < 2; i++)
        {
            float scale = EffectiveScale;
            if (scale <= 0.001f) yield break;

            var motors = new int[GridMotors];
            int val = Mathf.RoundToInt((i == 0 ? 100f : 85f) * scale);
            for (int m = 0; m < GridMotors; m++) motors[m] = val;
            PlayPattern(motors, i == 0 ? 400 : 550);
            yield return new WaitForSeconds(0.45f);
        }
    }

    // ---------------------------------------------------------------- отправка на BHapticsVestClient (:15881)

    public void StopAll()
    {
        try { _vestClient?.TurnOffAll(); } catch (Exception) { }
    }

    private static void PlayPattern(int[] motors32, int durationMs)
    {
        if (motors32 == null || motors32.Length < GridMotors) return;
        EnsureClientStarted();
        var client = _vestClient;
        if (client == null) return;

        int dur = Mathf.Clamp(durationMs, 100, 2000);
        // Маппим 4x4 (0..15) в 4x5 (0..19) для TactSuit X40 / X16 (строка 4 повторяет строку 3).
        for (int row5 = 0; row5 < 5; row5++)
        {
            int srcRow = row5 < 4 ? row5 : 3;
            for (int col = 0; col < 4; col++)
            {
                _front20Buf[row5 * 4 + col] = Mathf.Clamp(motors32[srcRow * 4 + col], 0, 100);
                _back20Buf[row5 * 4 + col] = Mathf.Clamp(motors32[16 + srcRow * 4 + col], 0, 100);
            }
        }

        client.SendMotors(_front20Buf, _back20Buf, dur);
    }
}
