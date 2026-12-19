using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Прогресс игрока между запусками (PlayerPrefs): зачем возвращаться в игру.
///  - Опыт и уровни ("Стажёр Деда Мороза" ... "Главный Дед Полюса"): опыт даётся за каждый заезд.
///  - Окраски саней: новая открывается с новым уровнем, выбираются в главном меню.
///  - Задание дня: новая цель каждый день (подарки, дистанция, "впритирку" или очки), награда опытом.
///  - Серия дней подряд, сколько подарков доставлено за всё время, рекорды.
///  - После заезда показывается сводка: что получено, сколько не хватило до рекорда и до уровня.
/// </summary>
public static class PlayerProgress
{
    private const string XpKey = "DC_Xp";
    private const string TotalGiftsKey = "DC_TotalGifts";
    private const string TotalMetersKey = "DC_TotalMeters";
    private const string RunsKey = "DC_Runs";
    private const string LastDayKey = "DC_LastDay";
    private const string StreakKey = "DC_Streak";
    private const string DailyDoneKey = "DC_DailyDone";
    private const string DailyBestKey = "DC_DailyBest";
    private const string DailyBestDayKey = "DC_DailyBestDay";
    private const string SkinKey = "DC_Skin";
    private const string AchKey = "DC_Ach";

    public const int DailyRewardXp = 150;

    /// <summary>
    /// Сохранять ли прогресс между заездами (настройка "СОХРАНЯТЬ ПРОГРЕСС", по умолчанию выключена).
    /// Если выключено: опыт, уровни, задание дня, достижения и серия дней не работают, на диск ничего не пишется,
    /// все значения всегда нулевые, то есть каждая игра начинается с чистого листа.
    /// </summary>
    public static bool Enabled => GameSettings.SaveProgress;

    /// <summary>Обёртка над PlayerPrefs: при выключенном сохранении ничего не читает и не пишет.</summary>
    private static class Store
    {
        public static int GetInt(string key, int fallback) { return Enabled ? PlayerPrefs.GetInt(key, fallback) : fallback; }
        public static void SetInt(string key, int value) { if (Enabled) PlayerPrefs.SetInt(key, value); }
        public static void Save() { if (Enabled) PlayerPrefs.Save(); }
    }

    private static readonly int[] LevelXp = { 0, 150, 400, 800, 1400, 2200, 3200, 4500, 6200 };

    private static readonly string[] LevelNames =
    {
        "Стажёр Деда Мороза", "Почтальон Мороз", "Курьер Метели", "Ямщик Полюса", "Хранитель Рождества",
        "Дед-Ветеран", "Мастер Заноса", "Легенда Склона", "Главный Дед Полюса"
    };

    private class Skin
    {
        public string name;
        public Color color;
        public int level;
    }

    // Окраска открывается на уровне, который указан в последней колонке (0 = сразу).
    private static readonly Skin[] Skins =
    {
        new Skin { name = "Классика", color = new Color(0.78f, 0.08f, 0.08f), level = 0 },
        new Skin { name = "Изумруд", color = new Color(0.05f, 0.5f, 0.22f), level = 1 },
        new Skin { name = "Ледяная", color = new Color(0.22f, 0.5f, 0.95f), level = 2 },
        new Skin { name = "Золотая", color = new Color(0.92f, 0.68f, 0.1f), level = 3 },
        new Skin { name = "Полярная ночь", color = new Color(0.3f, 0.14f, 0.55f), level = 4 },
        new Skin { name = "Малиновая", color = new Color(0.9f, 0.15f, 0.45f), level = 5 },
        new Skin { name = "Чёрный лёд", color = new Color(0.1f, 0.1f, 0.14f), level = 6 },
    };

    /// <summary>Материал, которым покрашены сани (не пальто Деда). Его создаёт DrunkClausBootstrap.</summary>
    public static Material SleighPaint { get; set; }

    // ---------------------------------------------------------------- опыт и уровни

    public static int Xp => Store.GetInt(XpKey, 0);

