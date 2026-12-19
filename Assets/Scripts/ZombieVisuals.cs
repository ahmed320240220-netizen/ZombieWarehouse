using System.Collections.Generic;
using UnityEngine;

// =====================================================================================================
//  VisualKit - small shared toolbox used by ZombieVisuals, WeaponVisuals and BloodEffects.
//  Everything is generated at runtime (textures, normal maps, materials, meshes from primitives), so the
//  new visuals work without rebuilding the scene and without importing any asset.
// =====================================================================================================
public static class VisualKit
{
    public delegate void PixelFn(int x, int y, float u, float v, out Color c, out float h);

    static Material template;
    static readonly Dictionary<PrimitiveType, Mesh> meshes = new Dictionary<PrimitiveType, Mesh>();

    // ------------------------------------------------------------ materials
    /// <summary>The default material of a primitive = the right "Lit" shader for the active render pipeline.</summary>
    public static Material Template()
    {
        if (template == null)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            template = g.GetComponent<Renderer>().sharedMaterial;
            UnityEngine.Object.Destroy(g);
        }
        return template;
    }

    public static Material Make(Color c, float smooth, float metal, Texture2D tex = null, Texture2D normal = null,
                                float bump = 1f, float glow = 0f)
    {
        Material m = new Material(Template());
        m.color = c;
        if (tex != null) m.mainTexture = tex;
        if (normal != null && m.HasProperty("_BumpMap"))
        {
            m.SetTexture("_BumpMap", normal);
            m.EnableKeyword("_NORMALMAP");
            if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bump);
        }
        SetSurface(m, smooth, metal);
        if (glow > 0f) SetGlow(m, c, glow);
        return m;
    }

    public static void SetSurface(Material m, float smooth, float metal)
    {
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
    }

    public static void SetGlow(Material m, Color c, float k)
    {
        if (m == null) return;
        m.EnableKeyword("_EMISSION");
        SetEmission(m, c, k);
    }

    /// <summary>Changes the emission colour only (cheap, safe to call every frame once SetGlow enabled the keyword).</summary>
    public static void SetEmission(Material m, Color c, float k)
    {
        if (m != null && m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", c * k);
    }

    // ------------------------------------------------------------ meshes / parts
    public static Mesh PrimMesh(PrimitiveType t)
    {
        Mesh m;
        if (meshes.TryGetValue(t, out m) && m != null) return m;
        GameObject g = GameObject.CreatePrimitive(t);
        m = g.GetComponent<MeshFilter>().sharedMesh;
        UnityEngine.Object.Destroy(g);
        meshes[t] = m;
        return m;
    }

    /// <summary>A visual-only primitive (no collider, no shadow) parented under <paramref name="parent"/>.</summary>
    public static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale,
                                  Material mat, Vector3 euler = default(Vector3), bool receiveShadows = true)
    {
        GameObject g = new GameObject(name);
        if (parent != null) g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(euler);
        g.transform.localScale = scale;
        g.AddComponent<MeshFilter>().sharedMesh = PrimMesh(type);
        MeshRenderer r = g.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = receiveShadows;
        return g;
    }

    // ------------------------------------------------------------ noise
    public static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            int n = x * 374761393 + y * 668265263 + seed * 1442695041;
            n = (n ^ (n >> 13)) * 1274126177;
            n ^= n >> 16;
            return (n & 0x7fffffff) / 2147483647f;
        }
    }

    public static float VNoise(float x, float y, int seed)
    {
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        float a = Hash(x0, y0, seed), b = Hash(x0 + 1, y0, seed), c = Hash(x0, y0 + 1, seed), d = Hash(x0 + 1, y0 + 1, seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    public static float Fbm(float x, float y, int oct, int seed)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        for (int o = 0; o < oct; o++)
        {
            sum += amp * VNoise(x, y, seed + o * 31);
            norm += amp; amp *= 0.5f; x *= 2f; y *= 2f;
        }
        return sum / norm;
    }

    public static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    static byte B(float v) { return (byte)(Mathf.Clamp01(v) * 255f + 0.5f); }

    // ------------------------------------------------------------ textures
    /// <summary>Paints an albedo texture + a normal map (derived from the height the pixel function returns).</summary>
    public static void BuildMaps(int w, int h, PixelFn fn, float normalStrength, out Texture2D tex, out Texture2D nrm)
    {
        Color32[] px = new Color32[w * h];
        float[] hg = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color c; float ht;
                fn(x, y, (x + 0.5f) / w, (y + 0.5f) / h, out c, out ht);
                px[y * w + x] = new Color32(B(c.r), B(c.g), B(c.b), 255);
                hg[y * w + x] = ht;
            }

        tex = new Texture2D(w, h, TextureFormat.RGBA32, true, false);
        tex.SetPixels32(px);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;
        tex.anisoLevel = 4;
        tex.Apply(true);

        nrm = null;
        if (normalStrength <= 0f) return;
        Color32[] np = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float l = hg[y * w + Mathf.Max(x - 1, 0)], r = hg[y * w + Mathf.Min(x + 1, w - 1)];
                float d = hg[Mathf.Max(y - 1, 0) * w + x], u = hg[Mathf.Min(y + 1, h - 1) * w + x];
                Vector3 n = new Vector3((l - r) * normalStrength, (d - u) * normalStrength, 1f).normalized;
                np[y * w + x] = new Color32(B(n.x * 0.5f + 0.5f), B(n.y * 0.5f + 0.5f), B(n.z * 0.5f + 0.5f), 255);
            }
        nrm = new Texture2D(w, h, TextureFormat.RGBA32, true, true);
        nrm.SetPixels32(np);
        nrm.wrapMode = TextureWrapMode.Repeat;
        nrm.filterMode = FilterMode.Bilinear;
        nrm.anisoLevel = 4;
        nrm.Apply(true);
    }
}

