using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Editor-only tool: builds the entire warehouse scene (level, textures, lights, player,
/// zombie prefab, spawner, pickups, door, HUD) automatically. Runs once on first open;
/// can be re-run from the menu: Zombie Game > Build Warehouse Scene.
/// </summary>
[InitializeOnLoad]
public static class ZombieSceneBuilder
{
    const string ScenePath = "Assets/Scenes/Warehouse.unity";
    const string GenDir = "Assets/Generated";
    const string PrefabPath = "Assets/Prefabs/Zombie.prefab";

    static Material matFloor, matWall, matCrate, matMetal, matZombie, matSkin, matDark,
                    matAmmo, matHealth, matDoor, matLamp,
                    matShirt, matPants, matBlood, matEyes, matGunMetal, matGunPoly, matGunAccent;

    static UnityEditor.PackageManager.Requests.AddRequest navReq;

    static ZombieSceneBuilder() { EditorApplication.delayCall += AutoBuild; }

    static void AutoBuild()
    {
        if (SessionState.GetBool("ZW_Tried", false)) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (File.Exists(ScenePath)) return;

        // Make sure the AI Navigation package is installed (Unity picks the right version for this editor).
        if (Type.GetType("Unity.AI.Navigation.NavMeshSurface, Unity.AI.Navigation") == null &&
            !SessionState.GetBool("ZW_NavRequested", false))
        {
            SessionState.SetBool("ZW_NavRequested", true);
            Debug.Log("Installing AI Navigation package... the scene will be built right after.");
            navReq = UnityEditor.PackageManager.Client.Add("com.unity.ai.navigation");
            EditorApplication.update += WaitForNav;
            return;   // on success Unity reloads scripts and AutoBuild runs again
        }

        SessionState.SetBool("ZW_Tried", true);
        Build();
    }

    static void WaitForNav()
    {
        if (navReq == null || !navReq.IsCompleted) return;
        EditorApplication.update -= WaitForNav;
        if (navReq.Status == UnityEditor.PackageManager.StatusCode.Success) return;   // wait for the reload
        Debug.LogWarning("Could not install AI Navigation (offline?). Zombies will use straight-line chase.");
        SessionState.SetBool("ZW_Tried", true);
        Build();
    }

    [MenuItem("Zombie Game/Build Warehouse Scene")]
    public static void BuildFromMenu()
    {
        if (File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Rebuild scene?", "This will overwrite Assets/Scenes/Warehouse.unity.", "Rebuild", "Cancel"))
            return;
        Build();
    }

    public static void Build()
    {
        try
        {
            Directory.CreateDirectory("Assets/Scenes");
            Directory.CreateDirectory("Assets/Prefabs");
            Directory.CreateDirectory(GenDir);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            MakeMaterials();
            BuildLevel();
            BuildLights();
            EditorSceneManager.SaveScene(scene, ScenePath);   // saved first: legacy NavMesh bake needs a saved scene
            BakeNavMesh();
            BuildDecals();

            GameObject zombiePrefab = MakeZombiePrefab();
            Health playerHealth; WeaponShooting weapon; Transform playerTf;
            BuildPlayer(out playerHealth, out weapon, out playerTf);
            BuildGameObjects(zombiePrefab, playerHealth, weapon, playerTf);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings();
            bool needRestart = EnsureLegacyInput();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            EditorUtility.DisplayDialog("Zombie Warehouse ready",
                "Scene built: Assets/Scenes/Warehouse.unity\n\nPress PLAY.\n\n" +
                "WASD move | Mouse look | LMB shoot | R reload | Shift sprint | Space jump | E door" +
                (needRestart ? "\n\nInput setting changed: please close and reopen Unity once before playing." : ""), "OK");
        }
        catch (Exception e) { Debug.LogError("Scene build failed: " + e); }
    }

    // ======================================================================================
    //  WAREHOUSE QUALITY PASS
    //  - tileable procedural textures with real normal maps (concrete, brick, wood, corrugated
    //    steel, painted/rusty steel, hazard stripes, cardboard)
    //  - detailed architecture: pilasters, dado, I-beam roof, columns, ducts, pipes, windows,
    //    containers, racks with stock, pallets, crates with battens, painted barrels
    //  - atmosphere: fog, tri-light ambient, soft shadows, reflection probe, dust particles
    //  - floor decals (safety lines, puddles, oil, blood) added after the NavMesh bake
    //  No extra runtime scripts are needed: everything is built by this editor tool.
    // ======================================================================================

    static Texture2D texConcrete, nrmConcrete, texBrick, nrmBrick, texWood, nrmWood, texMetal, nrmMetal,
                     texRust, nrmRust, texHazard, nrmHazard, texCard, nrmCard, texDust;
    static Material matRoof, matSteel, matSteelDark, matPaint, matTrim, matColumn, matHazard, matLine,
                    matCrateDark, matPalletWood, matShelfBlue, matShelfOrange, matCard1, matCard2, matCard3,
                    matPipeRed, matGlass, matSky, matPuddle, matExit, matBeacon, matDust;
    static Material[] matBarrels;
    static Dictionary<string, Material> wallMats = new Dictionary<string, Material>();

    // ------------------------------------------------------------ texture toolkit
    static float Hash2(int x, int y, int seed)
    {
        unchecked
        {
            int n = x * 374761393 + y * 668265263 + seed * 1442695041;
            n = (n ^ (n >> 13)) * 1274126177;
            n ^= n >> 16;
            return (n & 0x7fffffff) / 2147483647f;
        }
    }

    static int Wrap(int v, int p) { v %= p; return v < 0 ? v + p : v; }

    static float SS(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    // value noise that tiles seamlessly (px, py = lattice period)
    static float VNoise(float x, float y, int px, int py, int seed)
    {
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        int xa = Wrap(x0, px), xb = Wrap(x0 + 1, px), ya = Wrap(y0, py), yb = Wrap(y0 + 1, py);
        float a = Hash2(xa, ya, seed), b = Hash2(xb, ya, seed), c = Hash2(xa, yb, seed), d = Hash2(xb, yb, seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    static float FBM(float u, float v, int px, int py, int oct, int seed)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        for (int o = 0; o < oct; o++)
        {
            sum += amp * VNoise(u * px, v * py, px, py, seed + o * 31);
            norm += amp; amp *= 0.5f; px *= 2; py *= 2;
        }
        return sum / norm;
    }
    static float FBM(float u, float v, int p, int oct, int seed) { return FBM(u, v, p, p, oct, seed); }

    static byte Bt(float v) { return (byte)(Mathf.Clamp01(v) * 255f + 0.5f); }
    static Color32 Col(float r, float g, float b) { return new Color32(Bt(r), Bt(g), Bt(b), 255); }

    static Color32[] NormalFromHeight(float[] h, int w, int hh, float strength)
    {
        var px = new Color32[w * hh];
        for (int y = 0; y < hh; y++)
            for (int x = 0; x < w; x++)
            {
                float l = h[y * w + (x - 1 + w) % w], r = h[y * w + (x + 1) % w];
                float d = h[((y - 1 + hh) % hh) * w + x], u = h[((y + 1) % hh) * w + x];
                Vector3 n = new Vector3((l - r) * strength, (d - u) * strength, 1f).normalized;
                px[y * w + x] = new Color32(Bt(n.x * 0.5f + 0.5f), Bt(n.y * 0.5f + 0.5f), Bt(n.z * 0.5f + 0.5f), 255);
            }
        return px;
    }

    static Texture2D SaveTex(string name, int w, int h, Color32[] px, bool normal)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.SetPixels32(px);
        t.Apply();
        string path = GenDir + "/" + name + ".png";
        File.WriteAllBytes(path, t.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 8;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 2048;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void SaveMaps(string name, int w, int h, Color32[] albedo, float[] height, float strength,
                         out Texture2D tex, out Texture2D nrm)
    {
        tex = SaveTex("tex_" + name, w, h, albedo, false);
        nrm = SaveTex("nrm_" + name, w, h, NormalFromHeight(height, w, h, strength), true);
    }

    static void MakeConcrete(out Texture2D tex, out Texture2D nrm)
    {
        int n = 1024;
        var hgt = new float[n * n]; var px = new Color32[n * n]; var crack = new float[n * n];
        var rng = new System.Random(5);
        for (int k = 0; k < 10; k++)
        {
            float x = (float)rng.NextDouble() * n, y = (float)rng.NextDouble() * n, a = (float)rng.NextDouble() * 6.28f;
            int steps = 200 + rng.Next(250);
            for (int s = 0; s < steps; s++)
            {
                x += Mathf.Cos(a) * 1.6f; y += Mathf.Sin(a) * 1.6f; a += ((float)rng.NextDouble() - 0.5f) * 0.45f;
                int ix = Wrap(Mathf.RoundToInt(x), n), iy = Wrap(Mathf.RoundToInt(y), n);
                crack[iy * n + ix] = 1f;
                if (s % 3 == 0) crack[iy * n + Wrap(ix + 1, n)] = 0.6f;
            }
        }
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float low = FBM(u, v, 4, 5, 1);
                float fine = FBM(u, v, 96, 2, 2);
                float g = 0.52f + (low - 0.5f) * 0.32f + (fine - 0.5f) * 0.12f + (Hash2(x, y, 3) - 0.5f) * 0.07f;
                float oil = SS(0.60f, 0.76f, FBM(u, v, 3, 4, 9));
                g *= 1f - 0.5f * oil;
                g *= 0.85f + 0.3f * FBM(u, v, 8, 3, 11);
                float hh = low * 0.25f + fine * 0.15f + Hash2(x, y, 3) * 0.05f;
                if ((x % 512) < 3 || (y % 512) < 3) { g *= 0.5f; hh -= 0.5f; }     // expansion joints
                float c = crack[y * n + x];
                if (c > 0f) { g *= 1f - 0.55f * c; hh -= 0.4f * c; }
                hgt[y * n + x] = hh;
                px[y * n + x] = Col(g, g, g * 1.05f);
            }
        SaveMaps("concrete", n, n, px, hgt, 8f, out tex, out nrm);
    }

    static void MakeBrick(out Texture2D tex, out Texture2D nrm)
    {
        int n = 512, bw = 64, bh = 32;
        var hgt = new float[n * n]; var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int row = y / bh, off = (row & 1) * (bw / 2);
                int xx = x + off, bx = xx % bw, by = y % bh, bcol = (xx / bw) % 8;
                float edge = Mathf.Min(Mathf.Min(bx, bw - 1 - bx), Mathf.Min(by, bh - 1 - by));
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float grain = FBM(u, v, 48, 3, 5);
                float grime = FBM(u, v, 4, 3, 6);
                float r, g, b, hh;
                if (edge < 3f)
                {
                    float m = 0.55f * (0.8f + 0.4f * grain);
                    r = m; g = m * 0.98f; b = m * 0.93f; hh = -0.5f + grain * 0.1f;
                }
                else
                {
                    float bv = Hash2(bcol, row, 4);
                    float burn = Hash2(bcol, row, 8) > 0.85f ? 0.6f : 1f;
                    float nz = 0.8f + grain * 0.4f;
                    r = (0.46f + bv * 0.2f) * burn * nz; g = (0.19f + bv * 0.06f) * burn * nz; b = (0.14f + bv * 0.04f) * burn * nz;
                    hh = SS(3f, 8f, edge) * 0.5f + grain * 0.2f;
                }
                float gd = 0.78f + 0.3f * grime;
                hgt[y * n + x] = hh;
                px[y * n + x] = Col(r * gd, g * gd, b * gd);
            }
        SaveMaps("brick", n, n, px, hgt, 5f, out tex, out nrm);
    }

    static void MakeWood(out Texture2D tex, out Texture2D nrm)
    {
        int n = 512, pw = 64;
        var hgt = new float[n * n]; var px = new Color32[n * n];
        var rng = new System.Random(3);
        int kc = 12; var kx = new float[kc]; var ky = new float[kc]; var kr = new float[kc];
        for (int i = 0; i < kc; i++) { kx[i] = 40 + (float)rng.NextDouble() * 430; ky[i] = 40 + (float)rng.NextDouble() * 430; kr[i] = 10 + (float)rng.NextDouble() * 12; }
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int plank = x / pw, lx = x % pw;
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float baseV = 0.40f + Hash2(plank, 0, 12) * 0.16f;
                float grain = FBM(u, v, 160, 3, 3, 40 + plank);
                float ring = Mathf.Sin(lx * 0.35f + grain * 8f) * 0.5f + 0.5f;
                float w = baseV * (0.8f + 0.4f * grain) * (0.9f + 0.15f * ring);
                float hh = grain * 0.4f;
                for (int k = 0; k < kc; k++)
                {
                    float dx = x - kx[k], dy = y - ky[k];
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d < kr[k] * 2f)
                    {
                        float kk = 1f - SS(kr[k] * 0.3f, kr[k] * 2f, d);
                        w *= 1f - 0.4f * kk * (0.6f + 0.4f * Mathf.Sin(d * 0.8f));
                        hh -= 0.3f * kk;
                    }
                }
                float r = w, g = w * 0.68f, b = w * 0.42f;
                if (lx < 2 || lx >= pw - 1) { r *= 0.3f; g *= 0.3f; b *= 0.3f; hh -= 0.6f; }   // gap between planks
                float n1 = (x % pw - 32) * (x % pw - 32) + (y - 20) * (y - 20);
                float n2 = (x % pw - 32) * (x % pw - 32) + (y - 492) * (y - 492);
                if (n1 < 16 || n2 < 16) { r = 0.15f; g = 0.15f; b = 0.17f; hh += 0.5f; }           // nail heads
                hgt[y * n + x] = hh;
                px[y * n + x] = Col(r, g, b);
            }
        SaveMaps("wood", n, n, px, hgt, 4f, out tex, out nrm);
    }

    static void MakeMetal(out Texture2D tex, out Texture2D nrm)   // corrugated steel sheet
    {
        int n = 512;
        var hgt = new float[n * n]; var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float ridge = 0.5f + 0.5f * Mathf.Sin(x * 2f * Mathf.PI / 32f);
                float rust = SS(0.52f, 0.70f, FBM(u, v, 5, 4, 21)) * (0.6f + 0.4f * (1f - ridge));
                float streak = FBM(u, v, 40, 3, 3, 25);
                float paint = 0.78f * (0.85f + 0.25f * ridge) * (0.8f + 0.3f * streak);
                float rr = Mathf.Lerp(paint, 0.45f * (0.7f + 0.6f * streak), rust);
                float gg = Mathf.Lerp(paint * 1.02f, 0.2f * (0.7f + 0.6f * streak), rust);
                float bb = Mathf.Lerp(paint * 1.05f, 0.09f, rust);
                hgt[y * n + x] = ridge * 0.9f + FBM(u, v, 64, 2, 26) * 0.1f - rust * 0.25f;
                px[y * n + x] = Col(rr, gg, bb);
            }
        SaveMaps("metal", n, n, px, hgt, 3f, out tex, out nrm);
    }

    static void MakeRust(out Texture2D tex, out Texture2D nrm)     // painted steel with chips (tint with colour)
    {
        int n = 512;
        var hgt = new float[n * n]; var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float chipN = FBM(u, v, 8, 4, 31);
                float chip = SS(0.60f, 0.66f, chipN);
                float edgeRust = SS(0.5f, 0.62f, chipN) * 0.4f;
                float paint = 0.80f * (0.9f + 0.2f * FBM(u, v, 64, 2, 32));
                float rn = 0.7f + 0.6f * FBM(u, v, 32, 3, 33);
                float m = Mathf.Max(chip, edgeRust);
                float r = Mathf.Lerp(paint, 0.42f * rn, m), g = Mathf.Lerp(paint, 0.20f * rn, m), b = Mathf.Lerp(paint, 0.09f * rn, m);
                float scratch = SS(0.78f, 0.80f, FBM(u, v, 200, 3, 2, 34));
                float drip = 0.85f + 0.2f * FBM(u, v, 30, 2, 3, 36);
                float k = (1f - 0.3f * scratch) * drip;
                hgt[y * n + x] = FBM(u, v, 64, 2, 35) * 0.2f - chip * 0.35f;
                px[y * n + x] = Col(r * k, g * k, b * k);
            }
        SaveMaps("rust", n, n, px, hgt, 4f, out tex, out nrm);
    }

    static void MakeHazard(out Texture2D tex, out Texture2D nrm)
    {
        int n = 256;
        var hgt = new float[n * n]; var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                bool yellow = ((x + y) % 64) < 32;
                float wear = SS(0.6f, 0.75f, FBM(u, v, 16, 3, 41));
                float r = yellow ? 0.92f : 0.05f, g = yellow ? 0.72f : 0.05f, b = yellow ? 0.04f : 0.05f;
                r = Mathf.Lerp(r, 0.32f, wear); g = Mathf.Lerp(g, 0.30f, wear); b = Mathf.Lerp(b, 0.27f, wear);
                hgt[y * n + x] = (yellow ? 0.2f : 0f) - wear * 0.2f + FBM(u, v, 32, 2, 42) * 0.1f;
                px[y * n + x] = Col(r, g, b);
            }
        SaveMaps("hazard", n, n, px, hgt, 3f, out tex, out nrm);
    }

    static void MakeCardboard(out Texture2D tex, out Texture2D nrm)
    {
        int n = 256;
        var hgt = new float[n * n]; var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float fiber = FBM(u, v, 8, 96, 3, 51);
                float line = 0.5f + 0.5f * Mathf.Sin(y * 2f * Mathf.PI / 8f);
                float k = 0.85f + 0.2f * fiber + 0.05f * line;
                float r = 0.66f * k, g = 0.50f * k, b = 0.32f * k;
                float hh = fiber * 0.3f + line * 0.1f;
                int e = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(y, n - 1 - y));
                if (e < 4) { r *= 0.8f; g *= 0.8f; b *= 0.8f; hh -= 0.2f; }
                if (Mathf.Abs(x - n / 2) < 14) { r = 0.78f * k; g = 0.64f * k; b = 0.42f * k; hh += 0.15f; }  // packing tape
                hgt[y * n + x] = hh;
                px[y * n + x] = Col(r, g, b);
            }
        SaveMaps("cardboard", n, n, px, hgt, 3f, out tex, out nrm);
    }

    static Texture2D MakeDustTex()
    {
        int n = 64;
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f)) / 32f;
                float a = 1f - SS(0f, 1f, d); a *= a;
                px[y * n + x] = new Color32(255, 255, 255, Bt(a));
            }
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        t.SetPixels32(px); t.Apply();
        string path = GenDir + "/tex_dust.png";
        File.WriteAllBytes(path, t.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null) { imp.alphaIsTransparency = true; imp.mipmapEnabled = false; imp.wrapMode = TextureWrapMode.Clamp; imp.SaveAndReimport(); }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ------------------------------------------------------------ materials
    static Shader LitShader()
    {
        if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null)
        {
            Shader urp = Shader.Find("Universal Render Pipeline/Lit");
            if (urp != null) return urp;
        }
        foreach (string n in new[] { "Standard", "Universal Render Pipeline/Lit", "Unlit/Color", "Sprites/Default" })
        {
            Shader sh = Shader.Find(n);
            if (sh != null) return sh;
        }
        throw new Exception("No usable shader found.");
    }

    static Material MakeMat(string name, Color col, Texture2D tex = null, Vector2? tile = null,
                            float smooth = 0.2f, float metal = 0f, bool emissive = false,
                            Texture2D normal = null, float bump = 1f)
    {
        var m = new Material(LitShader());
        m.color = col;
        if (tex != null) { m.mainTexture = tex; m.mainTextureScale = tile ?? Vector2.one; }
        if (normal != null && m.HasProperty("_BumpMap"))
        {
            m.SetTexture("_BumpMap", normal);
            m.EnableKeyword("_NORMALMAP");
            if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bump);
        }
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
        if (emissive) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", col * 2f); }
        string path = GenDir + "/" + name + ".mat";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // brick wall material whose tiling matches the real size of the wall piece (2.4 m per texture tile)
    static Material WallMat(float w, float h)
    {
        string key = "mat_brick_" + Mathf.RoundToInt(w * 10f) + "_" + Mathf.RoundToInt(h * 10f);
        Material m;
        if (!wallMats.TryGetValue(key, out m))
        {
            m = MakeMat(key, Color.white, texBrick, new Vector2(w / 2.4f, h / 2.4f), 0.06f, 0f, false, nrmBrick, 1.2f);
            wallMats[key] = m;
        }
        return m;
    }

    static void MakeMaterials()
    {
        wallMats.Clear();
        MakeConcrete(out texConcrete, out nrmConcrete);
        MakeBrick(out texBrick, out nrmBrick);
        MakeWood(out texWood, out nrmWood);
        MakeMetal(out texMetal, out nrmMetal);
        MakeRust(out texRust, out nrmRust);
        MakeHazard(out texHazard, out nrmHazard);
        MakeCardboard(out texCard, out nrmCard);
        texDust = MakeDustTex();

        // --- warehouse
        matFloor  = MakeMat("mat_floor", Color.white, texConcrete, new Vector2(4, 4), 0.42f, 0f, false, nrmConcrete, 1f);
        matWall   = WallMat(41f, 6f);
        matCrate  = MakeMat("mat_crate", Color.white, texWood, Vector2.one, 0.12f, 0f, false, nrmWood, 1f);
        matCrateDark = MakeMat("mat_cratedark", new Color(0.55f, 0.45f, 0.38f), texWood, new Vector2(0.25f, 1f), 0.1f, 0f, false, nrmWood, 1f);
        matPalletWood = MakeMat("mat_pallet", new Color(0.85f, 0.75f, 0.6f), texWood, new Vector2(0.5f, 0.5f), 0.1f, 0f, false, nrmWood, 1f);
        matRoof   = MakeMat("mat_roof", new Color(0.7f, 0.72f, 0.75f), texMetal, new Vector2(17f, 17f), 0.35f, 0.5f, false, nrmMetal, 1f);
        matMetal  = MakeMat("mat_metal", new Color(0.55f, 0.58f, 0.62f), texRust, new Vector2(1f, 1f), 0.55f, 0.6f, false, nrmRust, 1f);
        matSteel  = MakeMat("mat_steel", new Color(0.5f, 0.53f, 0.57f), texRust, new Vector2(4f, 1f), 0.5f, 0.6f, false, nrmRust, 1f);
        matSteelDark = MakeMat("mat_steeldark", new Color(0.22f, 0.24f, 0.27f), texRust, new Vector2(6f, 1f), 0.45f, 0.6f, false, nrmRust, 1f);
        matPipeRed = MakeMat("mat_pipered", new Color(0.7f, 0.1f, 0.08f), texRust, new Vector2(6f, 1f), 0.45f, 0.4f, false, nrmRust, 1f);
        matPaint  = MakeMat("mat_dado", new Color(0.2f, 0.32f, 0.3f), texRust, new Vector2(8f, 0.5f), 0.3f, 0f, false, nrmRust, 0.8f);
        matTrim   = MakeMat("mat_trim", new Color(0.55f, 0.55f, 0.55f), texConcrete, new Vector2(2f, 0.5f), 0.2f, 0f, false, nrmConcrete, 1f);
        matColumn = MakeMat("mat_column", new Color(0.78f, 0.62f, 0.12f), texRust, new Vector2(1f, 5f), 0.4f, 0.3f, false, nrmRust, 1f);
        matHazard = MakeMat("mat_hazard", Color.white, texHazard, new Vector2(2f, 2f), 0.35f, 0f, false, nrmHazard, 1f);
        matLine   = MakeMat("mat_line", new Color(0.9f, 0.7f, 0.05f), null, null, 0.3f);
        matShelfBlue   = MakeMat("mat_shelfblue", new Color(0.1f, 0.25f, 0.55f), texRust, Vector2.one, 0.4f, 0.4f, false, nrmRust, 1f);
        matShelfOrange = MakeMat("mat_shelforange", new Color(0.9f, 0.4f, 0.05f), texRust, Vector2.one, 0.4f, 0.4f, false, nrmRust, 1f);
        matCard1 = MakeMat("mat_card1", new Color(1f, 0.95f, 0.9f), texCard, Vector2.one, 0.05f, 0f, false, nrmCard, 1f);
        matCard2 = MakeMat("mat_card2", new Color(0.85f, 0.78f, 0.7f), texCard, Vector2.one, 0.05f, 0f, false, nrmCard, 1f);
        matCard3 = MakeMat("mat_card3", new Color(1f, 1f, 1f), texCard, Vector2.one, 0.05f, 0f, false, nrmCard, 1f);
        matGlass = MakeMat("mat_window", new Color(0.3f, 0.45f, 0.7f), null, null, 0.2f, 0f, true);
        matSky   = MakeMat("mat_skylight", new Color(0.35f, 0.5f, 0.8f), null, null, 0.2f, 0f, true);
        matExit  = MakeMat("mat_exit", new Color(0.1f, 0.9f, 0.3f), null, null, 0.2f, 0f, true);
        matBeacon = MakeMat("mat_beacon", new Color(1f, 0.1f, 0.05f), null, null, 0.2f, 0f, true);
        matPuddle = MakeMat("mat_puddle", new Color(0.03f, 0.035f, 0.045f), null, null, 0.97f, 0f);

        Color[] bc = { new Color(0.55f, 0.12f, 0.08f), new Color(0.1f, 0.25f, 0.5f), new Color(0.15f, 0.4f, 0.2f),
                       new Color(0.8f, 0.65f, 0.1f), new Color(0.35f, 0.37f, 0.4f) };
        matBarrels = new Material[bc.Length];
        for (int i = 0; i < bc.Length; i++)
            matBarrels[i] = MakeMat("mat_barrel" + i, bc[i], texRust, new Vector2(2f, 1f), 0.5f, 0.5f, false, nrmRust, 1f);

        // dust particle material (legacy particle shaders work in both built-in and URP)
        matDust = null;
        foreach (string sn in new[] { "Legacy Shaders/Particles/Alpha Blended", "Particles/Standard Unlit" })
        {
            Shader ps = Shader.Find(sn);
            if (ps == null) continue;
            var dm = new Material(ps);
            dm.mainTexture = texDust;
            if (dm.HasProperty("_TintColor")) dm.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            string dp = GenDir + "/mat_dust.mat";
            AssetDatabase.DeleteAsset(dp);
            AssetDatabase.CreateAsset(dm, dp);
            matDust = dm;
            break;
        }

        // --- zombie / weapon / pickup materials (unchanged)
        matZombie = MakeMat("mat_zombie", new Color(0.25f, 0.45f, 0.2f), null, null, 0.1f);
        matSkin   = MakeMat("mat_zskin",  new Color(0.5f, 0.65f, 0.4f), null, null, 0.1f);
        matDark   = MakeMat("mat_dark",   new Color(0.08f, 0.08f, 0.1f), null, null, 0.6f, 0.7f);
        matAmmo   = MakeMat("mat_ammo",   new Color(1f, 0.8f, 0.1f), null, null, 0.5f);
        matHealth = MakeMat("mat_health", new Color(0.9f, 0.1f, 0.1f), null, null, 0.5f);
        matShirt  = MakeMat("mat_zshirt", new Color(0.32f, 0.18f, 0.15f), null, null, 0.05f);
        matPants  = MakeMat("mat_zpants", new Color(0.14f, 0.16f, 0.24f), null, null, 0.05f);
        matBlood  = MakeMat("mat_blood",  new Color(0.35f, 0.02f, 0.02f), null, null, 0.7f);
        matEyes   = MakeMat("mat_zeyes",  new Color(1f, 0.1f, 0.05f), null, null, 0.3f, 0f, true);
        matGunMetal  = MakeMat("mat_gunmetal",  new Color(0.12f, 0.12f, 0.14f), null, null, 0.85f, 0.95f);
        matGunPoly   = MakeMat("mat_gunpoly",   new Color(0.06f, 0.06f, 0.07f), null, null, 0.3f, 0.1f);
        matGunAccent = MakeMat("mat_gunaccent", new Color(0.45f, 0.33f, 0.18f), null, null, 0.35f, 0.2f);
        matLamp   = MakeMat("mat_lamp",   new Color(1f, 0.9f, 0.6f), null, null, 0.2f, 0f, true);
        // door: rusty blue-grey steel
        matDoor   = MakeMat("mat_door",   new Color(0.3f, 0.4f, 0.5f), texRust, new Vector2(2.5f, 2f), 0.5f, 0.7f, false, nrmRust, 1.2f);
    }

    // ------------------------------------------------------------ helpers
    static GameObject Prim(PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat,
                           Transform parent = null, bool keepCollider = true)
    {
        var g = GameObject.CreatePrimitive(type);
        g.name = name;
        if (parent != null) g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        if (!keepCollider) UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());
        return g;
    }

    // decoration: no collider
    static GameObject D(string name, Vector3 pos, Vector3 scale, Material mat, Transform parent)
    {
        return Prim(PrimitiveType.Cube, name, pos, scale, mat, parent, false);
    }

    static GameObject DCyl(string name, Vector3 pos, Vector3 scale, Material mat, Transform parent)
    {
        return Prim(PrimitiveType.Cylinder, name, pos, scale, mat, parent, false);
    }

    static GameObject NoShadow(GameObject g)
    {
        var r = g.GetComponent<Renderer>();
        if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return g;
    }

    static StaticEditorFlags NavFlag()
    {
        try { return (StaticEditorFlags)Enum.Parse(typeof(StaticEditorFlags), "NavigationStatic"); }
        catch { return 0; }
    }

    static void MarkStatic(Transform root)
    {
        StaticEditorFlags nav = NavFlag();
        foreach (var t in root.GetComponentsInChildren<Transform>())
        {
            if (t == root) continue;
            var f = StaticEditorFlags.BatchingStatic;
            if (t.GetComponent<Collider>() != null) f |= nav;   // only solid objects shape the NavMesh
            GameObjectUtility.SetStaticEditorFlags(t.gameObject, f);
        }
    }

    // ------------------------------------------------------------ level
    static void Pilaster(Transform level, Vector3 c, Vector3 size)
    {
        Prim(PrimitiveType.Cube, "Pilaster", c, size, WallMat(Mathf.Max(size.x, size.z), size.y), level);
        D("PilasterBase", new Vector3(c.x, 0.15f, c.z), new Vector3(size.x + 0.12f, 0.3f, size.z + 0.12f), matTrim, level);
        D("PilasterCap", new Vector3(c.x, 5.85f, c.z), new Vector3(size.x + 0.12f, 0.3f, size.z + 0.12f), matTrim, level);
    }

    static void IBeamX(Transform level, float z, float y)
    {
        NoShadow(D("BeamWeb", new Vector3(0, y, z), new Vector3(40f, 0.36f, 0.08f), matSteel, level));
        NoShadow(D("BeamFlangeTop", new Vector3(0, y + 0.2f, z), new Vector3(40f, 0.05f, 0.32f), matSteel, level));
        NoShadow(D("BeamFlangeBot", new Vector3(0, y - 0.2f, z), new Vector3(40f, 0.05f, 0.32f), matSteel, level));
    }

    static void Column(Transform level, Vector3 p)
    {
        Prim(PrimitiveType.Cube, "Column", new Vector3(p.x, 3f, p.z), new Vector3(0.4f, 6f, 0.4f), matColumn, level);
        D("ColumnBase", new Vector3(p.x, 0.05f, p.z), new Vector3(0.85f, 0.1f, 0.85f), matSteelDark, level);
        D("ColumnHazard", new Vector3(p.x, 0.6f, p.z), new Vector3(0.44f, 1.1f, 0.44f), matHazard, level);
        D("ColumnCap", new Vector3(p.x, 5.7f, p.z), new Vector3(0.7f, 0.12f, 0.7f), matSteelDark, level);
    }

    static void Pipe(Transform level, string name, Vector3 pos, float length, int axis, float radius, Material mat)
    {
        var g = DCyl(name, pos, new Vector3(radius * 2f, length * 0.5f, radius * 2f), mat, level);
        g.transform.localRotation = axis == 0 ? Quaternion.Euler(0, 0, 90f) : Quaternion.Euler(90f, 0, 0);
        NoShadow(g);
    }

    static void Window(Transform level, float x, float z, float sign)
    {
        D("WindowGlass", new Vector3(x - sign * 0.04f, 4.6f, z), new Vector3(0.04f, 1.2f, 3f), matGlass, level);
        D("WindowFrameT", new Vector3(x - sign * 0.07f, 5.25f, z), new Vector3(0.1f, 0.1f, 3.2f), matSteelDark, level);
        D("WindowFrameB", new Vector3(x - sign * 0.07f, 3.95f, z), new Vector3(0.1f, 0.1f, 3.2f), matSteelDark, level);
        D("WindowFrameL", new Vector3(x - sign * 0.07f, 4.6f, z - 1.6f), new Vector3(0.1f, 1.3f, 0.1f), matSteelDark, level);
        D("WindowFrameR", new Vector3(x - sign * 0.07f, 4.6f, z + 1.6f), new Vector3(0.1f, 1.3f, 0.1f), matSteelDark, level);
        D("WindowMullion", new Vector3(x - sign * 0.07f, 4.6f, z), new Vector3(0.08f, 1.3f, 0.06f), matSteelDark, level);
        D("WindowSill", new Vector3(x - sign * 0.12f, 3.88f, z), new Vector3(0.25f, 0.06f, 3.4f), matTrim, level);
    }

    static void Extinguisher(Transform level, Vector3 p, Vector3 toWall)
    {
        D("ExtPlate", p + toWall * 0.13f, new Vector3(Mathf.Abs(toWall.x) > 0.5f ? 0.03f : 0.2f, 0.55f, Mathf.Abs(toWall.z) > 0.5f ? 0.03f : 0.2f), matSteelDark, level);
        DCyl("ExtBody", p, new Vector3(0.16f, 0.22f, 0.16f), matPipeRed, level);
        D("ExtValve", p + Vector3.up * 0.27f, new Vector3(0.08f, 0.07f, 0.08f), matDark, level);
        D("ExtHose", p + Vector3.up * 0.1f - toWall * 0.09f, new Vector3(0.03f, 0.2f, 0.03f), matDark, level);
    }

    static void Crate(Transform level, int i, Vector3 c)
    {
        Prim(PrimitiveType.Cube, "Crate_" + i, c, new Vector3(2f, 2f, 2f), matCrate, level);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
                D("CratePost", c + new Vector3(sx * 0.97f, 0f, sz * 0.97f), new Vector3(0.14f, 2.04f, 0.14f), matCrateDark, level);
        foreach (float sy in new[] { -0.93f, 0.93f })
            foreach (float s in new[] { -1f, 1f })
            {
                D("CrateBarX", c + new Vector3(0f, sy, s * 1.0f), new Vector3(2.04f, 0.14f, 0.05f), matCrateDark, level);
                D("CrateBarZ", c + new Vector3(s * 1.0f, sy, 0f), new Vector3(0.05f, 0.14f, 2.04f), matCrateDark, level);
            }
        // diagonal brace on the front
        var br = D("CrateBrace", c + new Vector3(0f, 0f, -1.01f), new Vector3(2.5f, 0.12f, 0.04f), matCrateDark, level);
        br.transform.localRotation = Quaternion.Euler(0, 0, 45f);
        br.transform.localScale = new Vector3(2.55f, 0.12f, 0.04f);
    }

    static void Barrel(Transform level, int i, Vector3 c)
    {
        Material mat = matBarrels[i % matBarrels.Length];
        Prim(PrimitiveType.Cylinder, "Barrel_" + i, c, new Vector3(0.9f, 1f, 0.9f), mat, level);
        foreach (float oy in new[] { -0.62f, 0f, 0.62f })
            DCyl("BarrelRing", c + new Vector3(0, oy, 0), new Vector3(0.94f, 0.035f, 0.94f), matSteelDark, level);
        DCyl("BarrelLid", c + new Vector3(0, 0.99f, 0), new Vector3(0.8f, 0.01f, 0.8f), matSteelDark, level);
        DCyl("BarrelBung", c + new Vector3(0.2f, 1.0f, 0.1f), new Vector3(0.1f, 0.02f, 0.1f), matDark, level);
        if (i % 2 == 0)   // hazard label band
            DCyl("BarrelBand", c + new Vector3(0, 0.3f, 0), new Vector3(0.915f, 0.12f, 0.915f), matHazard, level);
    }

    static void Shelf(Transform level, int idx, Vector3 c, Vector3 size)
    {
        float gy = c.y - size.y * 0.5f, sx = size.x, sz = size.z;
        // solid core keeps the original collision/NavMesh footprint; it reads as the dark back of the rack
        Prim(PrimitiveType.Cube, "ShelfCore_" + idx, c, new Vector3(sx - 0.1f, size.y - 0.1f, sz - 0.3f), matDark, level);
        float[] levels = { 0.2f, 1.1f, 2.0f, 2.95f };
        for (float x = -sx * 0.5f; x <= sx * 0.5f + 0.01f; x += 2f)
            foreach (float sgn in new[] { -1f, 1f })
                D("RackUpright", new Vector3(c.x + x, c.y, c.z + sgn * (sz * 0.5f - 0.04f)), new Vector3(0.08f, size.y, 0.08f), matShelfBlue, level);
        foreach (float lv in levels)
        {
            D("RackBoard", new Vector3(c.x, gy + lv, c.z), new Vector3(sx, 0.04f, sz), matSteel, level);
            foreach (float sgn in new[] { -1f, 1f })
                D("RackBeam", new Vector3(c.x, gy + lv - 0.06f, c.z + sgn * (sz * 0.5f - 0.025f)), new Vector3(sx, 0.1f, 0.05f), matShelfOrange, level);
        }
        Material[] cards = { matCard1, matCard2, matCard3 };
        var rng = new System.Random(100 + idx);
        for (int li = 0; li < 3; li++)
        {
            float x = -sx * 0.5f + 0.2f;
            while (x < sx * 0.5f - 0.5f)
            {
                float w = 0.45f + (float)rng.NextDouble() * 0.5f;
                float h = 0.3f + (float)rng.NextDouble() * 0.5f;
                float dep = Mathf.Min(sz * 0.85f, 0.5f + (float)rng.NextDouble() * 0.5f);
                if (rng.NextDouble() < 0.12) { x += w + 0.1f; continue; }
                D("StockBox", new Vector3(c.x + x + w * 0.5f, gy + levels[li] + 0.02f + h * 0.5f, c.z + ((float)rng.NextDouble() - 0.5f) * 0.1f),
                  new Vector3(w, h, dep), cards[rng.Next(cards.Length)], level);
                x += w + 0.06f;
            }
        }
    }

    static void Container(Transform level, int idx, Vector3 p, Color paint, float doorSide)
    {
        Material m = MakeMat("mat_container" + idx, paint, texMetal, new Vector2(2.5f, 1.1f), 0.35f, 0.4f, false, nrmMetal, 1f);
        Prim(PrimitiveType.Cube, "Container_" + idx, new Vector3(p.x, 1.3f, p.z), new Vector3(2.4f, 2.6f, 6f), m, level);
        D("ContainerTopRail", new Vector3(p.x, 2.57f, p.z), new Vector3(2.46f, 0.12f, 6.06f), matSteelDark, level);
        D("ContainerBotRail", new Vector3(p.x, 0.09f, p.z), new Vector3(2.46f, 0.18f, 6.06f), matSteelDark, level);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
                D("ContainerPost", new Vector3(p.x + sx * 1.2f, 1.3f, p.z + sz * 3f), new Vector3(0.16f, 2.6f, 0.16f), matSteelDark, level);
        float ez = p.z + doorSide * 3.03f;
        foreach (float rx in new[] { -0.8f, -0.3f, 0.3f, 0.8f })
        {
            DCyl("LockRod", new Vector3(p.x + rx, 1.3f, ez), new Vector3(0.05f, 1.15f, 0.05f), matSteel, level);
            D("LockHandle", new Vector3(p.x + rx, 1.25f, ez + doorSide * 0.04f), new Vector3(0.12f, 0.05f, 0.05f), matSteelDark, level);
        }
        D("DoorSeam", new Vector3(p.x, 1.3f, ez), new Vector3(0.03f, 2.4f, 0.03f), matDark, level);
    }

    static void Pallet(Transform level, int idx, Vector3 pos, float yaw)
    {
        var root = new GameObject("PalletStack_" + idx).transform;
        root.SetParent(level, false);
        root.position = pos; root.rotation = Quaternion.Euler(0, yaw, 0);
        for (int i = 0; i < 5; i++)
            D("PalletPlank", new Vector3(0, 0.135f, -0.5f + i * 0.25f), new Vector3(1.2f, 0.03f, 0.17f), matPalletWood, root);
        foreach (float rx in new[] { -0.5f, 0f, 0.5f })
            D("PalletRunner", new Vector3(rx, 0.06f, 0), new Vector3(0.1f, 0.12f, 1.2f), matPalletWood, root);
        Material[] cards = { matCard1, matCard2, matCard3 };
        Prim(PrimitiveType.Cube, "LoadLow", new Vector3(0, 0.475f, 0), new Vector3(1.1f, 0.65f, 1.1f), cards[idx % 3], root);
        Prim(PrimitiveType.Cube, "LoadHigh", new Vector3(0.02f, 1.1f, 0), new Vector3(1.0f, 0.6f, 1.0f), cards[(idx + 1) % 3], root);
        D("WrapBand", new Vector3(0, 0.48f, 0), new Vector3(1.115f, 0.03f, 1.115f), matDark, root);
    }

    static void BuildLevel()
    {
        var level = new GameObject("Level").transform;

        // ---- shell
        Prim(PrimitiveType.Cube, "Floor", new Vector3(0, -0.5f, 0), new Vector3(40, 1, 40), matFloor, level);
        Prim(PrimitiveType.Cube, "Roof", new Vector3(0, 6.5f, 0), new Vector3(41, 1, 41), matRoof, level);
        Prim(PrimitiveType.Cube, "Wall_North", new Vector3(0, 3, 20.5f), new Vector3(41, 6, 1), WallMat(41f, 6f), level);
        Prim(PrimitiveType.Cube, "Wall_East", new Vector3(20.5f, 3, 0), new Vector3(1, 6, 41), WallMat(41f, 6f), level);
        Prim(PrimitiveType.Cube, "Wall_West", new Vector3(-20.5f, 3, 0), new Vector3(1, 6, 41), WallMat(41f, 6f), level);
        Prim(PrimitiveType.Cube, "Wall_South_L", new Vector3(-11.75f, 3, -20.5f), new Vector3(17.5f, 6, 1), WallMat(17.5f, 6f), level);
        Prim(PrimitiveType.Cube, "Wall_South_R", new Vector3(11.75f, 3, -20.5f), new Vector3(17.5f, 6, 1), WallMat(17.5f, 6f), level);
        Prim(PrimitiveType.Cube, "Lintel", new Vector3(0, 5.5f, -20.5f), new Vector3(6, 1, 1), WallMat(6f, 1f), level);

        // ---- wall dado (painted lower band) + cap rail
        D("Dado_N", new Vector3(0, 0.65f, 19.97f), new Vector3(40f, 1.3f, 0.06f), matPaint, level);
        D("Dado_E", new Vector3(19.97f, 0.65f, 0), new Vector3(0.06f, 1.3f, 40f), matPaint, level);
        D("Dado_W", new Vector3(-19.97f, 0.65f, 0), new Vector3(0.06f, 1.3f, 40f), matPaint, level);
        D("Dado_SL", new Vector3(-11.6f, 0.65f, -19.97f), new Vector3(16.8f, 1.3f, 0.06f), matPaint, level);
        D("Dado_SR", new Vector3(11.6f, 0.65f, -19.97f), new Vector3(16.8f, 1.3f, 0.06f), matPaint, level);
        D("DadoCap_N", new Vector3(0, 1.33f, 19.94f), new Vector3(40f, 0.07f, 0.12f), matTrim, level);
        D("DadoCap_E", new Vector3(19.94f, 1.33f, 0), new Vector3(0.12f, 0.07f, 40f), matTrim, level);
        D("DadoCap_W", new Vector3(-19.94f, 1.33f, 0), new Vector3(0.12f, 0.07f, 40f), matTrim, level);
        D("DadoCap_SL", new Vector3(-11.6f, 1.33f, -19.94f), new Vector3(16.8f, 0.07f, 0.12f), matTrim, level);
        D("DadoCap_SR", new Vector3(11.6f, 1.33f, -19.94f), new Vector3(16.8f, 0.07f, 0.12f), matTrim, level);

        // ---- pilasters (structural bays)
        foreach (float z in new[] { -16f, -8f, 0f, 8f, 16f })
        {
            Pilaster(level, new Vector3(19.7f, 3f, z), new Vector3(0.6f, 6f, 0.7f));
            Pilaster(level, new Vector3(-19.7f, 3f, z), new Vector3(0.6f, 6f, 0.7f));
        }
        foreach (float x in new[] { -16f, -8f, 0f, 8f, 16f })
            Pilaster(level, new Vector3(x, 3f, 19.7f), new Vector3(0.7f, 6f, 0.6f));
        foreach (float x in new[] { -16f, -8f, 8f, 16f })
            Pilaster(level, new Vector3(x, 3f, -19.7f), new Vector3(0.7f, 6f, 0.6f));

        // ---- clerestory windows (moonlight glow)
        foreach (float z in new[] { -12f, -4f, 4f, 12f })
        {
            Window(level, 19.98f, z, 1f);
            Window(level, -19.98f, z, -1f);
        }

        // ---- roof structure: I-beams, columns, skylights, ducts, pipes
        foreach (float z in new[] { -15f, -5f, 5f, 15f }) IBeamX(level, z, 5.72f);
        foreach (float x in new[] { -7f, 7f })
            foreach (float z in new[] { -15f, 15f }) Column(level, new Vector3(x, 0, z));
        foreach (float z in new[] { -10f, 0f, 10f })
        {
            NoShadow(D("Skylight", new Vector3(0, 5.97f, z), new Vector3(7f, 0.05f, 1.6f), matSky, level));
            NoShadow(D("SkylightFrameA", new Vector3(0, 5.96f, z - 0.85f), new Vector3(7.2f, 0.07f, 0.1f), matSteelDark, level));
            NoShadow(D("SkylightFrameB", new Vector3(0, 5.96f, z + 0.85f), new Vector3(7.2f, 0.07f, 0.1f), matSteelDark, level));
        }
        foreach (float x in new[] { -5f, 5f })
        {
            NoShadow(D("Duct", new Vector3(x, 5.15f, 0), new Vector3(0.9f, 0.6f, 38f), matSteel, level));
            foreach (float z in new[] { -15f, -5f, 5f, 15f })
                NoShadow(D("DuctStrap", new Vector3(x, 5.15f, z), new Vector3(0.96f, 0.66f, 0.06f), matSteelDark, level));
        }
        Pipe(level, "Pipe_N1", new Vector3(0, 4.7f, 19.2f), 40f, 0, 0.14f, matSteelDark);
        Pipe(level, "Pipe_N2", new Vector3(0, 4.35f, 19.2f), 40f, 0, 0.09f, matPipeRed);
        Pipe(level, "Pipe_E", new Vector3(19.2f, 4.7f, 0), 40f, 2, 0.14f, matSteelDark);
        Pipe(level, "Pipe_W", new Vector3(-19.2f, 4.7f, 0), 40f, 2, 0.14f, matSteelDark);
        Pipe(level, "FirePipe_E", new Vector3(19.2f, 4.35f, 0), 40f, 2, 0.09f, matPipeRed);
        Pipe(level, "FirePipe_W", new Vector3(-19.2f, 4.35f, 0), 40f, 2, 0.09f, matPipeRed);
        for (float s = -16f; s <= 16f; s += 8f)
        {
            NoShadow(D("PipeClampN", new Vector3(s + 4f, 4.55f, 19.2f), new Vector3(0.1f, 0.65f, 0.1f), matSteelDark, level));
            NoShadow(D("PipeClampE", new Vector3(19.2f, 4.55f, s + 4f), new Vector3(0.1f, 0.65f, 0.1f), matSteelDark, level));
            NoShadow(D("PipeClampW", new Vector3(-19.2f, 4.55f, s + 4f), new Vector3(0.1f, 0.65f, 0.1f), matSteelDark, level));
        }

        // ---- loading door frame, exit sign, alarm beacon
        D("DoorFrame_L", new Vector3(-3.3f, 2.5f, -19.9f), new Vector3(0.6f, 5f, 0.2f), matColumn, level);
        D("DoorFrame_R", new Vector3(3.3f, 2.5f, -19.9f), new Vector3(0.6f, 5f, 0.2f), matColumn, level);
        D("DoorHeader", new Vector3(0, 4.75f, -19.9f), new Vector3(7.2f, 0.5f, 0.2f), matColumn, level);
        D("ExitSign", new Vector3(0, 5.45f, -19.93f), new Vector3(1.1f, 0.35f, 0.06f), matExit, level);
        D("BeaconBase", new Vector3(-3.9f, 4.4f, -19.9f), new Vector3(0.3f, 0.12f, 0.2f), matDark, level);
        DCyl("BeaconLens", new Vector3(-3.9f, 4.55f, -19.85f), new Vector3(0.2f, 0.1f, 0.2f), matBeacon, level);

        // ---- containers (solid cover along the side walls)
        Container(level, 0, new Vector3(-17.5f, 0f, -6.5f), new Color(0.5f, 0.17f, 0.1f), 1f);
        Container(level, 1, new Vector3(17.6f, 0f, -6.5f), new Color(0.17f, 0.28f, 0.4f), -1f);

        // ---- crates with timber battens
        Vector3[] crates = {
            new Vector3(-10,1,-3), new Vector3(-10,3,-3), new Vector3(8,1,0), new Vector3(10.2f,1,0),
            new Vector3(9,3,0), new Vector3(-6,1,6), new Vector3(4,1,8), new Vector3(-14,1,10), new Vector3(14,1,12) };
        for (int i = 0; i < crates.Length; i++) Crate(level, i, crates[i]);

        // ---- storage racks with stock (same footprint as before)
        Vector3[] shelves = { new Vector3(-14, 1.5f, -12), new Vector3(14, 1.5f, -12), new Vector3(0, 1.5f, 11) };
        Vector3[] shelfScale = { new Vector3(6, 3, 1.2f), new Vector3(6, 3, 1.2f), new Vector3(8, 3, 1) };
        for (int i = 0; i < shelves.Length; i++) Shelf(level, i, shelves[i], shelfScale[i]);

        // ---- barrels
        Vector3[] barrels = { new Vector3(-3,1,-8), new Vector3(3,1,-9), new Vector3(15,1,-15),
                              new Vector3(-16,1,-2), new Vector3(16,1,6), new Vector3(-2,1,15) };
        for (int i = 0; i < barrels.Length; i++) Barrel(level, i, barrels[i]);

        // ---- pallet stacks
        Pallet(level, 0, new Vector3(-18f, 0, 11f), 12f);
        Pallet(level, 1, new Vector3(17.5f, 0, -1.2f), -8f);
        Pallet(level, 2, new Vector3(-6.5f, 0, -17.5f), 25f);
        Pallet(level, 3, new Vector3(18f, 0, 13f), 0f);

        // ---- fire extinguishers on the pilasters
        Extinguisher(level, new Vector3(-8f, 1.35f, 19.32f), new Vector3(0, 0, 1));
        Extinguisher(level, new Vector3(8f, 1.35f, 19.32f), new Vector3(0, 0, 1));
        Extinguisher(level, new Vector3(8f, 1.35f, -19.32f), new Vector3(0, 0, -1));

        MarkStatic(level);
    }

    // ------------------------------------------------------------ lighting & atmosphere
    static void BuildLights()
    {
        // dim cool fill ("moonlight through the windows")
        var sun = new GameObject("Directional Light");
        var sl = sun.AddComponent<Light>();
        sl.type = UnityEngine.LightType.Directional; sl.intensity = 0.22f; sl.color = new Color(0.55f, 0.68f, 1f);
        sl.shadows = LightShadows.None;
        sun.transform.rotation = Quaternion.Euler(50, -30, 0);

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.15f, 0.17f, 0.24f);
        RenderSettings.ambientEquatorColor = new Color(0.11f, 0.12f, 0.16f);
        RenderSettings.ambientGroundColor = new Color(0.05f, 0.05f, 0.06f);
        RenderSettings.skybox = null;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogDensity = 0.016f;
        RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.08f);

        // reflections for metal / wet concrete (no skybox in a closed hall)
        var probeGo = new GameObject("ReflectionProbe");
        probeGo.transform.position = new Vector3(0, 3f, 0);
        var probe = probeGo.AddComponent<ReflectionProbe>();
        probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
        probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.OnAwake;
        probe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.NoTimeSlicing;
        probe.size = new Vector3(42f, 8f, 42f);
        probe.boxProjection = true;
        probe.resolution = 128;
        probe.hdr = true;
        probe.intensity = 1f;
        probe.farClipPlane = 60f;

        var lighting = new GameObject("Lighting").transform;

        // hanging warehouse lamps (point lights); two of them flicker
        Vector3[] pos = { new Vector3(-10,5,-10), new Vector3(10,5,-10), new Vector3(-10,5,10),
                          new Vector3(10,5,10), new Vector3(0,5,0) };
        for (int i = 0; i < pos.Length; i++)
        {
            Vector3 p = pos[i];
            NoShadow(DCyl("LampChain", new Vector3(p.x, 5.75f, p.z), new Vector3(0.03f, 0.25f, 0.03f), matSteelDark, lighting));
            NoShadow(DCyl("LampShade", new Vector3(p.x, 5.45f, p.z), new Vector3(0.85f, 0.05f, 0.85f), matSteelDark, lighting));
            NoShadow(DCyl("LampCap", new Vector3(p.x, 5.53f, p.z), new Vector3(0.3f, 0.05f, 0.3f), matSteelDark, lighting));
            NoShadow(Prim(PrimitiveType.Sphere, "Lamp_" + i, new Vector3(p.x, 5.2f, p.z), new Vector3(0.3f, 0.3f, 0.3f), matLamp, lighting, false));

            var go = new GameObject("PointLight_" + i);
            go.transform.SetParent(lighting, false);
            go.transform.position = new Vector3(p.x, 5.1f, p.z);
            var l = go.AddComponent<Light>();
            l.type = UnityEngine.LightType.Point; l.color = new Color(1f, 0.84f, 0.6f);
            l.intensity = 1.6f; l.range = 22f;
            if (i == 1 || i == 2) { l.shadows = LightShadows.None; go.AddComponent<FlickerLight>(); }
            else { l.shadows = LightShadows.Soft; l.shadowStrength = 0.85f; }
        }

        // pulsing red alarm above the loading door
        var alarm = new GameObject("DoorAlarm");
        alarm.transform.SetParent(lighting, false);
        alarm.transform.position = new Vector3(-3.4f, 4.4f, -18.8f);
        var al = alarm.AddComponent<Light>();
        al.type = UnityEngine.LightType.Point; al.color = new Color(1f, 0.12f, 0.08f);
        al.intensity = 1.0f; al.range = 9f; al.shadows = LightShadows.None;
        var fl = alarm.AddComponent<FlickerLight>();
        fl.minIntensity = 0.0f; fl.maxIntensity = 1.6f; fl.flickerSpeed = 1.2f;

        // floating dust motes catching the lamp light
        if (matDust != null)
        {
            var dust = new GameObject("DustMotes");
            dust.transform.position = new Vector3(0, 3f, 0);
            var ps = dust.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.prewarm = true; main.playOnAwake = true;
            main.startLifetime = 14f;
            main.startSpeed = 0.03f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.09f);
            main.startColor = new Color(1f, 0.93f, 0.8f, 0.35f);
            main.maxParticles = 350;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 26f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(38f, 5f, 38f);
            var vel = ps.velocityOverLifetime; vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.03f, 0.05f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.15f; noise.frequency = 0.3f;
            var psr = dust.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = matDust;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
        }
    }

    // ------------------------------------------------------------ floor decals / debris (after NavMesh bake)
    static void BuildDecals()
    {
        var dec = new GameObject("Decals").transform;
        var rng = new System.Random(21);

        // perimeter safety line + dashed aisle lines
        D("Line_N", new Vector3(0, 0.006f, 17.6f), new Vector3(35.2f, 0.012f, 0.15f), matLine, dec);
        D("Line_S_L", new Vector3(-10.6f, 0.006f, -17.6f), new Vector3(14f, 0.012f, 0.15f), matLine, dec);
        D("Line_S_R", new Vector3(10.6f, 0.006f, -17.6f), new Vector3(14f, 0.012f, 0.15f), matLine, dec);
        D("Line_E", new Vector3(17.6f, 0.006f, 0), new Vector3(0.15f, 0.012f, 35.2f), matLine, dec);
        D("Line_W", new Vector3(-17.6f, 0.006f, 0), new Vector3(0.15f, 0.012f, 35.2f), matLine, dec);
        foreach (float ax in new[] { -2.5f, 2.5f })
            for (float z = -16.5f; z < 16.5f; z += 3f)
                D("Dash", new Vector3(ax, 0.006f, z + 1f), new Vector3(0.12f, 0.012f, 2f), matLine, dec);
        D("DoorHazardStrip", new Vector3(0, 0.007f, -19.2f), new Vector3(6f, 0.014f, 1.1f), matHazard, dec);

        // puddles and oil spills (glossy, reflective)
        Vector3[] pud = { new Vector3(-4, 0, 3), new Vector3(6, 0, -13), new Vector3(-12, 0, 14), new Vector3(2, 0, 16), new Vector3(13, 0, 4) };
        for (int i = 0; i < pud.Length; i++)
        {
            float w = 1.6f + (float)rng.NextDouble() * 1.4f, d = 1.0f + (float)rng.NextDouble() * 1.0f;
            var p = DCyl("Puddle_" + i, pud[i] + Vector3.up * 0.006f, new Vector3(w, 0.004f, d), matPuddle, dec);
            p.transform.localRotation = Quaternion.Euler(0, (float)rng.NextDouble() * 180f, 0);
            NoShadow(p);
        }

        // blood pools, splatters and drag marks
        Vector3[] blood = { new Vector3(0, 0, -17), new Vector3(-6, 0, 12), new Vector3(12, 0, 9), new Vector3(-13, 0, 6), new Vector3(5, 0, -3) };
        for (int i = 0; i < blood.Length; i++)
        {
            for (int k = 0; k < 5; k++)
            {
                float s = (k == 0 ? 1.4f : 0.15f + (float)rng.NextDouble() * 0.5f);
                Vector3 o = k == 0 ? Vector3.zero : new Vector3((float)(rng.NextDouble() - 0.5) * 2.2f, 0, (float)(rng.NextDouble() - 0.5) * 2.2f);
                var b = DCyl("Blood", blood[i] + o + Vector3.up * 0.008f, new Vector3(s, 0.004f, s * (0.6f + (float)rng.NextDouble() * 0.6f)), matBlood, dec);
                b.transform.localRotation = Quaternion.Euler(0, (float)rng.NextDouble() * 180f, 0);
                NoShadow(b);
            }
            var drag = DCyl("BloodDrag", blood[i] + new Vector3(0.6f, 0.009f, 1.8f), new Vector3(0.35f, 0.004f, 2.4f), matBlood, dec);
            NoShadow(drag);
        }

        // loose cardboard debris
        Material[] cards = { matCard1, matCard2, matCard3 };
        for (int i = 0; i < 14; i++)
        {
            float sx = 0.2f + (float)rng.NextDouble() * 0.3f, sy = 0.1f + (float)rng.NextDouble() * 0.2f, sz = 0.2f + (float)rng.NextDouble() * 0.3f;
            var g = D("Debris", new Vector3((float)(rng.NextDouble() * 34 - 17), sy * 0.5f, (float)(rng.NextDouble() * 34 - 17)),
                      new Vector3(sx, sy, sz), cards[rng.Next(3)], dec);
            g.transform.localRotation = Quaternion.Euler((float)(rng.NextDouble() * 12 - 6), (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() * 12 - 6));
        }
        MarkStatic(dec);
    }

    // ------------------------------------------------------------ NavMesh
    static void BakeNavMesh()
    {
        try
        {
            Type st = Type.GetType("Unity.AI.Navigation.NavMeshSurface, Unity.AI.Navigation");
            if (st != null)
            {
                var go = new GameObject("NavMesh");
                var surf = go.AddComponent(st);
                try   // only solid (collider) objects shape the NavMesh, not the decorative detail
                {
                    var geo = st.GetProperty("useGeometry");
                    if (geo != null) geo.SetValue(surf, Enum.ToObject(geo.PropertyType, 1), null);   // PhysicsColliders
                }
                catch (Exception e) { Debug.LogWarning("Could not set NavMesh geometry source: " + e.Message); }
                st.GetMethod("BuildNavMesh", Type.EmptyTypes).Invoke(surf, null);
                var data = st.GetProperty("navMeshData").GetValue(surf) as UnityEngine.Object;
                if (data != null)
                {
                    string p = "Assets/Scenes/Warehouse_NavMesh.asset";
                    AssetDatabase.DeleteAsset(p);
                    AssetDatabase.CreateAsset(data, p);
                }
                Debug.Log("NavMesh baked (AI Navigation package).");
                return;
            }
            Type lb = Type.GetType("UnityEditor.AI.NavMeshBuilder, UnityEditor");
            MethodInfo m = lb != null ? lb.GetMethod("BuildNavMesh", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null) : null;
            if (m != null) { m.Invoke(null, null); Debug.Log("NavMesh baked (legacy)."); return; }
        }
        catch (Exception e) { Debug.LogWarning("NavMesh bake failed: " + e.Message); }
        Debug.LogWarning("NavMesh not baked (install the 'AI Navigation' package). Zombies will use simple straight-line chase.");
    }

    // ------------------------------------------------------------ zombie prefab
    static GameObject MakeZombiePrefab()
    {
        var root = new GameObject("Zombie");
        var col = root.AddComponent<CapsuleCollider>();
        col.center = new Vector3(0, 1, 0); col.height = 2f; col.radius = 0.45f;

        var agent = root.AddComponent<NavMeshAgent>();
        agent.radius = 0.45f; agent.height = 2f; agent.speed = 2.2f;
        agent.acceleration = 12f; agent.angularSpeed = 360f; agent.stoppingDistance = 1.2f;

        var h = root.AddComponent<Health>(); h.maxHealth = 75f;
        var z = root.AddComponent<ZombieAI>();

        var model = new GameObject("Model").transform;
        model.SetParent(root.transform, false);

        // Hunched torso (torn shirt) + belly/blood patches
        var torso = new GameObject("Torso").transform;
        torso.SetParent(model, false);
        torso.localPosition = new Vector3(0, 1.0f, 0);
        torso.localRotation = Quaternion.Euler(18f, 0, 0);          // hunched forward
        Prim(PrimitiveType.Cube, "Chest", new Vector3(0, 0.35f, 0), new Vector3(0.7f, 0.65f, 0.38f), matShirt, torso, false);
        Prim(PrimitiveType.Cube, "Belly", new Vector3(0, -0.12f, 0.02f), new Vector3(0.6f, 0.4f, 0.34f), matSkin, torso, false);  // torn shirt shows skin
        Prim(PrimitiveType.Cube, "BloodChest", new Vector3(0.12f, 0.4f, 0.2f), new Vector3(0.28f, 0.3f, 0.02f), matBlood, torso, false);
        Prim(PrimitiveType.Cube, "BloodSide", new Vector3(-0.36f, 0.2f, 0.05f), new Vector3(0.02f, 0.3f, 0.2f), matBlood, torso, false);

        // Head: skull, jaw, glowing eyes, messy hair
        var head = new GameObject("Head").transform;
        head.SetParent(torso, false);
        head.localPosition = new Vector3(0, 0.82f, 0.1f);
        head.localRotation = Quaternion.Euler(-12f, 0, 8f);          // lolling head
        Prim(PrimitiveType.Sphere, "Skull", Vector3.zero, new Vector3(0.42f, 0.46f, 0.44f), matSkin, head, false);
        Prim(PrimitiveType.Cube, "Jaw", new Vector3(0, -0.2f, 0.05f), new Vector3(0.26f, 0.12f, 0.28f), matSkin, head, false);
        Prim(PrimitiveType.Cube, "Mouth", new Vector3(0, -0.15f, 0.15f), new Vector3(0.18f, 0.05f, 0.1f), matBlood, head, false);
        Prim(PrimitiveType.Sphere, "EyeL", new Vector3(-0.1f, 0.04f, 0.19f), new Vector3(0.08f, 0.08f, 0.06f), matEyes, head, false);
        Prim(PrimitiveType.Sphere, "EyeR", new Vector3(0.1f, 0.04f, 0.19f), new Vector3(0.08f, 0.08f, 0.06f), matEyes, head, false);
        Prim(PrimitiveType.Cube, "Hair", new Vector3(0, 0.19f, -0.04f), new Vector3(0.36f, 0.1f, 0.36f), matDark, head, false);

        // Arms reaching forward (pivot at the shoulder so they can swing)
        Transform armL = MakeLimb("ArmL", torso, new Vector3(-0.46f, 0.6f, 0), Quaternion.Euler(-80f, 0, -6f), new Vector3(0.17f, 0.7f, 0.17f), matShirt, 0.35f, matSkin);
        Transform armR = MakeLimb("ArmR", torso, new Vector3(0.46f, 0.6f, 0), Quaternion.Euler(-65f, 0, 6f), new Vector3(0.17f, 0.7f, 0.17f), matShirt, 0.35f, matSkin);

        // Legs (pivot at the hip), ragged trousers + dark shoes
        Transform legL = MakeLimb("LegL", model, new Vector3(-0.2f, 0.9f, 0), Quaternion.identity, new Vector3(0.25f, 0.85f, 0.27f), matPants, -0.4f, matDark);
        Transform legR = MakeLimb("LegR", model, new Vector3(0.2f, 0.9f, 0), Quaternion.identity, new Vector3(0.25f, 0.85f, 0.27f), matPants, -0.4f, matDark);

        z.modelRoot = model;
        z.armL = armL; z.armR = armR; z.legL = legL; z.legR = legR;
        z.baseArmL = armL.localRotation; z.baseArmR = armR.localRotation;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        UnityEngine.Object.DestroyImmediate(root);
        return prefab;
    }

    // Limb with its pivot at the top: a long segment hanging down + a hand/foot at the end
    static Transform MakeLimb(string name, Transform parent, Vector3 pivotPos, Quaternion rot, Vector3 size, Material mat, float endY, Material endMat)
    {
        var pivot = new GameObject(name).transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = pivotPos;
        pivot.localRotation = rot;
        Prim(PrimitiveType.Cube, "Segment", new Vector3(0, -size.y * 0.5f, 0), size, mat, pivot, false);
        bool foot = endY < 0f;
        Prim(PrimitiveType.Cube, foot ? "Foot" : "Hand",
             new Vector3(0, -size.y + (foot ? 0.05f : 0.05f), foot ? 0.07f : 0f),
             foot ? new Vector3(size.x * 1.1f, 0.12f, size.z * 1.7f) : new Vector3(size.x * 1.15f, 0.2f, size.z * 1.15f), endMat, pivot, false);
        return pivot;
    }

    // ------------------------------------------------------------ player
    static void BuildPlayer(out Health health, out WeaponShooting weapon, out Transform playerTf)
    {
        var player = new GameObject("Player");
        player.tag = "Player";
        player.transform.position = new Vector3(0, 1, -12);
        player.transform.rotation = Quaternion.Euler(0, 0, 0);

        var cc = player.AddComponent<CharacterController>();
        cc.height = 1.8f; cc.radius = 0.4f; cc.center = Vector3.zero;
        health = player.AddComponent<Health>(); health.maxHealth = 100f;
        var pc = player.AddComponent<PlayerController>();

        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(player.transform, false);
        camGo.transform.localPosition = new Vector3(0, 0.65f, 0);
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 70f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 200f;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.02f, 0.02f, 0.03f);
        camGo.AddComponent<AudioListener>();
        var audio = camGo.AddComponent<AudioSource>(); audio.playOnAwake = false;
        pc.cameraPivot = camGo.transform;

        // gun: assault rifle assembled from parts (all children of an empty "Gun" root used for recoil)
        var gun = new GameObject("Gun");
        gun.transform.SetParent(camGo.transform, false);
        gun.transform.localPosition = new Vector3(0.26f, -0.24f, 0.55f);
        gun.transform.localRotation = Quaternion.Euler(0, -2f, 0);
        var g = gun.transform;
        Prim(PrimitiveType.Cube, "Receiver",  new Vector3(0, 0, 0.0f),        new Vector3(0.075f, 0.1f, 0.42f),  matGunMetal,  g, false);
        Prim(PrimitiveType.Cube, "TopRail",   new Vector3(0, 0.06f, 0.02f),    new Vector3(0.04f, 0.02f, 0.38f),  matGunPoly,   g, false);
        Prim(PrimitiveType.Cube, "Handguard", new Vector3(0, -0.005f, 0.38f),  new Vector3(0.085f, 0.085f, 0.3f), matGunAccent, g, false);
        var barrel = Prim(PrimitiveType.Cylinder, "Barrel", new Vector3(0, 0.01f, 0.68f), new Vector3(0.025f, 0.12f, 0.025f), matGunMetal, g, false);
        barrel.transform.localRotation = Quaternion.Euler(90f, 0, 0);
        var muzzle = Prim(PrimitiveType.Cylinder, "MuzzleBrake", new Vector3(0, 0.01f, 0.8f), new Vector3(0.04f, 0.03f, 0.04f), matGunPoly, g, false);
        muzzle.transform.localRotation = Quaternion.Euler(90f, 0, 0);
        Prim(PrimitiveType.Cube, "FrontSight", new Vector3(0, 0.07f, 0.72f),  new Vector3(0.012f, 0.05f, 0.012f), matGunPoly,  g, false);
        Prim(PrimitiveType.Cube, "RearSight",  new Vector3(0, 0.075f, -0.1f), new Vector3(0.03f, 0.04f, 0.02f),   matGunPoly,  g, false);
        var mag = Prim(PrimitiveType.Cube, "Magazine", new Vector3(0, -0.14f, 0.08f), new Vector3(0.06f, 0.2f, 0.09f), matGunPoly, g, false);
        mag.transform.localRotation = Quaternion.Euler(-12f, 0, 0);
        var grip = Prim(PrimitiveType.Cube, "Grip", new Vector3(0, -0.13f, -0.1f), new Vector3(0.055f, 0.15f, 0.07f), matGunPoly, g, false);
        grip.transform.localRotation = Quaternion.Euler(18f, 0, 0);
        Prim(PrimitiveType.Cube, "Stock", new Vector3(0, -0.02f, -0.34f), new Vector3(0.06f, 0.11f, 0.26f), matGunAccent, g, false);
        Prim(PrimitiveType.Cube, "StockPad", new Vector3(0, -0.02f, -0.48f), new Vector3(0.065f, 0.13f, 0.03f), matGunPoly, g, false);
        var flashGo = new GameObject("MuzzleFlash");
        flashGo.transform.SetParent(camGo.transform, false);
        flashGo.transform.localPosition = new Vector3(0.27f, -0.22f, 1.42f);
        var flash = flashGo.AddComponent<Light>();
        flash.type = UnityEngine.LightType.Point; flash.color = new Color(1f, 0.6f, 0.2f); flash.range = 8f; flash.intensity = 3f;
        flash.shadows = LightShadows.None; flash.enabled = false;

        weapon = camGo.AddComponent<WeaponShooting>();
        weapon.cam = cam; weapon.weaponModel = gun.transform; weapon.muzzleFlash = flash; weapon.audioSource = audio;
        playerTf = player.transform;
    }

    // ------------------------------------------------------------ game objects
    static void BuildGameObjects(GameObject zombiePrefab, Health playerHealth, WeaponShooting weapon, Transform playerTf)
    {
        // game manager + HUD
        var gmGo = new GameObject("GameManager");
        var gm = gmGo.AddComponent<GameManager>(); gm.playerHealth = playerHealth;
        var hud = gmGo.AddComponent<GameHUD>(); hud.playerHealth = playerHealth; hud.weapon = weapon;

        // spawner
        var sp = new GameObject("Spawner");
        var spawner = sp.AddComponent<ZombieSpawner>();
        spawner.zombiePrefab = zombiePrefab;
        Vector3[] spPos = { new Vector3(-15,0,17), new Vector3(0,0,17), new Vector3(15,0,17),
                            new Vector3(-17,0,2), new Vector3(17,0,2) };
        var spList = new List<Transform>();
        for (int i = 0; i < spPos.Length; i++)
        {
            var t = new GameObject("SpawnPoint_" + i).transform;
            t.SetParent(sp.transform, false);
            t.position = spPos[i];
            t.rotation = Quaternion.Euler(0, 180, 0);
            spList.Add(t);
        }
        spawner.spawnPoints = spList.ToArray();

        // pickups
        var pk = new GameObject("Pickups").transform;
        Vector3[] ammo = { new Vector3(-8,0.8f,-9), new Vector3(12,0.8f,-6), new Vector3(-15,0.8f,5), new Vector3(5,0.8f,14), new Vector3(0,0.8f,-4) };
        for (int i = 0; i < ammo.Length; i++) MakePickup("AmmoBox_" + i, ammo[i], matAmmo, PickupType.Ammo, 30, pk);
        Vector3[] med = { new Vector3(14,0.8f,-14), new Vector3(-4,0.8f,10), new Vector3(10,0.8f,16) };
        for (int i = 0; i < med.Length; i++) MakePickup("MedKit_" + i, med[i], matHealth, PickupType.Health, 40, pk);

        // door (press E): root object moved by SlidingDoor, detailed slab as child
        var door = new GameObject("Door");
        door.transform.position = new Vector3(0, 2.5f, -20.5f);
        Prim(PrimitiveType.Cube, "DoorSlab", Vector3.zero, new Vector3(6f, 5f, 0.6f), matDoor, door.transform);
        foreach (float ry in new[] { -1.6f, -0.5f, 0.6f, 1.7f })
            foreach (float sz in new[] { -1f, 1f })
                Prim(PrimitiveType.Cube, "DoorRib", new Vector3(0, ry, sz * 0.33f), new Vector3(5.8f, 0.15f, 0.08f), matSteelDark, door.transform, false);
        foreach (float sz in new[] { -1f, 1f })
        {
            Prim(PrimitiveType.Cube, "DoorHazard", new Vector3(0, -2.25f, sz * 0.001f), new Vector3(6f, 0.5f, 0.62f), matHazard, door.transform, false);
            Prim(PrimitiveType.Cube, "DoorHandle", new Vector3(2.5f, -0.2f, sz * 0.42f), new Vector3(0.08f, 1.2f, 0.08f), matSteel, door.transform, false);
        }
        var sd = door.AddComponent<SlidingDoor>();
        sd.player = playerTf; sd.openOffset = new Vector3(6, 0, 0);
    }

    static void MakePickup(string name, Vector3 pos, Material mat, PickupType type, int amount, Transform parent)
    {
        var g = Prim(PrimitiveType.Cube, name, pos, new Vector3(0.5f, 0.35f, 0.4f), mat, parent);
        var bc = g.GetComponent<BoxCollider>(); bc.isTrigger = true; bc.size = new Vector3(2.2f, 2.5f, 2.2f);
        var p = g.AddComponent<Pickup>(); p.type = type; p.amount = amount;
    }

    // ------------------------------------------------------------ project settings
    static void AddToBuildSettings()
    {
        var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (!list.Exists(s => s.path == ScenePath)) list.Add(new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = list.ToArray();
    }

    // Our scripts use the classic Input API; Unity 6 templates may default to the new Input System only.
    static bool EnsureLegacyInput()
    {
        try
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (assets == null || assets.Length == 0) return false;
            var so = new SerializedObject(assets[0]);
            var p = so.FindProperty("activeInputHandler");
            if (p != null && p.intValue == 1)
            {
                p.intValue = 2;   // 0 = old, 1 = new, 2 = both
                so.ApplyModifiedPropertiesWithoutUndo();
                return true;
            }
        }
        catch (Exception e) { Debug.LogWarning("Could not change input setting: " + e.Message); }
        return false;
    }
}
