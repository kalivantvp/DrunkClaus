using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Меню игры в 3D (видно в шлеме, как и HUD): главный экран, пауза, настройки и экран "Дед замёрз".
/// Управление: W/S и стрелки (или крестовина руля) выбирают пункт, A/D и стрелки (или поворот руля) меняют значение,
/// Enter, пробел или крестик на руле нажимают, Esc/P или Options на руле: пауза, Backspace или круг: назад.
/// Пока меню открыто, сани стоят (заморожены), а счёт и холод не идут.
/// </summary>
public class GameMenu : MonoBehaviour
{
    public static GameMenu Instance { get; private set; }

    public GameManager game;
    public SleighInput input;
    public DrunkSleighController sleigh;
    public WorldHud hud;
    public HeadTracker headTracker;

    public enum Screen { None, Title, Pause, Settings, Dead }

    public Screen Current { get; private set; } = Screen.None;
    public bool IsOpen => Current != Screen.None;

    private class Item
    {
        public Func<string> label;
        public Action confirm;
        public Action<int> adjust;
        public Func<bool> enabled;
    }

    private const int MaxItems = 11;
    private const float AutoReturnToTitleSeconds = 8f;

    private static readonly Color Gold = new Color(1f, 0.86f, 0.35f);
    private static readonly Color Ice = new Color(0.7f, 0.9f, 1f);
    private static readonly Color Panel = new Color(0.04f, 0.07f, 0.19f, 0.9f);

