using UnityEngine;

/// <summary>
/// Адаптивная аудиосистема Drunk Claus:
/// - Новогодняя музыка на фоне (мягко приглушается в паузе и слегка ускоряется под глинтвейном).
/// - Адаптивный звук скольжения полозьев и встречного ветра (громкость и тон зависят от скорости и газа).
/// - Адаптивный звук хруста/скрежета снега при заносе (дрифте) и резком торможении педалью.
/// - Одноразовые эффекты: клики меню, удар о препятствие, проезд ворот деревни/арки рекорда, подарки, пролёт рядом и конец игры.
/// Все клипы лежат в Resources/Audio (любой файл можно заменить своим .wav или .mp3 с тем же именем).
/// </summary>
public class GameAudio : MonoBehaviour
{
    public static GameAudio Instance { get; private set; }

    public DrunkSleighController sleigh;

    private const float MusicBaseVolume = 0.52f;
    private const float WindBaseVolume = 0.42f;
    private const float ScrapeBaseVolume = 0.48f;

    private AudioSource _musicSource;
    private AudioSource _windSource;
    private AudioSource _scrapeSource;
    private AudioSource _sfxSource;

    private AudioClip _musicChristmas;
    private AudioClip _windLoop;
    private AudioClip _scrapeLoop;
    private AudioClip _uiMove;
    private AudioClip _uiClick;
    private AudioClip _uiBack;
    private AudioClip _crashHit;
    private AudioClip _gatePass;
    private AudioClip _giftPickup;
    private AudioClip _nearMiss;
    private AudioClip _gameOver;

    private float _windVol;
    private float _scrapeVol;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        _musicSource = CreateSource(loop: true);
        _windSource = CreateSource(loop: true);
        _scrapeSource = CreateSource(loop: true);
        _sfxSource = CreateSource(loop: false);