    public static int LevelOf(int xp)
    {
        int level = 0;
        for (int i = 0; i < LevelXp.Length; i++)
        {
            if (xp >= LevelXp[i]) level = i;
        }

        return level;
    }

    public static int Level => LevelOf(Xp);
    public static string LevelName => LevelNames[Mathf.Min(Level, LevelNames.Length - 1)];
    public static bool MaxLevel => Level >= LevelXp.Length - 1;
    public static int XpToNextLevel => MaxLevel ? 0 : LevelXp[Level + 1] - Xp;

    // ---------------------------------------------------------------- окраски

    public static int SkinCount => Skins.Length;
    /// <summary>Все окраски доступны сразу: цвет саней выбирается в главном меню до начала игры.</summary>
    public static int UnlockedSkins => Skins.Length;

    // Выбранный цвет живёт в памяти до закрытия игры; на диск он пишется только при включённом сохранении.
    private static int _skinInMemory = -1;

    public static int SelectedSkin
    {
        get
        {
            if (_skinInMemory < 0) _skinInMemory = Enabled ? PlayerPrefs.GetInt(SkinKey, 0) : 0;
            return Mathf.Clamp(_skinInMemory, 0, Skins.Length - 1);
        }
        private set
        {
            _skinInMemory = value;
            if (Enabled) PlayerPrefs.SetInt(SkinKey, value);
        }
    }

    public static string SkinName => Skins[SelectedSkin].name;

    public static void CycleSkin(int direction)
    {
        SelectedSkin = (SelectedSkin + direction + Skins.Length) % Skins.Length;
        ApplySkin();
        Store.Save();
    }

    public static void ApplySkin()
    {
        if (SleighPaint == null) return;
        SleighPaint.color = Skins[SelectedSkin].color;
    }

    // ---------------------------------------------------------------- общая статистика

    public static int TotalGifts => Store.GetInt(TotalGiftsKey, 0);
    public static int TotalMeters => Store.GetInt(TotalMetersKey, 0);
    public static int Runs => Store.GetInt(RunsKey, 0);
    public static int Streak => Store.GetInt(StreakKey, 0);

    private static int Today => (int)(DateTime.Now.Date - new DateTime(2024, 1, 1)).TotalDays;

    /// <summary>Вызывается при запуске игры: считает дни подряд.</summary>
    public static void TouchDay()
    {
        if (!Enabled) return;
        int today = Today;
        int last = Store.GetInt(LastDayKey, -100);
        if (last == today) return;

        int streak = Store.GetInt(StreakKey, 0);
        streak = last == today - 1 ? streak + 1 : 1;
        Store.SetInt(StreakKey, streak);
        Store.SetInt(LastDayKey, today);
        Store.Save();
    }

    // ---------------------------------------------------------------- задание дня

    public struct Daily
    {
        public int kind;   // 0 подарки, 1 дистанция, 2 впритирку, 3 очки
        public int goal;
    }

    public static Daily TodayGoal
    {
        get
        {
            var rng = new System.Random(Today * 7919 + 13);
            int kind = rng.Next(4);
            int[][] goals =
            {
                new[] { 10, 12, 15 },
                new[] { 350, 450, 600 },
                new[] { 6, 8, 10 },
                new[] { 1500, 2500, 3500 },
            };
            return new Daily { kind = kind, goal = goals[kind][rng.Next(3)] };
        }
    }

    public static bool DailyDone => Store.GetInt(DailyDoneKey, -1) == Today;

    /// <summary>Лучший результат за сегодня по цели дня.</summary>
    public static int DailyBest => Store.GetInt(DailyBestDayKey, -1) == Today ? Store.GetInt(DailyBestKey, 0) : 0;

    public static string DailyText
    {
        get
        {
            Daily d = TodayGoal;
            switch (d.kind)
            {
                case 0: return "Собери " + d.goal + " подарков за один заезд";
                case 1: return "Проедь " + d.goal + " м за один заезд";
                case 2: return "Проскочи впритирку к ёлкам " + d.goal + " раз за заезд";
                default: return "Набери " + d.goal + " очков за один заезд";
            }
        }
    }