/// <summary>
/// Makes every zombie look finished: rotting textured skin, torn dirty clothes, rounded limbs, joints,
/// fingers with claws, teeth, sunken glowing eyes, hair, exposed ribs and bones, bandages, hi-vis vests and
/// hard hats (it is a warehouse, after all) - every zombie gets its own random combination.
/// It also adds life: breathing, a head that twitches and follows the player, a chattering jaw and
/// pulsing eyes.
///
/// Added automatically by ZombieAI.Awake, so it works with the generated prefab and no scene rebuild.
/// </summary>
[DisallowMultipleComponent]
public class ZombieVisuals : MonoBehaviour
{
    // ------------------------------------------------------------ shared assets (built once)
    const int Variants = 4;
    static readonly Color[] SkinColors  = { new Color(0.50f, 0.64f, 0.40f), new Color(0.68f, 0.72f, 0.66f), new Color(0.66f, 0.67f, 0.42f), new Color(0.54f, 0.52f, 0.60f) };
    static readonly Color[] ShirtColors = { new Color(0.45f, 0.26f, 0.19f), new Color(0.60f, 0.60f, 0.56f), new Color(0.24f, 0.33f, 0.50f), new Color(0.50f, 0.12f, 0.12f) };
    static readonly Color[] PantsColors = { new Color(0.18f, 0.23f, 0.38f), new Color(0.42f, 0.36f, 0.24f), new Color(0.12f, 0.12f, 0.13f), new Color(0.30f, 0.33f, 0.30f) };
    static readonly Color[] HairColors  = { new Color(0.05f, 0.05f, 0.05f), new Color(0.17f, 0.10f, 0.06f), new Color(0.48f, 0.48f, 0.46f), new Color(0.52f, 0.44f, 0.24f) };
    static readonly Color[] EyeColors   = { new Color(1f, 0.10f, 0.05f), new Color(1f, 0.55f, 0.05f), new Color(0.85f, 0.95f, 0.25f) };

    static Texture2D[] skinT = new Texture2D[Variants], skinN = new Texture2D[Variants];
    static Texture2D[] shirtT = new Texture2D[Variants], shirtN = new Texture2D[Variants];
    static Texture2D[] pantsT = new Texture2D[Variants], pantsN = new Texture2D[Variants];
    static Texture2D vestT, vestN;
    static Material[] skinM = new Material[Variants], shirtM = new Material[Variants], pantsM = new Material[Variants], hairM = new Material[Variants];
    static Material vestM, reflM, hatM, boneM, bloodM, cavityM, teethM, bootM, soleM, beltM, buckleM, bruiseM, bandageM;

    /// <summary>Builds the shared textures/materials. Called at game start (see BloodEffects) and lazily by the first zombie.</summary>
    public static void Prepare()
    {
        if (skinM[0] != null && bloodM != null) return;

        for (int i = 0; i < Variants; i++)
        {
            MakeSkin(i, SkinColors[i]);
            MakeShirt(i, ShirtColors[i], SkinColors[i]);
            MakePants(i, PantsColors[i]);
            skinM[i]  = VisualKit.Make(Color.white, 0.18f, 0f, skinT[i], skinN[i], 1.1f);
            shirtM[i] = VisualKit.Make(Color.white, 0.06f, 0f, shirtT[i], shirtN[i], 1f);
            pantsM[i] = VisualKit.Make(Color.white, 0.06f, 0f, pantsT[i], pantsN[i], 1f);
            hairM[i]  = VisualKit.Make(HairColors[i], 0.25f, 0f);
        }
        MakeVest();
        vestM    = VisualKit.Make(Color.white, 0.1f, 0f, vestT, vestN, 1f);
        reflM    = VisualKit.Make(new Color(0.78f, 0.78f, 0.74f), 0.55f, 0.4f);
        hatM     = VisualKit.Make(new Color(0.92f, 0.74f, 0.06f), 0.45f, 0f);
        boneM    = VisualKit.Make(new Color(0.82f, 0.78f, 0.64f), 0.3f, 0f);
        bloodM   = VisualKit.Make(new Color(0.30f, 0.02f, 0.02f), 0.85f, 0f);
        cavityM  = VisualKit.Make(new Color(0.12f, 0.02f, 0.02f), 0.6f, 0f);
        teethM   = VisualKit.Make(new Color(0.78f, 0.72f, 0.50f), 0.45f, 0f);
        bootM    = VisualKit.Make(new Color(0.12f, 0.09f, 0.08f), 0.3f, 0f);
        soleM    = VisualKit.Make(new Color(0.04f, 0.04f, 0.04f), 0.2f, 0f);
        beltM    = VisualKit.Make(new Color(0.09f, 0.06f, 0.04f), 0.35f, 0f);
        buckleM  = VisualKit.Make(new Color(0.75f, 0.64f, 0.28f), 0.7f, 0.85f);
        bruiseM  = VisualKit.Make(new Color(0.30f, 0.20f, 0.36f), 0.15f, 0f);
        bandageM = VisualKit.Make(new Color(0.80f, 0.77f, 0.68f), 0.08f, 0f);
    }

