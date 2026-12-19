using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// HUD в 3D: все надписи и полосы висят в воздухе перед сиденьем (как приборная панель), поэтому
/// их видно и в VR-шлеме, и на мониторе. Рисуются поверх мира, чтобы ёлки и сугробы их не закрывали.
/// Всё стоит по краям (центр свободен) и привязано к саням, а не к повороту головы. Плашек нет: яркие буквы с тёмной
/// обводкой читаются и на снегу, и на тёмном небе.
/// Ещё тут две виньетки на камере: красная вспышка при ударе и ледяная рамка, когда Дед замерзает.
/// </summary>
public class WorldHud : MonoBehaviour
{
    public GameManager game;
    public DrunkSleighController sleigh;

    [Tooltip("Где у Деда глаза (в осях саней). HUD висит перед этой точкой.")]
    public Vector3 eyeLocal = new Vector3(0f, 1.05f, 0.15f);
    [Tooltip("Расстояние от глаз до плоскости HUD, м. Чем больше, тем спокойнее для глаз в шлеме.")]
    public float hudDistance = 2.8f;
    [Tooltip("Общий масштаб HUD (надписи и расстояния между ними).")]
    public float textScale = 1.4f;

    // ---------------------------------------------------------------- шрифты

    private static readonly string[] FontNames = { "Segoe UI", "Arial", "Tahoma", "Verdana" };
    private static Font _hudFont;
    private static Font _worldFont;
    private static Material _hudTextMaterial;
    private static Material _hudOutlineMaterial;

    /// <summary>Шрифт HUD (поверх всего). Берётся системный: в нём есть русские буквы.</summary>
    public static Font HudFont
    {
        get
        {
            if (_hudFont == null)
            {
                _hudFont = Font.CreateDynamicFontFromOSFont(FontNames, 64);
                Font.textureRebuilt += OnFontRebuilt;
            }

            return _hudFont;
        }
    }

    /// <summary>Шрифт для надписей в мире (например, у знака рекорда): обычная глубина, как у объектов.</summary>
    public static Font WorldFont
    {
        get
        {
            if (_worldFont == null) _worldFont = Font.CreateDynamicFontFromOSFont(FontNames, 64);
            return _worldFont;
        }
    }

    private static void OnFontRebuilt(Font font)
    {
        if (font != _hudFont) return;
        if (_hudTextMaterial != null) _hudTextMaterial.mainTexture = font.material.mainTexture;
        if (_hudOutlineMaterial != null) _hudOutlineMaterial.mainTexture = font.material.mainTexture;
    }

    private static Material HudTextMaterial()
    {
        if (_hudTextMaterial != null) return _hudTextMaterial;

        Shader shader = Shader.Find("DrunkClaus/HudText");
        if (shader == null) shader = Shader.Find("GUI/Text Shader");
        _hudTextMaterial = new Material(shader) { mainTexture = HudFont.material.mainTexture, renderQueue = 4010 };
        return _hudTextMaterial;
    }

    /// <summary>Материал обводки: рисуется раньше самих букв (очередь ниже), иначе порядок копий текста случаен.</summary>
    private static Material HudOutlineMaterial()
    {
        if (_hudOutlineMaterial != null) return _hudOutlineMaterial;

        Shader shader = Shader.Find("DrunkClaus/HudText");
        if (shader == null) shader = Shader.Find("GUI/Text Shader");
        _hudOutlineMaterial = new Material(shader) { mainTexture = HudFont.material.mainTexture, renderQueue = 4008 };
        return _hudOutlineMaterial;
    }

    public static Material SolidMaterial(Color color, Texture texture, int queue)
    {
        Shader shader = Shader.Find("DrunkClaus/HudSolid");
        if (shader == null) shader = Shader.Find("UI/Default");
        var material = new Material(shader) { color = color, renderQueue = queue };
        if (texture != null) material.mainTexture = texture;
        return material;
    }

    /// <summary>Создаёт надпись. size примерно равен высоте строки в метрах.</summary>
    public static TextMesh MakeText(Transform parent, string name, Vector3 localPosition, float size, Color color,
        TextAnchor anchor, bool overlay, bool bold = true, bool outline = false)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;

        var mesh = go.AddComponent<TextMesh>();
        mesh.font = overlay ? HudFont : WorldFont;
        mesh.fontSize = 64;
        mesh.characterSize = size * 0.1f;
        mesh.anchor = anchor;
        mesh.alignment = anchor == TextAnchor.UpperRight || anchor == TextAnchor.MiddleRight || anchor == TextAnchor.LowerRight
            ? TextAlignment.Right
            : anchor == TextAnchor.UpperLeft || anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.LowerLeft
                ? TextAlignment.Left
                : TextAlignment.Center;
        mesh.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        mesh.color = color;
        mesh.text = string.Empty;