    public static string DailyLine
    {
        get
        {
            Daily d = TodayGoal;
            return "Задание дня: " + DailyText + (DailyDone ? "  (выполнено!)" : "  (" + Mathf.Min(DailyBest, d.goal) + " из " + d.goal + ")");
        }
    }

    private static int Metric(GameManager game, int kind)
    {
        switch (kind)
        {
            case 0: return game.Gifts;
            case 1: return Mathf.RoundToInt(game.Distance);
            case 2: return game.NearMisses;
            default: return game.Score;
        }
    }

    /// <summary>
    /// Вызывается во время заезда. Возвращает true один раз, когда задание дня только что выполнено
    /// (опыт за него начисляется сразу).
    /// </summary>
    public static bool CheckDaily(GameManager game)
    {
        if (!Enabled) return false;
        Daily d = TodayGoal;
        int value = Metric(game, d.kind);
        if (value > DailyBest)
        {
            Store.SetInt(DailyBestDayKey, Today);
            Store.SetInt(DailyBestKey, value);
        }

        if (DailyDone || value < d.goal) return false;

        Store.SetInt(DailyDoneKey, Today);
        Store.SetInt(XpKey, Xp + DailyRewardXp);
        Store.Save();
        return true;
    }

    // ---------------------------------------------------------------- достижения

    public const int AchievementXp = 100;

    private class Achievement
    {
        public string name;
        public Func<GameManager, bool> done;
    }

    private static readonly Achievement[] Achievements =
    {
        new Achievement { name = "Первый подарок", done = g => g.Gifts >= 1 },
        new Achievement { name = "Золотая лихорадка", done = g => g.GoldGifts >= 1 },
        new Achievement { name = "Первая деревня", done = g => g.Villages >= 1 },
        new Achievement { name = "Три деревни за заезд", done = g => g.Villages >= 3 },
        new Achievement { name = "Далёкая дорога 500 м", done = g => g.Distance >= 500f },
        new Achievement { name = "Бесстрашный 300 м", done = g => g.Distance >= 300f && g.Hits == 0 },
        new Achievement { name = "Серия из 10", done = g => g.Combo >= 10 },
        new Achievement { name = "Ювелир", done = g => g.NearMisses >= 10 },
        new Achievement { name = "Сто подарков", done = g => TotalGifts + g.Gifts >= 100 },
        new Achievement { name = "Мастер 5000 очков", done = g => g.Score >= 5000 },
    };

    private static int _runAchievements;
    private static int _levelAtRunStart = -1;

    public static int AchievementCount => Achievements.Length;

    public static int AchievementsUnlocked
    {
        get
        {
            int mask = Store.GetInt(AchKey, 0);
            int n = 0;
            for (int i = 0; i < Achievements.Length; i++) if ((mask & (1 << i)) != 0) n++;
            return n;
        }
    }

    public static void BeginRun()
    {
        _runAchievements = 0;
        _levelAtRunStart = Level;
    }

    /// <summary>Открывает одно новое достижение за вызов (опыт сразу). Возвращает его название или null.</summary>
    public static string CheckAchievements(GameManager game)
    {
        if (!Enabled) return null;
        int mask = Store.GetInt(AchKey, 0);
        for (int i = 0; i < Achievements.Length; i++)
        {
            if ((mask & (1 << i)) != 0) continue;
            if (!Achievements[i].done(game)) continue;

            Store.SetInt(AchKey, mask | (1 << i));
            Store.SetInt(XpKey, Xp + AchievementXp);
            Store.Save();
            _runAchievements++;
            return Achievements[i].name;
        }

        return null;
    }

    /// <summary>Название ближайшего ещё не открытого достижения, чтобы было к чему стремиться.</summary>
    public static string NextAchievement
    {
        get
        {
            int mask = Store.GetInt(AchKey, 0);
            for (int i = 0; i < Achievements.Length; i++) if ((mask & (1 << i)) == 0) return Achievements[i].name;
            return null;
        }
    }

    // ---------------------------------------------------------------- итог заезда

    /// <summary>Строки для экрана "Дед замёрз". Заполняется в OnRunEnd.</summary>
    public static readonly List<string> LastSummary = new List<string>();
    public static bool LastLevelUp { get; private set; }

