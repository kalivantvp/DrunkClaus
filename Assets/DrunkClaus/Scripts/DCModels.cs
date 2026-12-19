using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Загрузка моделей, сделанных в Blender (Resources/Models/*.fbx).
/// У всех моделей одинаковые слоты материалов: DC_Vertex (цвет из вершин), DC_Shiny (глянец/металл),
/// DC_Glow (светится), DC_Paint (красится из меню), DC_Nose (нос Рудольфа). Здесь они превращаются в настоящие материалы.
/// </summary>
public static class DCModels
{
    private static readonly Dictionary<string, Material> Slots = new Dictionary<string, Material>();
    private static readonly Dictionary<string, GameObject> Prefabs = new Dictionary<string, GameObject>();
    private static Shader _shader;

    public static bool Available
    {
        get { return GetShader() != null; }
    }

    private static Shader GetShader()
    {
        if (_shader == null) _shader = Shader.Find("DrunkClaus/Painted");
        return _shader;
    }

    /// <summary>Общий материал слота. Для DC_Paint лучше делать копию через PaintCopy.</summary>
    public static Material Slot(string name)
    {
        if (Slots.TryGetValue(name, out Material cached) && cached != null) return cached;

        Shader shader = GetShader();
        Material m;
        if (shader != null)
        {
            m = new Material(shader);
        }
        else
        {
            m = SlopeWorld.MakeMaterial(Color.white, 0.2f);
        }

        m.name = name;
        m.enableInstancing = true;
        switch (name)
        {
            case "DC_Shiny":
                Set(m, "_Glossiness", 0.72f);
                Set(m, "_Metallic", 0.55f);
                Set(m, "_DetailStrength", 0.1f);
                Set(m, "_RimStrength", 0.15f);
                break;
            case "DC_Glow":
                Set(m, "_Emission", 1.5f);
                Set(m, "_Glossiness", 0.5f);
                Set(m, "_DetailStrength", 0f);
                Set(m, "_RimStrength", 0f);
                break;
            case "DC_Nose":
                Set(m, "_Glossiness", 0.6f);
                Set(m, "_DetailStrength", 0f);
                m.color = new Color(1f, 0.15f, 0.1f);
                Set(m, "_Emission", 1.2f);
                break;
            case "DC_Paint":
                Set(m, "_Glossiness", 0.35f);
                Set(m, "_DetailStrength", 0.12f);
                m.color = new Color(0.8f, 0.08f, 0.08f);
                break;
            default:
                Set(m, "_Glossiness", 0.04f);
                Set(m, "_RimStrength", 0.14f);
                break;
        }

        Slots[name] = m;
        return m;
    }

    /// <summary>Копия слота DC_Paint с нужным цветом (скин саней, цвет Деда).</summary>
    public static Material PaintCopy(Color color, float glossiness = 0.4f)
    {
        var m = new Material(Slot("DC_Paint")) { color = color };
        Set(m, "_Glossiness", glossiness);
        return m;
    }

    private static void Set(Material m, string prop, float value)
    {
        if (m.HasProperty(prop)) m.SetFloat(prop, value);
    }

    public static GameObject LoadPrefab(string model)
    {
        if (Prefabs.TryGetValue(model, out GameObject cached)) return cached;
        GameObject prefab = Resources.Load<GameObject>("Models/" + model);
        Prefabs[model] = prefab;
        return prefab;
    }

    public static bool Exists(string model)
    {
        return LoadPrefab(model) != null;
    }

    /// <summary>
    /// Ставит модель под parent. Материалы заменяются по именам слотов, тени выключены (дёшево для VR).
    /// Возвращает null, если модели нет (тогда вызывающий код рисует запасной вариант из примитивов).
    /// </summary>
    public static GameObject Spawn(string model, Transform parent, Vector3 localPosition, Quaternion localRotation,
        float scale = 1f, bool castShadows = false)
    {
        GameObject prefab = LoadPrefab(model);
        if (prefab == null || !Available) return null;

        GameObject go = Object.Instantiate(prefab, parent, false);
        go.name = model;
        go.transform.localPosition = localPosition;
        go.transform.localRotation = localRotation * prefab.transform.localRotation;
        go.transform.localScale = Vector3.one * scale;
        Apply(go, castShadows);
        return go;
    }

    /// <summary>Заменяет материалы у всех рендереров на слоты по имени.</summary>
    public static void Apply(GameObject root, bool castShadows = false)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            Material[] src = r.sharedMaterials;
            var dst = new Material[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                string n = src[i] != null ? src[i].name : "DC_Vertex";
                dst[i] = Slot(SlotOf(n));
            }

            r.sharedMaterials = dst;
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }

    /// <summary>Подставляет свой материал вместо слота DC_Paint (цвет саней из меню).</summary>
    public static void SetPaint(GameObject root, Material paint)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && mats[i].name == "DC_Paint")
                {
                    mats[i] = paint;
                    changed = true;
                }
            }

            if (changed) r.sharedMaterials = mats;
        }
    }

    public static string SlotOf(string materialName)
    {
        if (materialName.StartsWith("DC_Shiny")) return "DC_Shiny";
        if (materialName.StartsWith("DC_Glow")) return "DC_Glow";
        if (materialName.StartsWith("DC_Paint")) return "DC_Paint";
        if (materialName.StartsWith("DC_Nose")) return "DC_Nose";
        return "DC_Vertex";
    }

    /// <summary>Находит часть модели по имени (для суставов и анимации).</summary>
    public static Transform Find(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == name) return t;
        }

        return null;
    }
}