        var meshRenderer = go.GetComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = overlay ? (outline ? HudOutlineMaterial() : HudTextMaterial()) : WorldFont.material;
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        return mesh;
    }

    // ---------------------------------------------------------------- элементы

    /// <summary>Тёмно-синий цвет обводки и фона полос.</summary>
    public static readonly Color Ink = new Color(0.03f, 0.06f, 0.18f);
    public static readonly Color PlateColor = new Color(0.96f, 0.98f, 1f, 0.8f);

    private class Bar
    {
        public Transform back;
        public Transform fill;
        public Material fillMaterial;
        public float width;
        public float height;

        public void Set(float value, Color color)
        {
            value = Mathf.Clamp01(value);
            fill.localScale = new Vector3(Mathf.Max(0.0001f, width * value), height, 1f);
            fill.localPosition = new Vector3(-width * 0.5f + width * value * 0.5f, 0f, -0.002f);
            fillMaterial.color = color;
        }
    }

    /// <summary>Надпись с тёмной обводкой: читается и на снегу, и на тёмном небе.</summary>
    private class OutlinedText
    {
        public TextMesh main;
        public readonly TextMesh[] shadow = new TextMesh[8];
        public GameObject root;

        public void SetText(string text)
        {
            if (main.text == text) return;
            main.text = text;
            for (int i = 0; i < shadow.Length; i++) shadow[i].text = text;
        }

        public void SetColor(Color color)
        {
            color.a = main.color.a;
            main.color = color;
        }

        public void SetAlpha(Color color, float alpha)
        {
            color.a = alpha;
            main.color = color;
            Color outline = new Color(Ink.r, Ink.g, Ink.b, alpha);
            for (int i = 0; i < shadow.Length; i++) shadow[i].color = outline;
        }
    }

    private Transform _root;
    private GameObject _live;
    private Texture2D _vignette;

    private OutlinedText _score, _mult, _record, _rank, _rankNext, _missionHead, _mission, _warmLabel, _sleighLabel, _distance, _distance2, _distance3;
    private Bar _warmBar, _rankBar, _sleighBar;
    private Material _frostMaterial, _flashMaterial;
    private Camera _overlayCamera;
    private Transform _frostQuad, _flashQuad;
    private readonly List<OutlinedText> _popups = new List<OutlinedText>();

    // Кэш значений: строки пересобираются только при изменении, чтобы не мусорить в памяти (важно в VR).
    private int _lastScore = -1, _lastBest = -1, _lastMultKey = -1, _lastDistKey = -1, _lastRankKey = -1;
    private int _lastWarmKey = -1, _lastSpeedKey = -1, _lastSleighKey = -1;
    private string _lastMission, _lastMissionBonus;

    private static readonly Color Gold = new Color(1f, 0.86f, 0.25f);
    private static readonly Color Green = new Color(0.55f, 1f, 0.65f);
    private static readonly Color Orange = new Color(1f, 0.62f, 0.22f);
    private static readonly Color Ice = new Color(0.84f, 0.94f, 1f);
    private static readonly Color Lime = new Color(0.78f, 1f, 0.5f);
    private static readonly Color WarmText = new Color(1f, 0.82f, 0.5f);
    private static readonly Color ColdText = new Color(1f, 0.5f, 0.45f);

    private void Start()
    {
        BuildHud();
        BuildOverlays();
    }

    /// <summary>Корень HUD: GameMenu ставит своё меню в ту же точку.</summary>
    public Transform Root => _root;

    private void BuildHud()
    {
        _root = new GameObject("WorldHud").transform;
        _root.SetParent(sleigh.transform, false);
        _root.localPosition = eyeLocal + Vector3.forward * hudDistance;
        _root.localRotation = Quaternion.identity;
        _root.localScale = Vector3.one * textScale;

        _live = new GameObject("Live");
        _live.transform.SetParent(_root, false);
        Transform t = _live.transform;

        // ----- верхний левый угол: счёт, множитель, рекорд.
        _score = Label(t, "Score", new Vector3(-1.9f, 1.06f, 0f), 0.27f, Gold, TextAnchor.UpperLeft);
        _mult = Label(t, "Multiplier", new Vector3(-1.9f, 0.72f, 0f), 0.115f, Orange, TextAnchor.UpperLeft);
        _record = Label(t, "Record", new Vector3(-1.9f, 0.53f, 0f), 0.095f, Ice, TextAnchor.UpperLeft, false);

        // ----- верхний правый угол: ранг и задание.
        _rank = Label(t, "Rank", new Vector3(1.9f, 1.07f, 0f), 0.13f, Green, TextAnchor.UpperRight);
        _rankNext = Label(t, "RankNext", new Vector3(1.9f, 0.9f, 0f), 0.095f, Ice, TextAnchor.UpperRight, false);
        _rankBar = MakeBar(t, new Vector3(1.42f, 0.74f, 0f), 0.96f, 0.04f);

        _missionHead = Label(t, "MissionHead", new Vector3(1.9f, 0.6f, 0f), 0.09f, Ice, TextAnchor.UpperRight, false);
        _mission = Label(t, "Mission", new Vector3(1.9f, 0.48f, 0f), 0.118f, Lime, TextAnchor.UpperRight);

        // ----- левый край над теплом: прочность саней.
        _sleighLabel = Label(t, "SleighLabel", new Vector3(-1.9f, -0.30f, 0f), 0.115f, Color.white, TextAnchor.UpperLeft);
        _sleighBar = MakeBar(t, new Vector3(-1.2f, -0.54f, 0f), 1.4f, 0.085f);

        // ----- нижний левый угол: тепло.
        _warmLabel = Label(t, "WarmLabel", new Vector3(-1.9f, -0.62f, 0f), 0.115f, WarmText, TextAnchor.UpperLeft);
        _warmBar = MakeBar(t, new Vector3(-1.2f, -0.88f, 0f), 1.4f, 0.085f);

        // ----- нижний правый угол: дистанция и скорость.
        _distance = Label(t, "Distance", new Vector3(1.9f, -0.62f, 0f), 0.115f, Color.white, TextAnchor.UpperRight);
        _distance2 = Label(t, "ToVillage", new Vector3(1.9f, -0.78f, 0f), 0.1f, Ice, TextAnchor.UpperRight, false);
        _distance3 = Label(t, "Gifts", new Vector3(1.9f, -0.91f, 0f), 0.1f, Ice, TextAnchor.UpperRight, false);

        // ----- всплывающие сообщения: сверху по центру, с тёмной обводкой.
        for (int i = 0; i < 3; i++) _popups.Add(MakeOutlined(t, "Popup" + i, new Vector3(0f, 0.74f - i * 0.16f, 0f), 0.1f));
    }

    /// <summary>Подпись без плашки: цветные буквы и тёмная обводка из восьми копий.</summary>
    private static OutlinedText Label(Transform parent, string name, Vector3 position, float size, Color fill, TextAnchor anchor, bool bold = true)
    {
        var text = new OutlinedText { root = new GameObject(name) };
        text.root.transform.SetParent(parent, false);
        text.root.transform.localPosition = position;

        float d = size * 0.055f;
        for (int i = 0; i < 8; i++)
        {
            float angle = i * Mathf.PI * 0.25f;
            Vector3 offset = new Vector3(Mathf.Cos(angle) * d, Mathf.Sin(angle) * d, 0.002f);
            text.shadow[i] = MakeText(text.root.transform, "Outline" + i, offset, size, Ink, anchor, true, bold, true);
        }

        text.main = MakeText(text.root.transform, "Text", Vector3.zero, size, fill, anchor, true, bold);
        return text;
    }

    private OutlinedText MakeOutlined(Transform parent, string name, Vector3 position, float size)
    {
        return Label(parent, name, position, size, Color.white, TextAnchor.MiddleCenter);
    }

    private static Bar MakeBar(Transform parent, Vector3 position, float width, float height)
    {
        var bar = new Bar { width = width, height = height };

        var holder = new GameObject("Bar");
        holder.transform.SetParent(parent, false);
        holder.transform.localPosition = position;
        bar.back = holder.transform;

        MakeQuad(holder.transform, "Back", Vector3.zero, new Vector3(width + 0.03f, height + 0.03f, 1f), SolidMaterial(new Color(0.03f, 0.06f, 0.18f, 0.8f), null, 3996));

        bar.fillMaterial = SolidMaterial(Color.white, null, 3997);
        bar.fill = MakeQuad(holder.transform, "Fill", Vector3.zero, new Vector3(width, height, 1f), bar.fillMaterial);
        return bar;
    }

    public static Transform MakeQuad(Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        DestroyImmediate(quad.GetComponent<Collider>());
        quad.transform.SetParent(parent, false);
        quad.transform.localPosition = localPosition;
        quad.transform.localScale = localScale;

        var meshRenderer = quad.GetComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        return quad.transform;
    }

    /// <summary>Две виньетки перед камерой: красная при ударе и ледяная при холоде.</summary>
    private void BuildOverlays()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        _vignette = new Texture2D(128, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 128; y++)
        {
            for (int x = 0; x < 128; x++)
            {
                float dx = (x - 63.5f) / 63.5f;
                float dy = (y - 63.5f) / 63.5f;
                float r = Mathf.Sqrt(dx * dx + dy * dy) / 1.2f;
                float a = Mathf.SmoothStep(0.12f, 0.85f, r);
                _vignette.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }

        _vignette.Apply();

        _frostMaterial = SolidMaterial(new Color(0.55f, 0.82f, 1f, 0f), _vignette, 3990);
        _flashMaterial = SolidMaterial(new Color(1f, 0.1f, 0.1f, 0f), _vignette, 3991);

        _overlayCamera = cam;
        _frostQuad = MakeQuad(cam.transform, "FrostOverlay", new Vector3(0f, 0f, 0.4f), Vector3.one, _frostMaterial);
        _flashQuad = MakeQuad(cam.transform, "FlashOverlay", new Vector3(0f, 0f, 0.39f), Vector3.one, _flashMaterial);
    }

    /// <summary>Виньетка должна накрывать ровно то, что видит камера (на мониторе и в шлеме поле зрения разное).</summary>
    private void FitOverlays()
    {
        if (_overlayCamera == null || _frostQuad == null) return;

        float fov = Mathf.Max(_overlayCamera.fieldOfView, 85f);
        float height = 2f * 0.4f * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * 1.08f;
        float width = height * Mathf.Max(_overlayCamera.aspect, 1.5f);
        _frostQuad.localScale = new Vector3(width, height, 1f);
        _flashQuad.localScale = new Vector3(width * 0.97f, height * 0.97f, 1f);
        _flashQuad.localPosition = new Vector3(0f, 0f, 0.39f);
    }

    // ---------------------------------------------------------------- обновление

    private void LateUpdate()
    {
        if (game == null || sleigh == null || _root == null) return;

        // Пока открыто меню, обычный HUD прячем, чтобы надписи не наслаивались.
        bool menuOpen = (GameMenu.Instance != null && GameMenu.Instance.IsOpen) || Cutscene.Playing;
        if (_live.activeSelf == menuOpen) _live.SetActive(!menuOpen);

        if (!menuOpen)
        {
            UpdateTexts();
            UpdateBars();
            UpdatePopups();
        }

        UpdateOverlays();
    }

    private static void SetText(TextMesh mesh, string text)
    {
        if (mesh.text != text) mesh.text = text;
    }

    private void UpdateTexts()
    {
        if (game.Score != _lastScore)
        {
            _lastScore = game.Score;
            _score.SetText("СЧЁТ  " + _lastScore);
        }

        // Рекорд показываем только при включённом сохранении: иначе игра каждый раз с нуля.
        int bestKey = GameSettings.SaveProgress ? GameManager.BestScore * 7 + Mathf.RoundToInt(GameManager.BestDistance) : -2;
        if (bestKey != _lastBest)
        {
            _lastBest = bestKey;
            _record.SetText(bestKey == -2 ? string.Empty : "рекорд " + GameManager.BestScore + "  ·  лучший заезд " + Mathf.RoundToInt(GameManager.BestDistance) + " м");
        }

        int multKey = Mathf.RoundToInt(game.Multiplier * 10f) * 1000 + game.ComboLevel * 10 + (game.MugTimeLeft > 0f ? 1 : 0);
        if (multKey != _lastMultKey)
        {
            _lastMultKey = multKey;
            string text = "x" + game.Multiplier.ToString("0.0");
            if (game.MugTimeLeft > 0f) text += "  вино x2";
            _mult.SetText(text);
        }

        if (game.MissionText != _lastMission || game.MissionBonus != _lastMissionBonus)
        {
            _lastMission = game.MissionText;
            _lastMissionBonus = game.MissionBonus;
            _missionHead.SetText("ЗАДАНИЕ   " + game.MissionBonus);
            _mission.SetText(game.MissionText);
        }

        int rankKey = game.RankIndexNow * 100000 + game.PointsToNextRank;
        if (rankKey != _lastRankKey)
        {
            _lastRankKey = rankKey;
            _rank.SetText(game.RankName);
            _rankNext.SetText(game.PointsToNextRank > 0 ? "до «" + game.NextRankName + "»: " + game.PointsToNextRank : "высший ранг!");
        }

        int warmKey = Mathf.RoundToInt(game.Warmth * 100f);
        if (warmKey != _lastWarmKey)
        {
            _lastWarmKey = warmKey;
            _warmLabel.SetText((game.Warmth < 0.25f ? "ХОЛОДНО!  " : "ТЕПЛО  ") + warmKey + "%");
            _warmLabel.SetColor(game.Warmth < 0.25f ? ColdText : WarmText);
        }

        int sleighKey = Mathf.CeilToInt(game.SleighHealth * 100f);
        if (sleighKey != _lastSleighKey)
        {
            _lastSleighKey = sleighKey;
            _sleighLabel.SetText((game.SleighHealth < 0.25f ? "САНИ ЛОМАЮТСЯ!  " : "САНИ  ") + sleighKey + "%");
            _sleighLabel.SetColor(game.SleighHealth < 0.25f ? ColdText : game.SleighHealth < 0.5f ? Orange : Color.white);
        }

        int speedKey = Mathf.RoundToInt(sleigh.Speed * 3.6f) + Mathf.RoundToInt(game.Distance) * 1000;
        if (speedKey != _lastSpeedKey)
        {
            _lastSpeedKey = speedKey;
            _distance.SetText(Mathf.RoundToInt(game.Distance) + " м  ·  " + Mathf.RoundToInt(sleigh.Speed * 3.6f) + " км/ч");
        }

        int distanceKey = Mathf.Clamp(Mathf.RoundToInt(game.ToVillage), 0, 999) * 1000 + game.Gifts;
        if (distanceKey != _lastDistKey)
        {
            _lastDistKey = distanceKey;
            _distance2.SetText("до деревни " + Mathf.Max(0, Mathf.RoundToInt(game.ToVillage)) + " м");
            _distance3.SetText("подарков " + game.Gifts);
        }
    }

    private void UpdateBars()
    {
        float warm = game.Warmth;
        Color warmColor = Color.Lerp(new Color(0.2f, 0.5f, 0.95f), new Color(1f, 0.55f, 0.1f), warm);
        if (warm < 0.25f && Mathf.Repeat(Time.time * 3f, 1f) < 0.5f) warmColor = new Color(0.9f, 0.1f, 0.1f);
        _warmBar.Set(warm, warmColor);
        float hull = game.SleighHealth;
        Color hullColor = hull > 0.5f ? Color.Lerp(new Color(0.95f, 0.8f, 0.2f), new Color(0.3f, 0.85f, 0.35f), (hull - 0.5f) * 2f)
            : Color.Lerp(new Color(0.9f, 0.15f, 0.1f), new Color(0.95f, 0.8f, 0.2f), hull * 2f);
        if (hull < 0.25f && Mathf.Repeat(Time.time * 3f, 1f) < 0.5f) hullColor = new Color(1f, 0.95f, 0.9f);
        _sleighBar.Set(hull, hullColor);
        _rankBar.Set(game.RankProgress, new Color(0.15f, 0.65f, 0.3f));
    }

    private void UpdatePopups()
    {
        IReadOnlyList<GameManager.HudPopup> list = game.Popups;
        for (int i = 0; i < _popups.Count; i++)
        {
            OutlinedText popupText = _popups[i];
            if (game.Dead || i >= list.Count)
            {
                if (popupText.root.activeSelf) popupText.root.SetActive(false);
                continue;
            }

            GameManager.HudPopup popup = list[i];
            float age = Time.time - popup.start;
            float alpha = Mathf.Clamp01((popup.life - age) / 0.5f) * Mathf.Clamp01(age / 0.08f + 0.3f);

            if (!popupText.root.activeSelf) popupText.root.SetActive(true);
            popupText.SetText(popup.text);
            popupText.SetAlpha(popup.color, alpha);
            popupText.root.transform.localScale = Vector3.one * (Mathf.Min(popup.size, 40f) / 24f * Mathf.Clamp(24f / Mathf.Max(1, popup.text.Length), 0.55f, 1f));
        }
    }

    private void UpdateOverlays()
    {
        if (_frostMaterial == null) return;

        FitOverlays();
        if (Cutscene.Playing)
        {
            _frostMaterial.color = new Color(_frostMaterial.color.r, _frostMaterial.color.g, _frostMaterial.color.b, 0f);
            _flashMaterial.color = new Color(_flashMaterial.color.r, _flashMaterial.color.g, _flashMaterial.color.b, 0f);
            return;
        }

        Color frost = _frostMaterial.color;
        frost.a = Mathf.Clamp01(game.FrostAmount * 0.9f);
        _frostMaterial.color = frost;

        Color flash = _flashMaterial.color;
        flash.a = game.FlashAmount * 0.65f;
        _flashMaterial.color = flash;
    }
}
