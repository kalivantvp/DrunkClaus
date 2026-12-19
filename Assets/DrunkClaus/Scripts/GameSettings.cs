using UnityEngine;

/// <summary>
/// Настройки игрока, которые хранятся между запусками (PlayerPrefs): громкость и жилет.
/// Музыки и звуков в игре пока нет: ползунки уже работают и просто сохраняются, звук подключим позже.
/// Общая громкость сразу применяется ко всему звуку в игре (AudioListener.volume).
/// </summary>
public static class GameSettings
{
    private const string MasterKey = "DC_VolMaster";
    private const string MusicKey = "DC_VolMusic";
    private const string EffectsKey = "DC_VolFx";
    private const string VestOnKey = "DC_VestOn";
    private const string VestStrengthKey = "DC_VestStr";
    private const string SteerSensKey = "DC_SteerSens";
    private const string BumpStrengthKey = "DC_BumpStr";
    private const string SaveProgressKey = "DC_SaveProgress";

    private static bool _loaded;
    private static float _master = 0.8f;
    private static float _music = 0.7f;
    private static float _effects = 0.8f;
    private static bool _vestOn = true;
    private static float _vestStrength = 1f;
    private static float _steerSensitivity = 1f;
    private static float _bumpStrength = 1f;
    private static bool _saveProgress;

    /// <summary>
    /// Сохранять ли очки, рекорды, опыт и достижения между заездами. По умолчанию ВЫКЛ:
    /// после конца игры (сани сломаны или Дед замёрз) всё начинается с нуля.
    /// </summary>
    public static bool SaveProgress
    {
        get { Load(); return _saveProgress; }
        set { Load(); _saveProgress = value; PlayerPrefs.SetInt(SaveProgressKey, value ? 1 : 0); }
    }

    /// <summary>Общая громкость 0..1.</summary>
    public static float Master
    {
        get { Load(); return _master; }
        set { Load(); _master = Mathf.Clamp01(value); PlayerPrefs.SetFloat(MasterKey, _master); ApplyAudio(); }
    }

    /// <summary>Громкость музыки 0..1.</summary>
    public static float Music
    {
        get { Load(); return _music; }
        set { Load(); _music = Mathf.Clamp01(value); PlayerPrefs.SetFloat(MusicKey, _music); ApplyAudio(); }
    }

    /// <summary>Громкость звуков 0..1 (когда появятся звуки, громкость умножается на это число).</summary>
    public static float Effects
    {
        get { Load(); return _effects; }
        set { Load(); _effects = Mathf.Clamp01(value); PlayerPrefs.SetFloat(EffectsKey, _effects); }
    }

    public static bool VestOn
    {
        get { Load(); return _vestOn; }
        set { Load(); _vestOn = value; PlayerPrefs.SetInt(VestOnKey, value ? 1 : 0); }
    }

    public static float VestStrength
    {
        get { Load(); return _vestStrength; }
        set { Load(); _vestStrength = Mathf.Clamp(value, 0.1f, 1f); PlayerPrefs.SetFloat(VestStrengthKey, _vestStrength); }
    }

    /// <summary>Чувствительность поворотов руля/клавиатуры (0.3..2.0, по умолчанию 1.0 = 100%).</summary>
    public static float SteerSensitivity
    {
        get { Load(); return _steerSensitivity; }
        set { Load(); _steerSensitivity = Mathf.Clamp(value, 0.3f, 2.0f); PlayerPrefs.SetFloat(SteerSensKey, _steerSensitivity); }
    }

    /// <summary>Сила кочек и рельефа на 2DOF-платформе (0.0..2.0, по умолчанию 1.0 = 100%).</summary>
    public static float BumpStrength
    {
        get { Load(); return _bumpStrength; }
        set { Load(); _bumpStrength = Mathf.Clamp(value, 0f, 2.0f); PlayerPrefs.SetFloat(BumpStrengthKey, _bumpStrength); }
    }

    public static void Save()
    {
        PlayerPrefs.Save();
    }

    public static void ApplyAudio()
    {
        Load();
        AudioListener.volume = _master;
        if (GameAudio.Instance != null) GameAudio.Instance.ApplyVolumes();
    }

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;

        _master = PlayerPrefs.GetFloat(MasterKey, 0.8f);
        _music = PlayerPrefs.GetFloat(MusicKey, 0.7f);
        _effects = PlayerPrefs.GetFloat(EffectsKey, 0.8f);
        _vestOn = PlayerPrefs.GetInt(VestOnKey, 1) != 0;
        _vestStrength = PlayerPrefs.GetFloat(VestStrengthKey, 1f);
        _steerSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(SteerSensKey, 1f), 0.3f, 2.0f);
        _bumpStrength = Mathf.Clamp(PlayerPrefs.GetFloat(BumpStrengthKey, 1f), 0f, 2.0f);
        _saveProgress = PlayerPrefs.GetInt(SaveProgressKey, 0) != 0;
        AudioListener.volume = _master;
    }
}