        LoadClips();
        ApplyVolumes();
        StartLoops();
    }

    private AudioSource CreateSource(bool loop)
    {
        var src = gameObject.AddComponent<AudioSource>();
        src.loop = loop;
        src.playOnAwake = false;
        src.spatialBlend = 0f;
        return src;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void LoadClips()
    {
        _musicChristmas = Resources.Load<AudioClip>("Audio/music_christmas");
        _windLoop = Resources.Load<AudioClip>("Audio/sleigh_wind_loop");
        _scrapeLoop = Resources.Load<AudioClip>("Audio/sleigh_scrape_loop");
        _uiMove = Resources.Load<AudioClip>("Audio/ui_move");
        _uiClick = Resources.Load<AudioClip>("Audio/ui_click");
        _uiBack = Resources.Load<AudioClip>("Audio/ui_back");
        _crashHit = Resources.Load<AudioClip>("Audio/crash_hit");
        _gatePass = Resources.Load<AudioClip>("Audio/gate_pass");
        _giftPickup = Resources.Load<AudioClip>("Audio/gift_pickup");
        _nearMiss = Resources.Load<AudioClip>("Audio/near_miss");
        _gameOver = Resources.Load<AudioClip>("Audio/game_over");
    }

    private void StartLoops()
    {
        if (_musicChristmas != null)
        {
            _musicSource.clip = _musicChristmas;
            _musicSource.Play();
        }

        if (_windLoop != null)
        {
            _windSource.clip = _windLoop;
            _windSource.volume = 0f;
            _windSource.Play();
        }

        if (_scrapeLoop != null)
        {
            _scrapeSource.clip = _scrapeLoop;
            _scrapeSource.volume = 0f;
            _scrapeSource.Play();
        }
    }

    public void ApplyVolumes()
    {
        if (_musicSource != null)
        {
            _musicSource.volume = GameSettings.Music * MusicBaseVolume;
        }
    }

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        bool inMenu = GameMenu.Instance != null && GameMenu.Instance.IsOpen;
        bool activeRide = sleigh != null && !sleigh.Frozen && (GameManager.Instance == null || !GameManager.Instance.Dead);

        // 1. Адаптивная музыка: мягче в меню/паузе и чуть бодрее при активном глинтвейне или газе.
        if (_musicSource != null)
        {
            float targetMusicVol = GameSettings.Music * MusicBaseVolume * (inMenu ? 0.72f : 1f);
            _musicSource.volume = Mathf.Lerp(_musicSource.volume, targetMusicVol, 1f - Mathf.Exp(-6f * dt));

            bool mugBoost = activeRide && GameManager.Instance != null && GameManager.Instance.MugTimeLeft > 0f;
            float throttleLift = activeRide && sleigh != null ? sleigh.ThrottleInput * 0.03f : 0f;
            float targetPitch = (mugBoost ? 1.06f : 1.0f) + throttleLift;
            _musicSource.pitch = Mathf.Lerp(_musicSource.pitch, targetPitch, 1f - Mathf.Exp(-4f * dt));
        }

        // 2. Адаптивный звук скольжения полозьев и ветра: меняется от скорости и ускорения.
        float targetWind = 0f;
        float targetWindPitch = 0.85f;
        float targetScrape = 0f;
        float targetScrapePitch = 0.9f;

        if (activeRide)
        {
            float speed01 = Mathf.Clamp01(sleigh.Speed / 24f);
            targetWind = speed01 * (0.75f + 0.25f * sleigh.ThrottleInput) * WindBaseVolume * GameSettings.Effects;
            targetWindPitch = Mathf.Lerp(0.75f, 1.38f, speed01) + sleigh.ThrottleInput * 0.12f;

            // Хруст снега и визг полозьев при сильном заносе или торможении педалью.
            float drift01 = sleigh.Grounded ? Mathf.Clamp01((Mathf.Abs(sleigh.LateralSpeed) - 1.5f) / 6.5f) : 0f;
            float brake01 = sleigh.Grounded ? sleigh.BrakeInput * Mathf.Clamp01(sleigh.Speed / 10f) : 0f;
            float scrapeIntensity = Mathf.Clamp01(Mathf.Max(drift01 * 0.85f, brake01));

            targetScrape = scrapeIntensity * ScrapeBaseVolume * GameSettings.Effects;
            targetScrapePitch = Mathf.Lerp(0.85f, 1.30f, brake01 > drift01 ? brake01 : drift01);
        }

        float smooth = 1f - Mathf.Exp(-8f * dt);
        _windVol = Mathf.Lerp(_windVol, targetWind, smooth);
        _scrapeVol = Mathf.Lerp(_scrapeVol, targetScrape, smooth);

        if (_windSource != null)
        {
            _windSource.volume = _windVol;
            _windSource.pitch = Mathf.Lerp(_windSource.pitch, targetWindPitch, smooth);
        }

        if (_scrapeSource != null)
        {
            _scrapeSource.volume = _scrapeVol;
            _scrapeSource.pitch = Mathf.Lerp(_scrapeSource.pitch, targetScrapePitch, smooth);
        }
    }

    private void PlaySfx(AudioClip clip, float volumeScale = 1f, float pitchMin = 1f, float pitchMax = 1f)
    {
        if (clip == null || _sfxSource == null) return;
        float vol = GameSettings.Effects * volumeScale;
        if (vol <= 0.001f) return;

        _sfxSource.pitch = pitchMin == pitchMax ? pitchMin : Random.Range(pitchMin, pitchMax);
        _sfxSource.PlayOneShot(clip, vol);
    }

    public void PlayMenuMove() => PlaySfx(_uiMove, 0.7f, 0.97f, 1.03f);
    public void PlayMenuClick() => PlaySfx(_uiClick, 0.85f, 1f, 1f);
    public void PlayMenuBack() => PlaySfx(_uiBack, 0.8f, 1f, 1f);

    public void PlayCrash(float impactSpeed = 10f)
    {
        float strength = Mathf.Lerp(0.65f, 1.0f, Mathf.Clamp01(impactSpeed / 20f));
        PlaySfx(_crashHit, strength, 0.90f, 1.08f);
    }

    public void PlayGatePass() => PlaySfx(_gatePass, 0.95f, 0.98f, 1.03f);

    public void PlayGiftPickup(bool gold = false)
    {
        PlaySfx(_giftPickup, gold ? 0.95f : 0.75f, gold ? 1.15f : 0.96f, gold ? 1.22f : 1.06f);
    }

    public void PlayNearMiss() => PlaySfx(_nearMiss, 0.65f, 0.95f, 1.08f);

    public void PlayGameOver() => PlaySfx(_gameOver, 0.9f, 1f, 1f);
}