    /// <summary>Бонус опыта за дни подряд: +10% за каждый день серии, до +50%.</summary>
    public static float StreakBonus => Mathf.Clamp(Streak - 1, 0, 5) * 0.1f;

    public static int RunXp(GameManager game)
    {
        int baseXp = game.Score / 12 + game.Gifts * 4 + Mathf.RoundToInt(game.Distance / 25f) + game.Villages * 40;
        return Mathf.RoundToInt(baseXp * (1f + StreakBonus));
    }

    public static void OnRunEnd(GameManager game, bool newRecord, float bestDistanceBefore)
    {
        LastSummary.Clear();
        LastLevelUp = false;

        // Без сохранения: короткая сводка, ничего не копится, следующая игра начнётся с нуля.
        if (!Enabled)
        {
            LastSummary.Add("Счёт " + game.Score);
            LastSummary.Add("Проехал " + Mathf.RoundToInt(game.Distance) + " м,  подарков " + game.Gifts + ",  деревень " + game.Villages);
            LastSummary.Add("Очки не сохраняются: новая игра начнётся с нуля");
            return;
        }

        int levelBefore = _levelAtRunStart >= 0 ? _levelAtRunStart : Level;
        int gain = RunXp(game);
        Store.SetInt(XpKey, Xp + gain);
        Store.SetInt(TotalGiftsKey, TotalGifts + game.Gifts);
        Store.SetInt(TotalMetersKey, TotalMeters + Mathf.RoundToInt(game.Distance));
        Store.SetInt(RunsKey, Runs + 1);
        CheckDaily(game);
        while (CheckAchievements(game) != null) { }
        Store.Save();

        int levelAfter = Level;

        string record = newRecord ? "НОВЫЙ РЕКОРД!" : "рекорд " + GameManager.BestScore;
        LastSummary.Add("Счёт " + game.Score + "   (" + record + ")");
        LastSummary.Add("Проехал " + Mathf.RoundToInt(game.Distance) + " м,  подарков " + game.Gifts + ",  деревень " + game.Villages);

        if (levelAfter > levelBefore)
        {
            LastLevelUp = true;
            LastSummary.Add("НОВЫЙ УРОВЕНЬ: " + LevelName + "!");
        }
        else
        {
            LastSummary.Add("+" + gain + " опыта" + (StreakBonus > 0f ? " (серия дней +" + Mathf.RoundToInt(StreakBonus * 100f) + "%)" : string.Empty) + ".  Уровень " + (levelAfter + 1) + " «" + LevelName + "»"
                + (MaxLevel ? string.Empty : ", до следующего " + XpToNextLevel));
        }

        if (_runAchievements > 0)
        {
            LastSummary.Add("Новых достижений: " + _runAchievements + "  (всего " + AchievementsUnlocked + " из " + AchievementCount + ")");
        }

        float missing = bestDistanceBefore - game.Distance;
        if (!newRecord && missing > 0f && missing < 200f)
        {
            LastSummary.Add("До рекорда дистанции не хватило всего " + Mathf.RoundToInt(missing) + " м. Ещё заезд?");
        }
        else if (DailyDone)
        {
            LastSummary.Add("Задание дня выполнено! Завтра будет новое.");
        }
        else
        {
            Daily d = TodayGoal;
            LastSummary.Add("Задание дня: " + DailyText + " (" + Mathf.Min(DailyBest, d.goal) + " из " + d.goal + ")");
        }
    }

    /// <summary>Сколько подарков осталось до ближайшей отметки "доставлено детям".</summary>
    public static string GiftMilestoneText
    {
        get
        {
            int[] marks = { 25, 50, 100, 250, 500, 1000, 2500, 5000 };
            int total = TotalGifts;
            for (int i = 0; i < marks.Length; i++)
            {
                if (total < marks[i]) return "доставлено подарков " + total + " (до " + marks[i] + ": ещё " + (marks[i] - total) + ")";
            }

            return "доставлено подарков " + total;
        }
    }
}