    static void MakeSkin(int i, Color baseC)
    {
        int s = 100 + i * 17;
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) =>
        {
            float low = VisualKit.Fbm(u * 5f, v * 5f, 3, s + 1);
            float fine = VisualKit.Fbm(u * 40f, v * 40f, 2, s + 2);
            Color col = baseC * (0.78f + 0.42f * low) * (0.92f + 0.16f * fine);
            float br = VisualKit.Smooth(0.58f, 0.74f, VisualKit.Fbm(u * 4f + 10f, v * 4f, 3, s + 3));
            col = Color.Lerp(col, new Color(0.36f, 0.26f, 0.44f), br * 0.65f);                        // bruises
            float vn = VisualKit.Fbm(u * 9f, v * 9f, 3, s + 4);
            float vein = 1f - VisualKit.Smooth(0f, 0.04f, Mathf.Abs(vn - 0.5f));
            col = Color.Lerp(col, new Color(0.22f, 0.33f, 0.26f), vein * 0.6f);                       // dark veins
            float sore = VisualKit.Smooth(0.72f, 0.80f, VisualKit.Fbm(u * 7f + 3f, v * 7f + 9f, 2, s + 5));
            col = Color.Lerp(col, new Color(0.50f, 0.07f, 0.05f), sore * 0.85f);                      // open sores
            float grime = VisualKit.Fbm(u * 3f, v * 3f, 3, s + 6);
            col = Color.Lerp(col, col * 0.55f, VisualKit.Smooth(0.55f, 0.85f, grime) * 0.6f);         // dirt
            col.a = 1f;
            c = col;
            h = fine * 0.25f - sore * 0.5f + vein * 0.12f;
        }, 2.5f, out skinT[i], out skinN[i]);
    }

    static void MakeShirt(int i, Color baseC, Color skinC)
    {
        int s = 200 + i * 13;
        bool plaid = i == 3;
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) =>
        {
            float weave = 0.5f + 0.5f * Mathf.Sin(x * 1.7f) * Mathf.Sin(y * 1.7f);
            Color col = baseC * (0.9f + 0.1f * weave);
            if (plaid)
            {
                if ((x / 16) % 2 == 0) col *= 0.8f;
                if ((y / 16) % 2 == 0) col *= 0.8f;
            }
            float dirt = VisualKit.Fbm(u * 4f, v * 4f, 3, s + 1);
            col *= 0.55f + 0.6f * dirt;
            float bl = VisualKit.Smooth(0.62f, 0.70f, VisualKit.Fbm(u * 3f + 5f, v * 3f + 2f, 3, s + 2));
            col = Color.Lerp(col, new Color(0.30f, 0.03f, 0.03f), bl * 0.9f);                         // dried blood
            float tear = VisualKit.Fbm(u * 6f + 20f, v * 6f, 3, s + 3);
            float hole = VisualKit.Smooth(0.66f, 0.68f, tear);
            float frayed = VisualKit.Smooth(0.62f, 0.66f, tear) * (1f - hole);
            col = Color.Lerp(col, col * 0.6f, frayed * 0.7f);
            col = Color.Lerp(col, skinC * 0.7f, hole);                                                // skin shows through tears
            col.a = 1f;
            c = col;
            h = weave * 0.15f - hole * 0.8f - frayed * 0.2f;
        }, 2f, out shirtT[i], out shirtN[i]);
    }

    static void MakePants(int i, Color baseC)
    {
        int s = 300 + i * 11;
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) =>
        {
            float weave = 0.5f + 0.5f * Mathf.Sin((x + y) * 1.3f);
            Color col = baseC * (0.88f + 0.12f * weave);
            float wear = VisualKit.Fbm(u * 5f, v * 5f, 3, s + 1);
            col *= 0.6f + 0.6f * wear;
            float mud = (1f - VisualKit.Smooth(0f, 0.45f, v)) * (0.5f + 0.5f * VisualKit.Fbm(u * 8f, v * 8f, 2, s + 2));
            col = Color.Lerp(col, new Color(0.17f, 0.12f, 0.08f), mud * 0.7f);                        // mud near the ankles
            float bl = VisualKit.Smooth(0.66f, 0.72f, VisualKit.Fbm(u * 3f + 9f, v * 3f + 4f, 3, s + 3));
            col = Color.Lerp(col, new Color(0.26f, 0.03f, 0.03f), bl * 0.85f);
            float tear = VisualKit.Fbm(u * 6f + 40f, v * 6f, 3, s + 4);
            float hole = VisualKit.Smooth(0.68f, 0.70f, tear);
            col = Color.Lerp(col, new Color(0.14f, 0.10f, 0.09f), hole);
            col.a = 1f;
            c = col;
            h = weave * 0.12f - hole * 0.7f;
        }, 2f, out pantsT[i], out pantsN[i]);
    }

    static void MakeVest()
    {
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) =>
        {
            float weave = 0.5f + 0.5f * Mathf.Sin(x * 1.5f) * Mathf.Sin(y * 1.5f);
            Color col = new Color(0.96f, 0.52f, 0.04f) * (0.92f + 0.08f * weave);
            float grime = VisualKit.Fbm(u * 4f, v * 4f, 3, 401);
            col *= 0.45f + 0.7f * grime;
            float bl = VisualKit.Smooth(0.60f, 0.68f, VisualKit.Fbm(u * 3f + 2f, v * 3f + 7f, 3, 402));
            col = Color.Lerp(col, new Color(0.28f, 0.03f, 0.03f), bl * 0.9f);
            float tear = VisualKit.Fbm(u * 7f, v * 7f + 30f, 3, 403);
            float hole = VisualKit.Smooth(0.67f, 0.69f, tear);
            col = Color.Lerp(col, new Color(0.10f, 0.08f, 0.08f), hole);
            col.a = 1f;
            c = col;
            h = weave * 0.12f - hole * 0.7f;
        }, 2f, out vestT, out vestN);
    }

    // ------------------------------------------------------------ per zombie
    ZombieAI ai;
    Health health;
    Transform player;
    Transform model, torso, head, jawPivot;
    Quaternion headBase = Quaternion.Euler(-12f, 0f, 8f);
    Material eyeMat;
    Color eyeCol;
    float seed, nextTwitch, twitch, nextGroan, groanUntil, jawAngle, lookYaw;
    Vector3 twitchDir;
    bool deadApplied;

    static readonly Vector3 JawHinge = new Vector3(0f, -0.12f, -0.02f);

    void Awake()
    {
        ai = GetComponent<ZombieAI>();
        health = GetComponent<Health>();
        Prepare();
        seed = Random.value * 100f;
        nextTwitch = Time.time + Random.Range(0.5f, 3f);
        nextGroan = Time.time + Random.Range(1f, 6f);
        Build();
        if (ai != null) ai.RefreshRenderers();     // so the new parts flash red when the zombie is shot
    }

    void Start()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null) player = p.transform;
    }

    void OnDestroy()
    {
        if (eyeMat != null) Destroy(eyeMat);
    }

    // ------------------------------------------------------------ building
    static void SetMat(Transform parent, string name, Material m)
    {
        if (parent == null) return;
        Transform t = parent.Find(name);
        if (t == null) return;
        Renderer r = t.GetComponent<Renderer>();
        if (r != null) r.sharedMaterial = m;
    }

    // swap a cube for another primitive mesh (the scale is kept unless told otherwise)
    static void SetMesh(Transform t, PrimitiveType type, Vector3? newScale = null)
    {
        if (t == null) return;
        MeshFilter mf = t.GetComponent<MeshFilter>();
        if (mf != null) mf.sharedMesh = VisualKit.PrimMesh(type);
        if (newScale.HasValue) t.localScale = newScale.Value;
    }

    GameObject P(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, Vector3 euler = default(Vector3))
    {
        return VisualKit.Part(type, name, parent, pos, scale, mat, euler, true);
    }

    void Build()
    {
        model = ai != null && ai.modelRoot != null ? ai.modelRoot : transform.Find("Model");
        if (model == null) return;
        torso = model.Find("Torso");
        if (torso == null) return;
        head = torso.Find("Head");

        int v = Random.Range(0, Variants);
        int hairIdx = Random.Range(0, Variants);
        bool vest = Random.value < 0.4f;
        bool hat = Random.value < 0.22f;
        bool bald = !hat && Random.value < 0.25f;
        bool ribs = Random.value < 0.45f;

        eyeCol = EyeColors[Random.Range(0, EyeColors.Length)];
        eyeMat = VisualKit.Make(eyeCol, 0.3f, 0f, null, null, 1f, 2.5f);

        BuildTorso(v, vest, ribs);
        if (head != null) BuildHead(v, hairIdx, hat, bald);
        if (ai != null)
        {
            BuildArm(ai.armL, -1f, v);
            BuildArm(ai.armR, 1f, v);
            BuildLeg(ai.legL, -1f, v);
            BuildLeg(ai.legR, 1f, v);
        }
        BuildPelvis(v);
    }

    void BuildTorso(int v, bool vest, bool ribs)
    {
        SetMat(torso, "Chest", shirtM[v]);
        SetMat(torso, "Belly", skinM[v]);
        SetMat(torso, "BloodChest", bloodM);
        SetMat(torso, "BloodSide", bloodM);

        // neck + rounded shoulders hide the box corners
        P(PrimitiveType.Cylinder, "Neck", torso, new Vector3(0f, 0.68f, 0.07f), new Vector3(0.15f, 0.09f, 0.15f), skinM[v], new Vector3(-10f, 0f, 0f));
        P(PrimitiveType.Sphere, "ShoulderL", torso, new Vector3(-0.43f, 0.6f, 0f), new Vector3(0.27f, 0.25f, 0.27f), shirtM[v]);
        P(PrimitiveType.Sphere, "ShoulderR", torso, new Vector3(0.43f, 0.6f, 0f), new Vector3(0.27f, 0.25f, 0.27f), shirtM[v]);

        // torn hem: shreds of shirt hanging over the belly
        for (int i = 0; i < 4; i++)
        {
            float x = -0.24f + i * 0.16f;
            float len = Random.Range(0.14f, 0.26f);
            P(PrimitiveType.Cube, "Shred" + i, torso, new Vector3(x, 0.0f - len * 0.5f + 0.03f, 0.2f), new Vector3(0.1f, len, 0.012f),
              shirtM[v], new Vector3(Random.Range(-6f, 10f), 0f, Random.Range(-8f, 8f)));
        }

        // bite wound on the chest
        P(PrimitiveType.Sphere, "BiteWound", torso, new Vector3(-0.2f, 0.45f, 0.19f), new Vector3(0.15f, 0.12f, 0.04f), cavityM);
        P(PrimitiveType.Sphere, "BiteBlood", torso, new Vector3(-0.2f, 0.36f, 0.2f), new Vector3(0.05f, 0.2f, 0.02f), bloodM);

        if (ribs)   // belly torn open: dark cavity with pale ribs
        {
            P(PrimitiveType.Cube, "GutCavity", torso, new Vector3(-0.08f, -0.13f, 0.185f), new Vector3(0.26f, 0.26f, 0.02f), cavityM);
            for (int i = 0; i < 4; i++)
                P(PrimitiveType.Cube, "Rib" + i, torso, new Vector3(-0.08f, -0.22f + i * 0.058f, 0.2f), new Vector3(0.25f, 0.02f, 0.03f),
                  boneM, new Vector3(0f, 0f, (i % 2 == 0 ? 4f : -4f)));
            P(PrimitiveType.Cube, "GutDrip", torso, new Vector3(-0.15f, -0.3f, 0.2f), new Vector3(0.03f, 0.14f, 0.012f), bloodM);
        }

        if (vest)   // warehouse hi-vis vest, dirty and bloody
        {
            P(PrimitiveType.Cube, "VestFront", torso, new Vector3(0f, 0.33f, 0.205f), new Vector3(0.64f, 0.6f, 0.03f), vestM);
            P(PrimitiveType.Cube, "VestBack", torso, new Vector3(0f, 0.33f, -0.205f), new Vector3(0.64f, 0.6f, 0.03f), vestM);
            P(PrimitiveType.Cube, "VestStrapL", torso, new Vector3(-0.22f, 0.66f, 0f), new Vector3(0.14f, 0.04f, 0.43f), vestM);
            P(PrimitiveType.Cube, "VestStrapR", torso, new Vector3(0.22f, 0.66f, 0f), new Vector3(0.14f, 0.04f, 0.43f), vestM);
            P(PrimitiveType.Cube, "ReflectBand1", torso, new Vector3(0f, 0.18f, 0.222f), new Vector3(0.64f, 0.05f, 0.006f), reflM);
            P(PrimitiveType.Cube, "ReflectBand2", torso, new Vector3(0f, 0.46f, 0.222f), new Vector3(0.64f, 0.05f, 0.006f), reflM);
            P(PrimitiveType.Cube, "ReflectBack", torso, new Vector3(0f, 0.32f, -0.222f), new Vector3(0.64f, 0.05f, 0.006f), reflM);
            P(PrimitiveType.Cube, "ReflectL", torso, new Vector3(-0.17f, 0.33f, 0.222f), new Vector3(0.05f, 0.6f, 0.006f), reflM);
            P(PrimitiveType.Cube, "ReflectR", torso, new Vector3(0.17f, 0.33f, 0.222f), new Vector3(0.05f, 0.6f, 0.006f), reflM);
        }
    }

    void BuildPelvis(int v)
    {
        P(PrimitiveType.Cube, "Pelvis", model, new Vector3(0f, 0.84f, 0f), new Vector3(0.58f, 0.24f, 0.32f), pantsM[v]);
        P(PrimitiveType.Cube, "Belt", model, new Vector3(0f, 0.93f, 0f), new Vector3(0.64f, 0.06f, 0.38f), beltM);
        P(PrimitiveType.Cube, "BeltBuckle", model, new Vector3(0f, 0.93f, 0.2f), new Vector3(0.09f, 0.07f, 0.012f), buckleM);
    }

    void BuildHead(int v, int hairIdx, bool hat, bool bald)
    {
        SetMat(head, "Skull", skinM[v]);
        SetMat(head, "Jaw", skinM[v]);
        SetMat(head, "Mouth", cavityM);
        SetMat(head, "EyeL", eyeMat);
        SetMat(head, "EyeR", eyeMat);
        SetMat(head, "Hair", hairM[hairIdx]);
        Transform hair = head.Find("Hair");
        if (hair != null && (hat || bald)) hair.gameObject.SetActive(false);

        // the jaw hangs on a hinge so it can chatter / open for a groan
        jawPivot = new GameObject("JawPivot").transform;
        jawPivot.SetParent(head, false);
        jawPivot.localPosition = JawHinge;
        Transform jaw = head.Find("Jaw"), mouth = head.Find("Mouth");
        if (jaw != null) jaw.SetParent(jawPivot, true);
        if (mouth != null) mouth.SetParent(jawPivot, true);

        // face
        P(PrimitiveType.Cube, "MouthInside", head, new Vector3(0f, -0.16f, 0.12f), new Vector3(0.17f, 0.06f, 0.1f), cavityM);
        P(PrimitiveType.Cube, "Nose", head, new Vector3(0f, -0.045f, 0.225f), new Vector3(0.05f, 0.085f, 0.06f), skinM[v], new Vector3(20f, 0f, 0f));
        if (Random.value < 0.3f)   // rotten nose: black hole
            P(PrimitiveType.Cube, "NoseHole", head, new Vector3(0f, -0.075f, 0.254f), new Vector3(0.04f, 0.03f, 0.01f), cavityM);
        P(PrimitiveType.Cube, "BrowRidge", head, new Vector3(0f, 0.085f, 0.18f), new Vector3(0.32f, 0.04f, 0.09f), skinM[v]);
        for (int i = 0; i < 2; i++)
        {
            float s = i == 0 ? -1f : 1f;
            P(PrimitiveType.Sphere, "EyeSocket" + i, head, new Vector3(s * 0.1f, 0.04f, 0.185f), new Vector3(0.12f, 0.1f, 0.06f), cavityM);
            P(PrimitiveType.Cube, "Pupil" + i, head, new Vector3(s * 0.1f, 0.04f, 0.2225f), new Vector3(0.01f, 0.035f, 0.004f), soleM);
            P(PrimitiveType.Sphere, "SunkenCheek" + i, head, new Vector3(s * 0.125f, -0.1f, 0.155f), new Vector3(0.1f, 0.12f, 0.04f), bruiseM);
            if (i == 1 && Random.value < 0.3f)   // torn ear
                P(PrimitiveType.Sphere, "EarWound", head, new Vector3(s * 0.2f, -0.01f, -0.02f), new Vector3(0.05f, 0.09f, 0.07f), bloodM);
            else
                P(PrimitiveType.Sphere, "Ear" + i, head, new Vector3(s * 0.21f, -0.01f, -0.02f), new Vector3(0.045f, 0.1f, 0.075f), skinM[v]);
        }

        // teeth: upper row fixed to the skull, lower row rides on the jaw
        for (int i = 0; i < 6; i++)
        {
            float x = -0.07f + i * 0.028f;
            P(PrimitiveType.Cube, "ToothU" + i, head, new Vector3(x, -0.125f, 0.205f), new Vector3(0.022f, 0.032f, 0.014f), teethM);
            P(PrimitiveType.Cube, "ToothL" + i, jawPivot, new Vector3(x, -0.152f, 0.205f) - JawHinge, new Vector3(0.02f, 0.028f, 0.014f), teethM);
        }

        // blood and drool running off the chin
        P(PrimitiveType.Cube, "ChinBlood1", jawPivot, new Vector3(0.04f, -0.29f, 0.15f) - JawHinge, new Vector3(0.03f, 0.11f, 0.02f), bloodM);
        P(PrimitiveType.Cube, "ChinBlood2", jawPivot, new Vector3(-0.05f, -0.27f, 0.16f) - JawHinge, new Vector3(0.022f, 0.07f, 0.02f), bloodM);

        if (hat)
        {
            P(PrimitiveType.Sphere, "HardHat", head, new Vector3(0f, 0.15f, -0.03f), new Vector3(0.5f, 0.34f, 0.5f), hatM);
            P(PrimitiveType.Cube, "HatBrim", head, new Vector3(0f, 0.085f, 0.19f), new Vector3(0.3f, 0.02f, 0.14f), hatM);
            P(PrimitiveType.Cube, "HatRidge", head, new Vector3(0f, 0.31f, -0.03f), new Vector3(0.06f, 0.03f, 0.4f), hatM);
            P(PrimitiveType.Sphere, "HatBlood", head, new Vector3(0.12f, 0.27f, 0.1f), new Vector3(0.12f, 0.05f, 0.12f), bloodM, new Vector3(0f, 0f, -20f));
        }
        else if (bald)   // exposed scalp wound
        {
            P(PrimitiveType.Sphere, "ScalpBlood", head, new Vector3(0.06f, 0.215f, 0.03f), new Vector3(0.14f, 0.04f, 0.12f), bloodM);
            P(PrimitiveType.Cube, "SkullBone", head, new Vector3(0.06f, 0.228f, 0.03f), new Vector3(0.07f, 0.012f, 0.06f), boneM, new Vector3(0f, 20f, 0f));
        }
        else   // messy tufts of hair on top of the base cap
        {
            for (int i = 0; i < 7; i++)
            {
                float a = Random.Range(0f, 360f) * Mathf.Deg2Rad;
                float r = Random.Range(0.05f, 0.16f);
                P(PrimitiveType.Cube, "HairTuft" + i, head, new Vector3(Mathf.Sin(a) * r, Random.Range(0.17f, 0.24f), Mathf.Cos(a) * r - 0.04f),
                  new Vector3(0.05f, Random.Range(0.05f, 0.1f), 0.05f), hairM[hairIdx],
                  new Vector3(Random.Range(-35f, 35f), Random.Range(0f, 360f), Random.Range(-35f, 35f)));
            }
        }
    }

    void BuildArm(Transform arm, float side, int v)
    {
        if (arm == null) return;
        Transform seg = arm.Find("Segment"), hand = arm.Find("Hand");
        bool tornSleeve = Random.value < 0.6f;
        bool bandage = Random.value < 0.25f;
        bool bone = Random.value < 0.3f;

        if (seg != null)
        {
            SetMesh(seg, PrimitiveType.Capsule, new Vector3(seg.localScale.x, seg.localScale.y * 0.5f, seg.localScale.z));   // capsule mesh is 2 units tall
            Renderer r = seg.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = shirtM[v];
        }
        if (hand != null)
        {
            SetMesh(hand, PrimitiveType.Sphere, new Vector3(hand.localScale.x, hand.localScale.y * 1.1f, hand.localScale.z));
            Renderer r = hand.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = skinM[v];
        }

        P(PrimitiveType.Sphere, "Elbow", arm, new Vector3(0f, -0.36f, 0f), new Vector3(0.2f, 0.2f, 0.2f), tornSleeve ? skinM[v] : shirtM[v]);

        if (tornSleeve)   // sleeve ripped off at the elbow: bare, rotten forearm
        {
            P(PrimitiveType.Capsule, "Forearm", arm, new Vector3(0f, -0.52f, 0f), new Vector3(0.18f, 0.17f, 0.18f), skinM[v]);
            for (int i = 0; i < 5; i++)
            {
                float a = i * 72f;
                float rad = a * Mathf.Deg2Rad;
                P(PrimitiveType.Cube, "SleeveShred" + i, arm, new Vector3(Mathf.Sin(rad) * 0.092f, -0.4f, Mathf.Cos(rad) * 0.092f),
                  new Vector3(0.055f, Random.Range(0.07f, 0.13f), 0.018f), shirtM[v], new Vector3(Random.Range(-8f, 8f), a, 0f));
            }
        }

        // hand: bloody, long fingers with claws
        P(PrimitiveType.Sphere, "HandBlood", arm, new Vector3(0f, -0.71f, 0.05f), new Vector3(0.2f, 0.12f, 0.1f), bloodM);
        for (int i = 0; i < 4; i++)
        {
            float fx = (i - 1.5f) * 0.05f;
            float len = (i == 1 || i == 2) ? 0.16f : 0.13f;
            P(PrimitiveType.Cube, "Finger" + i, arm, new Vector3(fx, -0.74f - len * 0.5f, 0.012f), new Vector3(0.03f, len, 0.032f), skinM[v], new Vector3(-12f, 0f, 0f));
            P(PrimitiveType.Cube, "Claw" + i, arm, new Vector3(fx, -0.74f - len - 0.015f, 0.03f), new Vector3(0.022f, 0.045f, 0.024f), boneM, new Vector3(-22f, 0f, 0f));
        }
        P(PrimitiveType.Cube, "Thumb", arm, new Vector3(side * -0.105f, -0.7f, 0.03f), new Vector3(0.035f, 0.11f, 0.035f), skinM[v], new Vector3(-20f, 0f, side * 25f));

        if (bone)   // compound fracture: wound with a bone sticking out
        {
            P(PrimitiveType.Sphere, "ArmWound", arm, new Vector3(side * 0.07f, -0.45f, 0.03f), new Vector3(0.07f, 0.15f, 0.09f), cavityM);
            P(PrimitiveType.Cube, "ArmBone", arm, new Vector3(side * 0.095f, -0.45f, 0.03f), new Vector3(0.022f, 0.11f, 0.022f), boneM, new Vector3(0f, 0f, side * 18f));
        }
        else if (bandage)   // makeshift bandage with a blood stain
        {
            for (int k = 0; k < 3; k++)
                P(PrimitiveType.Cube, "Wrap" + k, arm, new Vector3(0f, -0.43f - k * 0.075f, 0f), new Vector3(0.195f, 0.04f, 0.195f), bandageM, new Vector3(0f, k * 22f, 0f));
            P(PrimitiveType.Cube, "WrapBlood", arm, new Vector3(0f, -0.5f, 0.1f), new Vector3(0.09f, 0.07f, 0.01f), bloodM);
        }
    }

    void BuildLeg(Transform leg, float side, int v)
    {
        if (leg == null) return;
        Transform seg = leg.Find("Segment"), foot = leg.Find("Foot");
        if (seg != null)
        {
            SetMesh(seg, PrimitiveType.Capsule, new Vector3(seg.localScale.x, seg.localScale.y * 0.5f, seg.localScale.z));
            Renderer r = seg.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = pantsM[v];
        }
        if (foot != null)
        {
            Renderer r = foot.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = bootM;
        }

        P(PrimitiveType.Sphere, "Knee", leg, new Vector3(0f, -0.43f, 0.02f), new Vector3(0.29f, 0.26f, 0.29f), pantsM[v]);
        if (Random.value < 0.4f)   // ripped knee, skin and blood showing
        {
            P(PrimitiveType.Sphere, "KneeSkin", leg, new Vector3(0f, -0.43f, 0.15f), new Vector3(0.13f, 0.12f, 0.06f), skinM[v]);
            P(PrimitiveType.Sphere, "KneeBlood", leg, new Vector3(0.02f, -0.46f, 0.165f), new Vector3(0.06f, 0.06f, 0.03f), bloodM);
        }
        else if (Random.value < 0.3f)   // calf wound on the outside of the leg
        {
            P(PrimitiveType.Sphere, "CalfWound", leg, new Vector3(side * 0.12f, -0.58f, 0.02f), new Vector3(0.05f, 0.18f, 0.13f), cavityM);
        }

        // frayed trouser hem over a worn boot
        for (int i = 0; i < 6; i++)
        {
            float a = i * 60f;
            float rad = a * Mathf.Deg2Rad;
            P(PrimitiveType.Cube, "Hem" + i, leg, new Vector3(Mathf.Sin(rad) * 0.128f, -0.72f, Mathf.Cos(rad) * 0.138f),
              new Vector3(0.07f, Random.Range(0.08f, 0.16f), 0.02f), pantsM[v], new Vector3(Random.Range(-6f, 6f), a, 0f));
        }
        P(PrimitiveType.Cube, "BootShaft", leg, new Vector3(0f, -0.76f, 0f), new Vector3(0.26f, 0.12f, 0.28f), bootM);
        P(PrimitiveType.Cube, "BootSole", leg, new Vector3(0f, -0.865f, 0.07f), new Vector3(0.285f, 0.03f, 0.47f), soleM);
        P(PrimitiveType.Cube, "BootToe", leg, new Vector3(0f, -0.82f, 0.28f), new Vector3(0.22f, 0.07f, 0.06f), bootM, new Vector3(-12f, 0f, 0f));
    }

    // ------------------------------------------------------------ life
    void Update()
    {
        if (model == null || health == null) return;
        float dt = Time.deltaTime;
        float t = Time.time + seed;

        if (health.IsDead)
        {
            if (!deadApplied) ApplyDeath();
            return;
        }

        // breathing
        if (torso != null) torso.localScale = Vector3.one * (1f + 0.012f * Mathf.Sin(t * 2.2f));

        // the player is what it hungers for
        float dist = 99f;
        if (player != null)
        {
            dist = Vector3.Distance(transform.position, player.position);
            if (head != null)
            {
                Vector3 to = transform.InverseTransformDirection(player.position - head.position);
                float want = Mathf.Clamp(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, -45f, 45f);
                lookYaw = Mathf.Lerp(lookYaw, want, 4f * dt);
            }
        }

        // head: slow lolling + random twitches while looking at the player
        if (head != null)
        {
            if (Time.time > nextTwitch)
            {
                twitch = 1f;
                twitchDir = new Vector3(Random.Range(-8f, 8f), Random.Range(-25f, 25f), Random.Range(-10f, 10f));
                nextTwitch = Time.time + Random.Range(1.5f, 5f);
            }
            twitch = Mathf.MoveTowards(twitch, 0f, dt * 5f);
            float lx = (Mathf.PerlinNoise(t * 0.45f, 1.7f) - 0.5f) * 14f;
            float ly = (Mathf.PerlinNoise(t * 0.35f, 9.1f) - 0.5f) * 30f;
            float lz = (Mathf.PerlinNoise(t * 0.30f, 4.4f) - 0.5f) * 12f;
            head.localRotation = headBase * Quaternion.Euler(lx + twitchDir.x * twitch,
                                                            ly * 0.4f + lookYaw * 0.7f + twitchDir.y * twitch,
                                                            lz + twitchDir.z * twitch);
        }

        // jaw: wide when biting, chomping when close, occasional groan, small drool movement otherwise
        if (jawPivot != null)
        {
            float open;
            if (ai != null && ai.IsAttacking) open = 28f;
            else if (dist < 2.8f) open = 8f + 14f * Mathf.Abs(Mathf.Sin(t * 9f));
            else
            {
                if (Time.time > nextGroan)
                {
                    groanUntil = Time.time + Random.Range(0.6f, 1.4f);
                    nextGroan = Time.time + Random.Range(3f, 8f);
                }
                open = Time.time < groanUntil ? 20f + 6f * Mathf.Sin(t * 14f) : 4f + 2f * Mathf.Sin(t * 1.7f);
            }
            jawAngle = Mathf.Lerp(jawAngle, open, 12f * dt);
            jawPivot.localRotation = Quaternion.Euler(jawAngle, 0f, 0f);
        }

        // eyes pulse and flicker
        float k = 2.4f + 0.8f * Mathf.Sin(t * 5f) + (Mathf.PerlinNoise(t * 9f, 3.3f) - 0.5f) * 1.2f;
        VisualKit.SetEmission(eyeMat, eyeCol, Mathf.Max(0.6f, k));
    }

    void ApplyDeath()
    {
        deadApplied = true;
        VisualKit.SetEmission(eyeMat, eyeCol, 0.1f);                               // the light goes out
        if (jawPivot != null) jawPivot.localRotation = Quaternion.Euler(24f, 0f, 0f);   // jaw hangs open
        if (head != null) head.localRotation = headBase * Quaternion.Euler(18f, 20f, 10f);
        if (torso != null) torso.localScale = Vector3.one;
    }
}