    private Transform _root;
    private GameObject _panel;
    private TextMesh _title, _subtitle, _body, _footer;
    private readonly TextMesh[] _itemTexts = new TextMesh[MaxItems];
    private Transform _highlight;
    private Material _ribbonMaterial;
    private readonly List<Item> _items = new List<Item>();
    private int _selected;
    private Screen _settingsReturn = Screen.Title;
    private float _openTime;
    private bool _built;
    private bool _lastCanRestart;

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        GameSettings.ApplyAudio();
    }

    // ---------------------------------------------------------------- постройка панели

    private void Build()
    {
        if (_built || hud == null || hud.Root == null) return;
        _built = true;

        _root = new GameObject("Menu").transform;
        _root.SetParent(hud.Root, false);
        _root.localPosition = new Vector3(0f, 0f, -0.05f);
        _root.localRotation = Quaternion.identity;
        _root.localScale = Vector3.one;
        _panel = _root.gameObject;

        // Тёмно-синяя панель с золотой рамкой.
        WorldHud.MakeQuad(_root, "Frame", Vector3.zero, new Vector3(3.14f, 1.98f, 1f), WorldHud.SolidMaterial(new Color(0.9f, 0.7f, 0.2f, 0.95f), null, 4000));
        WorldHud.MakeQuad(_root, "Back", new Vector3(0f, 0f, -0.001f), new Vector3(3.06f, 1.9f, 1f), WorldHud.SolidMaterial(Panel, null, 4001));

        // Красная лента под заголовок.
        _ribbonMaterial = WorldHud.SolidMaterial(new Color(0.72f, 0.07f, 0.1f, 0.96f), null, 4002);
        WorldHud.MakeQuad(_root, "Ribbon", new Vector3(0f, 0.66f, -0.002f), new Vector3(3.06f, 0.42f, 1f), _ribbonMaterial);
        WorldHud.MakeQuad(_root, "RibbonLineTop", new Vector3(0f, 0.88f, -0.003f), new Vector3(3.06f, 0.025f, 1f), WorldHud.SolidMaterial(new Color(1f, 0.86f, 0.35f), null, 4003));
        WorldHud.MakeQuad(_root, "RibbonLineBottom", new Vector3(0f, 0.44f, -0.003f), new Vector3(3.06f, 0.025f, 1f), WorldHud.SolidMaterial(new Color(1f, 0.86f, 0.35f), null, 4003));

        // Гирлянда сверху и снизу.
        Color[] bulbColors =
        {
            new Color(1f, 0.2f, 0.2f), new Color(0.3f, 1f, 0.4f), new Color(1f, 0.85f, 0.25f), new Color(0.35f, 0.6f, 1f)
        };
        for (int row = 0; row < 2; row++)
        {
            float y = row == 0 ? 0.93f : -0.93f;
            for (int i = 0; i < 17; i++)
            {
                float x = -1.44f + i * 0.18f;
                WorldHud.MakeQuad(_root, "Bulb", new Vector3(x, y + Mathf.Sin(i * 1.3f) * 0.012f, -0.004f), new Vector3(0.07f, 0.07f, 1f),
                    WorldHud.SolidMaterial(bulbColors[(i + row) % bulbColors.Length], null, 4004));
            }
        }

        _highlight = WorldHud.MakeQuad(_root, "Highlight", Vector3.zero, new Vector3(2.2f, 0.15f, 1f), WorldHud.SolidMaterial(new Color(1f, 0.85f, 0.3f, 0.95f), null, 4005));

        _title = WorldHud.MakeText(_root, "Title", new Vector3(0f, 0.66f, -0.01f), 0.27f, Gold, TextAnchor.MiddleCenter, true);
        _subtitle = WorldHud.MakeText(_root, "Subtitle", new Vector3(0f, 0.33f, -0.01f), 0.095f, Ice, TextAnchor.MiddleCenter, true);
        _body = WorldHud.MakeText(_root, "Body", new Vector3(0f, 0.22f, -0.01f), 0.074f, Color.white, TextAnchor.UpperCenter, true, false);
        _footer = WorldHud.MakeText(_root, "Footer", new Vector3(0f, -0.82f, -0.01f), 0.075f, new Color(1f, 1f, 1f, 0.8f), TextAnchor.MiddleCenter, true, false);

        for (int i = 0; i < MaxItems; i++)
        {
            _itemTexts[i] = WorldHud.MakeText(_root, "Item" + i, Vector3.zero, 0.1f, Color.white, TextAnchor.MiddleCenter, true);
        }

        _panel.SetActive(false);
    }

    // ---------------------------------------------------------------- экраны

    private void Show(Screen screen, string title, Color titleColor, string subtitle, string body,
        float bodyY, float itemsTop, float itemsStep, string footer)
    {
        Current = screen;
        _openTime = Time.unscaledTime;
        _selected = 0;

        _panel.SetActive(true);
        _title.text = title;
        _title.color = titleColor;
        _subtitle.text = subtitle;
        _body.text = body;
        _body.transform.localPosition = new Vector3(0f, bodyY, -0.01f);
        _body.transform.localScale = Vector3.one * (screen == Screen.Dead ? 1.5f : 1f);
        _footer.text = footer;

        _itemsTop = itemsTop;
        _itemsStep = itemsStep;
        _lastCanRestart = game != null && game.CanRestart;
        Refresh();
    }

    private float _itemsTop, _itemsStep;

    private const string NavHint = "W/S: выбор   A/D: менять   Enter или крестик на руле: ОК";

    private void OpenTitle(bool firstTime)
    {
        if (!_built) return;

        game.Frozen = true;
        sleigh.SetFrozen(true);

        _items.Clear();
        _items.Add(new Item { label = () => "ИГРАТЬ", confirm = StartRun });
        _items.Add(new Item
        {
            label = () => "ОКРАСКА САНЕЙ     <  " + PlayerProgress.SkinName + "  >",
            adjust = d => PlayerProgress.CycleSkin(d),
            confirm = () => PlayerProgress.CycleSkin(1)
        });
        _items.Add(new Item { label = () => "НАСТРОЙКИ", confirm = () => OpenSettings(Screen.Title) });
        _items.Add(new Item { label = () => "ВЫХОД", confirm = Quit });

        Show(Screen.Title, "DRUNK CLAUS", Gold, "LAST DELIVERY", TitleBody(), 0.24f, -0.2f, 0.15f, NavHint);
    }

    /// <summary>Что игрок видит на главном экране: уровень, задание дня, серия дней и общая статистика.</summary>
    private static string TitleBody()
    {
        // Сохранение выключено (по умолчанию): никаких уровней и рекордов, каждая игра с нуля.
        if (!PlayerProgress.Enabled)
        {
            return "Пьяный Дед везёт подарки вниз по склону. Подарки согревают!\n"
                + "Управление: руль / A,D — повороты, педали / W,S — газ и тормоз.\n"
                + "Береги сани: от ударов о ёлки и пеньки они ломаются.\n"
                + "Выбери цвет саней и жми ИГРАТЬ.";
        }

        string level = "Уровень " + (PlayerProgress.Level + 1) + " «" + PlayerProgress.LevelName + "»"
            + (PlayerProgress.MaxLevel ? string.Empty : ",  до следующего " + PlayerProgress.XpToNextLevel + " опыта");
        string streak = PlayerProgress.Streak > 1 ? "Серия: " + PlayerProgress.Streak + " дн. подряд.  " : string.Empty;
        return "Пьяный Дед везёт подарки вниз по склону. Подарки согревают!\n"
            + level + "\n"
            + PlayerProgress.DailyLine + "\n"
            + streak + "Рекорд " + GameManager.BestScore + " очков,  " + Mathf.RoundToInt(GameManager.BestDistance) + " м\n"
            + "Подарков доставлено " + PlayerProgress.TotalGifts + ",  достижения " + PlayerProgress.AchievementsUnlocked + " из " + PlayerProgress.AchievementCount;
    }

    private void OpenPause()
    {
        game.Frozen = true;
        sleigh.SetFrozen(true);

        _items.Clear();
        _items.Add(new Item { label = () => "ПРОДОЛЖИТЬ", confirm = Resume });
        _items.Add(new Item { label = () => "ЗАНОВО", confirm = RestartFromMenu });
        _items.Add(new Item { label = () => "НАСТРОЙКИ", confirm = () => OpenSettings(Screen.Pause) });
        _items.Add(new Item { label = () => "В ГЛАВНОЕ МЕНЮ", confirm = ToTitle });

        Show(Screen.Pause, "ПАУЗА", Gold, "Дед перевёл дух", string.Empty, 0.2f, 0.12f, 0.2f, NavHint + "   Esc: назад");
    }

    private void OpenSettings(Screen returnTo)
    {
        _settingsReturn = returnTo;

        _items.Clear();
        _items.Add(new Item { label = () => "ОБЩАЯ ГРОМКОСТЬ     <  " + Percent(GameSettings.Master) + "  >", adjust = d => GameSettings.Master = Step(GameSettings.Master, d), confirm = () => { } });
        _items.Add(new Item { label = () => "МУЗЫКА     <  " + Percent(GameSettings.Music) + "  >", adjust = d => GameSettings.Music = Step(GameSettings.Music, d), confirm = () => { } });
        _items.Add(new Item { label = () => "ЗВУКИ     <  " + Percent(GameSettings.Effects) + "  >", adjust = d => GameSettings.Effects = Step(GameSettings.Effects, d), confirm = () => { } });
        _items.Add(new Item { label = () => "ЧУВСТВ. ПОВОРОТОВ     <  " + Percent(GameSettings.SteerSensitivity) + "  >", adjust = d => GameSettings.SteerSensitivity = StepRange(GameSettings.SteerSensitivity, d, 0.3f, 2.0f), confirm = () => { } });
        _items.Add(new Item { label = () => "СИЛА КОЧЕК (2DOF)     <  " + Percent(GameSettings.BumpStrength) + "  >", adjust = d => GameSettings.BumpStrength = StepRange(GameSettings.BumpStrength, d, 0f, 2.0f), confirm = () => { } });
        _items.Add(new Item { label = () => "ЖИЛЕТ bHaptics     <  " + (GameSettings.VestOn ? "ВКЛ" : "ВЫКЛ") + "  >", adjust = d => GameSettings.VestOn = !GameSettings.VestOn, confirm = () => GameSettings.VestOn = !GameSettings.VestOn });
        _items.Add(new Item { label = () => "СИЛА ВИБРАЦИИ     <  " + Percent(GameSettings.VestStrength) + "  >", adjust = d => GameSettings.VestStrength = Step(GameSettings.VestStrength, d), confirm = () => { } });
        _items.Add(new Item { label = () => "ТЕСТ ЖИЛЕТА (нажми Enter / V)", confirm = () => { if (VestHaptics.Instance != null) VestHaptics.Instance.TestPulse(); } });
        _items.Add(new Item
        {
            label = () => "СОХРАНЯТЬ ПРОГРЕСС     <  " + (GameSettings.SaveProgress ? "ВКЛ" : "ВЫКЛ") + "  >",
            adjust = d => GameSettings.SaveProgress = !GameSettings.SaveProgress,
            confirm = () => GameSettings.SaveProgress = !GameSettings.SaveProgress
        });
        _items.Add(new Item { label = () => "НАЗАД", confirm = CloseSettings });

        Show(Screen.Settings, "НАСТРОЙКИ", Gold, "Громкость, руль, кочки и жилет",
            string.Empty, 0f, 0.27f, 0.102f, "Жилет: " + VestHaptics.StatusText);
    }

    private void OpenDead()
    {
        game.Frozen = true;

        _items.Clear();
        _items.Add(new Item { label = () => "НАЧАТЬ ЗАНОВО", confirm = RestartFromMenu, enabled = () => game.CanRestart });
        _items.Add(new Item { label = () => "В ГЛАВНОЕ МЕНЮ", confirm = ToTitle });

        string body = string.Join("\n", PlayerProgress.LastSummary);
        bool broken = game.Cause == GameManager.DeathCause.SleighBroken;
        Show(Screen.Dead, broken ? "САНИ СЛОМАНЫ!" : "ДЕД ЗАМЁРЗ!", broken ? new Color(1f, 0.7f, 0.4f) : Ice, string.Empty, body, 0.36f, -0.46f, 0.18f, "W/S: выбор   Enter или крестик на руле: ОК   R: заново");
    }

    // ---------------------------------------------------------------- действия

    private void Close()
    {
        Current = Screen.None;
        if (_panel != null) _panel.SetActive(false);
    }

    private void StartRun()
    {
        Close();
        sleigh.SetFrozen(false);
        if (headTracker != null) headTracker.Recenter();
        game.Frozen = false;
        game.Restart();
        GameSettings.Save();
    }

    private void Resume()
    {
        Close();
        sleigh.SetFrozen(false);
        game.Frozen = false;
    }

    private void RestartFromMenu()
    {
        Close();
        sleigh.SetFrozen(false);
        game.Frozen = false;
        game.Restart();
    }

    /// <summary>После катсцены игра начинается заново с главного меню.</summary>
    public void ShowTitleAfterCutscene()
    {
        if (!_built) return;
        ToTitle();
    }

    private void ToTitle()
    {
        sleigh.SetFrozen(false);
        game.Frozen = false;
        game.Restart();
        OpenTitle(false);
    }

    private void CloseSettings()
    {
        GameSettings.Save();
        if (_settingsReturn == Screen.Pause) OpenPause();
        else OpenTitle(false);
    }

    private static void Quit()
    {
        GameSettings.Save();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private static string Percent(float value)
    {
        return Mathf.RoundToInt(value * 100f) + "%";
    }

    private static float Step(float value, int direction)
    {
        return Mathf.Clamp01(Mathf.Round((value + direction * 0.1f) * 10f) / 10f);
    }

    private static float StepRange(float value, int direction, float min, float max)
    {
        return Mathf.Clamp(Mathf.Round((value + direction * 0.1f) * 10f) / 10f, min, max);
    }

    // ---------------------------------------------------------------- обновление

    private void Update()
    {
        if (game == null || input == null) return;

        // Во время катсцены меню молчит: кнопки читает сама катсцена.
        if (Cutscene.Playing) return;

        // Строим панель и открываем главный экран на первом кадре: к этому времени уже отработали Start у HUD и GameManager.
        if (!_built)
        {
            Build();
            if (!_built) return;
            OpenTitle(true);
            return;
        }

        if (Current == Screen.None)
        {
            if (game.Dead)
            {
                OpenDead();
                return;
            }

            if (input.PausePressed())
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuClick();
                OpenPause();
            }
            else if (input.RestartRequested()) game.Restart();

            // Холостое чтение: чтобы удерживаемая кнопка не сработала в меню сразу после его открытия.
            input.MenuVertical();
            input.MenuHorizontal();
            input.MenuConfirm();
            input.MenuBack();
            return;
        }

        int vertical = input.MenuVertical();
        int horizontal = input.MenuHorizontal();
        bool confirm = input.MenuConfirm();
        bool back = input.MenuBack();
        bool pause = input.PausePressed();

        // Сразу после открытия кнопки не считаются (защита от случайного нажатия).
        if (Time.unscaledTime - _openTime < 0.25f) return;

        if (vertical != 0 && _items.Count > 0)
        {
            _selected = (_selected + vertical + _items.Count) % _items.Count;
            if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuMove();
            Refresh();
        }

        Item item = _items.Count > 0 ? _items[_selected] : null;
        if (item != null && horizontal != 0 && item.adjust != null)
        {
            item.adjust(horizontal);
            if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuMove();
            Refresh();
        }

        if (item != null && confirm && (item.enabled == null || item.enabled()))
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuClick();
            item.confirm();
            if (IsOpen) Refresh();
            return;
        }

        if (back || pause)
        {
            switch (Current)
            {
                case Screen.Pause:
                    if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuBack();
                    Resume();
                    break;
                case Screen.Settings:
                    if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuBack();
                    CloseSettings();
                    break;
                case Screen.Dead:
                    if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuBack();
                    ToTitle();
                    break;
            }
        }

        // В меню смерти пункты становятся активными через секунду, а по истечении таймера — автовозврат в главное меню.
        if (Current == Screen.Dead)
        {
            if (game.CanRestart != _lastCanRestart)
            {
                _lastCanRestart = game.CanRestart;
                Refresh();
            }

            float left = AutoReturnToTitleSeconds - (Time.unscaledTime - _openTime);
            if (left <= 0f)
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayMenuBack();
                ToTitle();
                return;
            }

            _footer.text = "Возврат в главное меню через " + Mathf.CeilToInt(left) + " с   |   Enter / крестик: выбрать";
        }
    }

    private void Refresh()
    {
        for (int i = 0; i < MaxItems; i++)
        {
            TextMesh text = _itemTexts[i];
            if (i >= _items.Count)
            {
                text.gameObject.SetActive(false);
                continue;
            }

            Item item = _items[i];
            bool enabled = item.enabled == null || item.enabled();
            bool selected = i == _selected;

            text.gameObject.SetActive(true);
            text.characterSize = (Current == Screen.Settings ? 0.082f : 0.10f) * 0.1f;
            text.text = item.label();
            text.transform.localPosition = new Vector3(0f, _itemsTop - i * _itemsStep, -0.02f);
            text.color = !enabled ? new Color(0.6f, 0.65f, 0.75f, 0.6f) : selected ? WorldHud.Ink : Color.white;
        }

        if (_items.Count > 0)
        {
            _highlight.gameObject.SetActive(true);
            _highlight.localPosition = new Vector3(0f, _itemsTop - _selected * _itemsStep, -0.015f);
            _highlight.localScale = new Vector3(2.3f, Mathf.Min(0.15f, _itemsStep * 0.85f), 1f);
        }
        else
        {
            _highlight.gameObject.SetActive(false);
        }

        if (Current == Screen.Settings) _footer.text = "Жилет: " + VestHaptics.StatusText;
    }
}
