using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Weapon quality + a weapon upgrade for every wave. Added automatically to the camera by WeaponShooting,
/// so it works with the generated scene without any setup.
///
/// Quality (always on): detailed gun model (charging handle, ejection port, trigger guard, rail slots, vents),
///   muzzle-flash model, ejected shell casings, magazine-drop reload animation, synthesized gunshot / reload sounds.
/// Upgrades: when wave N starts the rifle becomes Mk N. Each Mk raises damage, fire rate, magazine, reload speed,
///   accuracy, recoil control and headshot bonus, refills ammo, and adds a visible attachment:
///   Mk II extended magazine, Mk III red-dot optic, Mk IV compensator + laser sight, Mk V energy core (pierces a zombie).
/// Everything is built from primitives at runtime (no prefabs, no assets).
/// </summary>
public class WeaponUpgrades : MonoBehaviour
{
    [Header("Upgrade rewards")]
    public int reserveAmmoBonus = 60;     // extra reserve ammo with every upgrade (magazine is refilled too)
    public float bannerSeconds = 5f;      // how long the HUD shows the upgrade panel

    // ---- read by GameHUD
    public int Level { get; private set; }
    public int MaxLevel => Tiers.Length;
    public string WeaponName { get; private set; } = "M4 CARBINE  Mk I";
    public string UpgradeTitle { get; private set; } = "";
    public List<string> UpgradeLines { get; } = new List<string>();
    public float BannerUntil { get; private set; }       // Time.unscaledTime

    // ------------------------------------------------------------ upgrade table (multipliers of the base stats)
    struct Tier
    {
        public string name, feature;
        public float dmg, rate, reload, spread, kick, range, hsAdd, tracerW, flashInt;
        public int magAdd, pierce;
        public Color tracer, flash, accent;   // accent alpha 0 = keep the original wood/tan colour
    }

    static readonly Tier[] Tiers =
    {
        new Tier { name = "M4 CARBINE  Mk I",    feature = "Standard issue",
                   dmg = 1.00f, rate = 1.00f, reload = 1.00f, spread = 1.00f, kick = 1.00f, range = 1.0f, hsAdd = 0f,   magAdd = 0,  pierce = 0,
                   tracer = new Color(1f, 0.9f, 0.5f),   tracerW = 0.015f, flash = new Color(1f, 0.6f, 0.2f),   flashInt = 3f,   accent = new Color(0, 0, 0, 0) },
        new Tier { name = "M4 CARBINE  Mk II",   feature = "Extended magazine, hardened rounds",
                   dmg = 1.15f, rate = 1.05f, reload = 0.90f, spread = 1.00f, kick = 1.00f, range = 1.0f, hsAdd = 0f,   magAdd = 10, pierce = 0,
                   tracer = new Color(1f, 0.9f, 0.5f),   tracerW = 0.016f, flash = new Color(1f, 0.65f, 0.2f),  flashInt = 3.5f, accent = new Color(0, 0, 0, 0) },
        new Tier { name = "M4 CARBINE  Mk III",  feature = "Red-dot optic, tuned barrel",
                   dmg = 1.30f, rate = 1.12f, reload = 0.85f, spread = 0.75f, kick = 0.85f, range = 1.2f, hsAdd = 0.25f, magAdd = 10, pierce = 0,
                   tracer = new Color(1f, 0.8f, 0.3f),   tracerW = 0.018f, flash = new Color(1f, 0.7f, 0.25f),  flashInt = 4f,   accent = new Color(0.22f, 0.23f, 0.21f, 1) },
        new Tier { name = "M4 CARBINE  Mk IV",   feature = "Compensator + laser sight",
                   dmg = 1.50f, rate = 1.20f, reload = 0.80f, spread = 0.60f, kick = 0.65f, range = 1.4f, hsAdd = 0.5f,  magAdd = 20, pierce = 0,
                   tracer = new Color(1f, 0.55f, 0.15f), tracerW = 0.020f, flash = new Color(1f, 0.55f, 0.15f), flashInt = 4.5f, accent = new Color(0.22f, 0.23f, 0.21f, 1) },
        new Tier { name = "M4 CARBINE  Mk V  ELITE", feature = "Energy core: bullets pierce a zombie",
                   dmg = 1.80f, rate = 1.30f, reload = 0.70f, spread = 0.50f, kick = 0.50f, range = 1.6f, hsAdd = 1.0f,  magAdd = 30, pierce = 1,
                   tracer = new Color(0.4f, 0.9f, 1f),   tracerW = 0.030f, flash = new Color(0.4f, 0.85f, 1f),  flashInt = 5f,   accent = new Color(0.85f, 0.65f, 0.15f, 1) },
    };

    // ------------------------------------------------------------ state
    WeaponShooting w;
    Transform gun;
    int lastWave;
    float bDmg, bRate, bReload, bSpread, bPerShot, bMax, bKick, bHs, bRange;
    int bMag;

    // visuals
    Material baseMat, darkMat, metalMat, brassMat, glowMat, laserMat, lensMat, gloveMat, sleeveMat, steelMat;
    Transform magT;
    Vector3 magBasePos, magBaseScale, magRest;
    Renderer handguardR, stockR;
    GameObject prongs, optic, compensator, laserDevice, strips, rings, flashRoot;
    Transform laserDot;
    Material laserDotMat;
    float flashUntil;

    // audio
    AudioClip shotClip, reloadClip, upgradeClip;
    bool ownShotClip, ownReloadClip;

    // ------------------------------------------------------------ setup
    void Start()
    {
        w = GetComponent<WeaponShooting>();
        if (w == null) { enabled = false; return; }

        bDmg = w.damage; bRate = w.fireRate; bReload = w.reloadTime;
        bSpread = w.baseSpread; bPerShot = w.spreadPerShot; bMax = w.maxSpread;
        bKick = w.cameraKick; bHs = w.headshotMultiplier; bRange = w.range; bMag = w.magazineSize;

        gun = w.weaponModel;
        SetupAudio();
        SetupVisuals();

        w.OnShot += HandleShot;

        ApplyLevel(1, false);
    }

    void OnDestroy()
    {
        if (w != null) { w.OnShot -= HandleShot; }
        if (laserDot != null) Destroy(laserDot.gameObject);
    }

    void SetupAudio()
    {
        if (w.audioSource == null)
        {
            w.audioSource = gameObject.AddComponent<AudioSource>();
            w.audioSource.playOnAwake = false;
        }
        if (w.shotClip == null) { ownShotClip = true; }
        if (w.reloadClip == null) { ownReloadClip = true; w.reloadClip = MakeReloadClip(); }
        upgradeClip = MakeUpgradeClip();
    }

    void SetupVisuals()
    {
        if (gun == null) return;
        Transform poly = gun.Find("TopRail");
        Transform metal = gun.Find("Receiver");
        Renderer polyR = poly != null ? poly.GetComponent<Renderer>() : null;
        Renderer metalR = metal != null ? metal.GetComponent<Renderer>() : null;
        if (polyR == null) return;     // unknown gun model: stats still upgrade, visuals are skipped

        baseMat = polyR.sharedMaterial;
        darkMat = polyR.sharedMaterial;
        metalMat = metalR != null ? metalR.sharedMaterial : baseMat;
        brassMat = MakeMat(new Color(0.85f, 0.62f, 0.2f), 0f);
        glowMat = MakeMat(Color.cyan, 2.5f);
        laserMat = MakeMat(new Color(1f, 0.1f, 0.05f), 3f);
        lensMat = MakeMat(new Color(0.15f, 0.55f, 0.65f), 0.6f);
        gloveMat = Matte(MakeMat(new Color(0.09f, 0.09f, 0.1f), 0f), 0.15f);
        sleeveMat = Matte(MakeMat(new Color(0.16f, 0.19f, 0.13f), 0f), 0.1f);
        steelMat = MakeMat(new Color(0.32f, 0.33f, 0.36f), 0f);
        Shine(steelMat, 0.75f, 0.9f);

        Transform mag = gun.Find("Magazine");
        if (mag != null) { magT = mag; magBasePos = mag.localPosition; magBaseScale = mag.localScale; magRest = magBasePos; }
        Transform hg = gun.Find("Handguard"), st = gun.Find("Stock");
        if (hg != null) handguardR = hg.GetComponent<Renderer>();
        if (st != null) stockR = st.GetComponent<Renderer>();
        if (handguardR != null) handguardR.material = new Material(handguardR.sharedMaterial);
        if (stockR != null) stockR.material = new Material(stockR.sharedMaterial);

        BuildDetails();
        BuildAttachments();
    }

    // Permanent detail parts that make the base rifle look like a real weapon
    void BuildDetails()
    {
        Transform g = gun;
        Part(PrimitiveType.Cube, "ChargingHandle", new Vector3(0, 0.066f, -0.175f), new Vector3(0.032f, 0.016f, 0.045f), metalMat, g);
        Part(PrimitiveType.Cube, "EjectionPort", new Vector3(0.0385f, 0.012f, 0.03f), new Vector3(0.004f, 0.03f, 0.075f), darkMat, g);
        Part(PrimitiveType.Cube, "TriggerGuard", new Vector3(0, -0.088f, -0.012f), new Vector3(0.01f, 0.008f, 0.105f), metalMat, g);
        Part(PrimitiveType.Cube, "TriggerGuardFront", new Vector3(0, -0.07f, 0.04f), new Vector3(0.01f, 0.036f, 0.008f), metalMat, g);
        Part(PrimitiveType.Cube, "Trigger", new Vector3(0, -0.066f, -0.028f), new Vector3(0.008f, 0.026f, 0.01f), darkMat, g);
        Part(PrimitiveType.Cube, "GasBlock", new Vector3(0, 0.032f, 0.62f), new Vector3(0.024f, 0.03f, 0.04f), metalMat, g);
        Part(PrimitiveType.Cube, "MagWell", new Vector3(0, -0.058f, 0.08f), new Vector3(0.07f, 0.018f, 0.11f), metalMat, g);
        for (int i = 0; i < 5; i++)    // picatinny slots along the top of the handguard
            Part(PrimitiveType.Cube, "RailSlot" + i, new Vector3(0, 0.047f, 0.27f + i * 0.05f), new Vector3(0.05f, 0.008f, 0.014f), darkMat, g);
        for (int i = 0; i < 4; i++)    // vents on both sides of the handguard
        {
            float z = 0.29f + i * 0.06f;
            Part(PrimitiveType.Cube, "VentL" + i, new Vector3(-0.0435f, -0.012f, z), new Vector3(0.004f, 0.022f, 0.024f), darkMat, g);
            Part(PrimitiveType.Cube, "VentR" + i, new Vector3(0.0435f, -0.012f, z), new Vector3(0.004f, 0.022f, 0.024f), darkMat, g);
        }

        // ---- shape refinements: round handguard replaces the square one, plus rings, sights and small controls
        if (handguardR != null)
        {
            GameObject round = Part(PrimitiveType.Cylinder, "HandguardRound", new Vector3(0, -0.005f, 0.38f), new Vector3(0.088f, 0.15f, 0.088f), handguardR.sharedMaterial, g, 90f);
            Renderer rr = round.GetComponent<Renderer>();
            rr.material = new Material(handguardR.sharedMaterial);
            handguardR.enabled = false;      // hide the original square block
            handguardR = rr;                 // upgrade tinting now targets the round one
        }
        Part(PrimitiveType.Cylinder, "BarrelNut", new Vector3(0, 0.0f, 0.232f), new Vector3(0.064f, 0.01f, 0.064f), steelMat, g, 90f);
        Part(PrimitiveType.Cylinder, "HandguardCap", new Vector3(0, -0.005f, 0.536f), new Vector3(0.07f, 0.008f, 0.07f), darkMat, g, 90f);
        Part(PrimitiveType.Cylinder, "BarrelSleeve", new Vector3(0, 0.01f, 0.58f), new Vector3(0.034f, 0.025f, 0.034f), steelMat, g, 90f);
        Part(PrimitiveType.Cube, "ForwardAssist", new Vector3(0.042f, 0.022f, -0.06f), new Vector3(0.014f, 0.022f, 0.05f), metalMat, g);
        Part(PrimitiveType.Cube, "DustCover", new Vector3(0.0395f, 0.025f, 0.04f), new Vector3(0.003f, 0.03f, 0.12f), steelMat, g);
        Part(PrimitiveType.Cube, "Selector", new Vector3(-0.0405f, -0.012f, -0.1f), new Vector3(0.006f, 0.014f, 0.022f), steelMat, g);
        Part(PrimitiveType.Cube, "MagRelease", new Vector3(0.0405f, -0.036f, 0.04f), new Vector3(0.006f, 0.016f, 0.016f), steelMat, g);
        Part(PrimitiveType.Cube, "BoltCatch", new Vector3(-0.0405f, -0.02f, 0.02f), new Vector3(0.006f, 0.012f, 0.03f), steelMat, g);
        Part(PrimitiveType.Cube, "CheekRest", new Vector3(0, 0.047f, -0.33f), new Vector3(0.05f, 0.03f, 0.15f), darkMat, g);
        Part(PrimitiveType.Cylinder, "BufferTube", new Vector3(0, 0.005f, -0.26f), new Vector3(0.036f, 0.06f, 0.036f), steelMat, g, 90f);
        Part(PrimitiveType.Cube, "GripBackstrap", new Vector3(0, -0.185f, -0.138f), new Vector3(0.05f, 0.035f, 0.018f), darkMat, g, 18f);
        Part(PrimitiveType.Cube, "SightEarL", new Vector3(-0.011f, 0.072f, 0.72f), new Vector3(0.004f, 0.045f, 0.014f), darkMat, g);
        Part(PrimitiveType.Cube, "SightEarR", new Vector3(0.011f, 0.072f, 0.72f), new Vector3(0.004f, 0.045f, 0.014f), darkMat, g);
        Part(PrimitiveType.Cube, "RearEarL", new Vector3(-0.014f, 0.078f, -0.1f), new Vector3(0.005f, 0.045f, 0.022f), darkMat, g);
        Part(PrimitiveType.Cube, "RearEarR", new Vector3(0.014f, 0.078f, -0.1f), new Vector3(0.005f, 0.045f, 0.022f), darkMat, g);
        Part(PrimitiveType.Cube, "SlingMount", new Vector3(0, -0.05f, -0.46f), new Vector3(0.018f, 0.03f, 0.012f), steelMat, g);

        // flash hider prongs (hidden once the Mk IV compensator is fitted)
        prongs = new GameObject("FlashHiderProngs");
        prongs.transform.SetParent(g, false);
        for (int i = 0; i < 4; i++)
        {
            float a = i * 90f * Mathf.Deg2Rad;
            Part(PrimitiveType.Cube, "Prong" + i, new Vector3(Mathf.Cos(a) * 0.022f, 0.01f + Mathf.Sin(a) * 0.022f, 0.855f), new Vector3(0.008f, 0.008f, 0.06f), darkMat, prongs.transform);
        }

        // ---- gloved hands + sleeves (right hand on the pistol grip, left hand under the handguard)
        Part(PrimitiveType.Cube, "RHandPalm", new Vector3(0.004f, -0.142f, -0.105f), new Vector3(0.078f, 0.1f, 0.085f), gloveMat, g, Quaternion.Euler(18f, 0f, 0f));
        Part(PrimitiveType.Cube, "RHandThumb", new Vector3(-0.043f, -0.085f, -0.085f), new Vector3(0.02f, 0.022f, 0.085f), gloveMat, g);
        for (int i = 0; i < 3; i++)   // fingers wrapped round the front of the grip
            Part(PrimitiveType.Cube, "RFinger" + i, new Vector3(0.004f, -0.115f - i * 0.03f, -0.045f), new Vector3(0.07f, 0.024f, 0.03f), gloveMat, g, 18f);
        Part(PrimitiveType.Cube, "RForearm", new Vector3(0.038f, -0.224f, -0.278f), new Vector3(0.075f, 0.075f, 0.4f), sleeveMat, g, Quaternion.Euler(-25f, -12f, 0f));
        Part(PrimitiveType.Cube, "RCuff", new Vector3(0.022f, -0.185f, -0.2f), new Vector3(0.082f, 0.082f, 0.04f), gloveMat, g, Quaternion.Euler(-25f, -12f, 0f));

        Part(PrimitiveType.Cube, "LHandPalm", new Vector3(-0.012f, -0.062f, 0.4f), new Vector3(0.085f, 0.05f, 0.13f), gloveMat, g, Quaternion.Euler(-8f, 0f, 0f));
        for (int i = 0; i < 4; i++)   // fingers curl round the right side of the handguard
            Part(PrimitiveType.Cube, "LFinger" + i, new Vector3(0.05f, -0.03f, 0.345f + i * 0.03f), new Vector3(0.022f, 0.05f, 0.022f), gloveMat, g);
        Part(PrimitiveType.Cube, "LThumb", new Vector3(-0.052f, 0.01f, 0.4f), new Vector3(0.022f, 0.02f, 0.085f), gloveMat, g);
        Part(PrimitiveType.Cube, "LForearm", new Vector3(-0.116f, -0.128f, 0.252f), new Vector3(0.075f, 0.075f, 0.4f), sleeveMat, g, Quaternion.Euler(-20f, 38f, 0f));
        Part(PrimitiveType.Cube, "LCuff", new Vector3(-0.06f, -0.095f, 0.34f), new Vector3(0.082f, 0.082f, 0.04f), gloveMat, g, Quaternion.Euler(-20f, 38f, 0f));

        // muzzle-flash model (shown for a few frames per shot)
        flashRoot = new GameObject("MuzzleFlashModel");
        flashRoot.transform.SetParent(g, false);
        flashRoot.transform.localPosition = new Vector3(0, 0.01f, 0.86f);
        Part(PrimitiveType.Cube, "FlashH", Vector3.zero, new Vector3(0.12f, 0.012f, 0.012f), glowMat, flashRoot.transform);
        Part(PrimitiveType.Cube, "FlashV", Vector3.zero, new Vector3(0.012f, 0.12f, 0.012f), glowMat, flashRoot.transform);
        Part(PrimitiveType.Cube, "FlashF", new Vector3(0, 0, 0.05f), new Vector3(0.02f, 0.02f, 0.16f), glowMat, flashRoot.transform);
        Part(PrimitiveType.Cube, "FlashD1", Vector3.zero, new Vector3(0.09f, 0.01f, 0.01f), glowMat, flashRoot.transform, Quaternion.Euler(0f, 0f, 45f));
        Part(PrimitiveType.Cube, "FlashD2", Vector3.zero, new Vector3(0.09f, 0.01f, 0.01f), glowMat, flashRoot.transform, Quaternion.Euler(0f, 0f, -45f));
        Part(PrimitiveType.Sphere, "FlashCore", new Vector3(0, 0, 0.01f), new Vector3(0.05f, 0.05f, 0.05f), glowMat, flashRoot.transform);
        flashRoot.SetActive(false);
    }

    // Attachments are created once and switched on by level
    void BuildAttachments()
    {
        Transform g = gun;

        // Mk III: red-dot optic
        optic = new GameObject("RedDotOptic");
        optic.transform.SetParent(g, false);
        optic.transform.localPosition = new Vector3(0, 0.083f, 0.03f);
        Transform o = optic.transform;
        Part(PrimitiveType.Cube, "Base", Vector3.zero, new Vector3(0.045f, 0.014f, 0.09f), metalMat, o);
        Part(PrimitiveType.Cube, "WallL", new Vector3(-0.022f, 0.027f, 0), new Vector3(0.006f, 0.04f, 0.07f), darkMat, o);
        Part(PrimitiveType.Cube, "WallR", new Vector3(0.022f, 0.027f, 0), new Vector3(0.006f, 0.04f, 0.07f), darkMat, o);
        Part(PrimitiveType.Cube, "Hood", new Vector3(0, 0.05f, 0), new Vector3(0.05f, 0.008f, 0.075f), darkMat, o);
        Part(PrimitiveType.Cube, "Lens", new Vector3(0, 0.027f, -0.036f), new Vector3(0.036f, 0.03f, 0.003f), lensMat, o);
        Part(PrimitiveType.Cube, "Dot", new Vector3(0, 0.03f, -0.0385f), new Vector3(0.006f, 0.006f, 0.002f), laserMat, o);
        optic.SetActive(false);

        // Mk IV: compensator on the barrel + laser device on the handguard
        compensator = new GameObject("Compensator");
        compensator.transform.SetParent(g, false);
        Part(PrimitiveType.Cylinder, "Body", new Vector3(0, 0.01f, 0.93f), new Vector3(0.05f, 0.1f, 0.05f), metalMat, compensator.transform, 90f);
        Part(PrimitiveType.Cylinder, "Ring", new Vector3(0, 0.01f, 1.02f), new Vector3(0.056f, 0.008f, 0.056f), darkMat, compensator.transform, 90f);
        compensator.SetActive(false);

        laserDevice = new GameObject("LaserSight");
        laserDevice.transform.SetParent(g, false);
        Part(PrimitiveType.Cube, "Housing", new Vector3(0.052f, -0.012f, 0.44f), new Vector3(0.022f, 0.022f, 0.07f), darkMat, laserDevice.transform);
        Part(PrimitiveType.Cube, "Emitter", new Vector3(0.052f, -0.012f, 0.477f), new Vector3(0.01f, 0.01f, 0.006f), laserMat, laserDevice.transform);
        laserDevice.SetActive(false);

        GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        dot.name = "LaserDot";
        Collider dc = dot.GetComponent<Collider>(); if (dc != null) Destroy(dc);
        Renderer dr = dot.GetComponent<Renderer>();
        dr.sharedMaterial = laserMat;
        dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laserDot = dot.transform;
        dot.SetActive(false);

        // Mk IV / V: glowing strips on the handguard; Mk V: energy rings on the barrel
        strips = new GameObject("EnergyStrips");
        strips.transform.SetParent(g, false);
        Part(PrimitiveType.Cube, "StripL", new Vector3(-0.0425f, 0.018f, 0.38f), new Vector3(0.004f, 0.01f, 0.22f), glowMat, strips.transform);
        Part(PrimitiveType.Cube, "StripR", new Vector3(0.0425f, 0.018f, 0.38f), new Vector3(0.004f, 0.01f, 0.22f), glowMat, strips.transform);
        strips.SetActive(false);

        rings = new GameObject("EnergyRings");
        rings.transform.SetParent(g, false);
        Part(PrimitiveType.Cylinder, "Ring1", new Vector3(0, 0.01f, 0.6f), new Vector3(0.036f, 0.007f, 0.036f), glowMat, rings.transform, 90f);
        Part(PrimitiveType.Cylinder, "Ring2", new Vector3(0, 0.01f, 0.67f), new Vector3(0.036f, 0.007f, 0.036f), glowMat, rings.transform, 90f);
        rings.SetActive(false);
    }

    // ------------------------------------------------------------ helpers
    GameObject Part(PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat, Transform parent, float rotX = 0f)
    {
        return Part(type, name, pos, scale, mat, parent, Quaternion.Euler(rotX, 0f, 0f));
    }

    GameObject Part(PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat, Transform parent, Quaternion rot)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        g.name = name;
        Collider c = g.GetComponent<Collider>();
        if (c != null) Destroy(c);
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = rot;
        g.transform.localScale = scale;
        Renderer r = g.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return g;
    }

    static Material Matte(Material m, float smooth) { Shine(m, smooth, 0f); return m; }

    static void Shine(Material m, float smooth, float metal)
    {
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
    }

    Material MakeMat(Color c, float glow)
    {
        var m = new Material(baseMat);
        m.color = c;
        if (glow > 0f)
        {
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", c * glow);
        }
        return m;
    }

    static void SetGlow(Material m, Color c, float k)
    {
        if (m == null) return;
        m.color = c;
        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", c * k);
    }

    // ------------------------------------------------------------ per-wave upgrade
    void Update()
    {
        GameManager gm = GameManager.Instance;
        if (gm != null && gm.Wave > 0 && gm.Wave != lastWave)
        {
            lastWave = gm.Wave;
            int target = Mathf.Clamp(gm.Wave, 1, Tiers.Length);
            while (Level < target) ApplyLevel(Level + 1, true);     // wave N -> Mk N
        }

        AnimateVisuals();
    }

    void ApplyLevel(int level, bool announce)
    {
        level = Mathf.Clamp(level, 1, Tiers.Length);
        Tier t = Tiers[level - 1];

        float oDmg = w.damage, oRate = w.fireRate, oReload = w.reloadTime, oSpread = w.baseSpread, oKick = w.cameraKick;
        int oMag = w.magazineSize;

        w.damage = bDmg * t.dmg;
        w.fireRate = bRate * t.rate;
        w.magazineSize = bMag + t.magAdd;
        w.reloadTime = bReload * t.reload;
        w.baseSpread = bSpread * t.spread;
        w.spreadPerShot = bPerShot * t.spread;
        w.maxSpread = bMax * t.spread;
        w.cameraKick = bKick * t.kick;
        w.headshotMultiplier = bHs + t.hsAdd;
        w.range = bRange * t.range;
        w.pierce = t.pierce;
        w.tracerColor = t.tracer;
        w.tracerWidth = t.tracerW;
        if (w.muzzleFlash != null) { w.muzzleFlash.color = t.flash; w.muzzleFlash.intensity = t.flashInt; }

        Level = level;
        WeaponName = t.name;
        UpdateVisuals(level, t);
        if (ownShotClip) w.shotClip = MakeShotClip(0.45f + 0.12f * level, 0.5f + 0.1f * level);

        if (!announce) return;

        w.RefillMagazine();
        w.AddAmmo(reserveAmmoBonus);

        UpgradeTitle = "WEAPON UPGRADED: " + t.name;
        UpgradeLines.Clear();
        UpgradeLines.Add(t.feature);
        AddLine(Seg("Damage", oDmg, w.damage, "0") + Seg("Fire rate", oRate, w.fireRate, "0.0", "/s"));
        AddLine(Seg("Magazine", oMag, w.magazineSize, "0") + Seg("Reload", oReload, w.reloadTime, "0.00", "s"));
        string acc = oSpread > 0.0001f && Mathf.Abs(oSpread / w.baseSpread - 1f) > 0.01f
            ? "Accuracy +" + Mathf.RoundToInt((oSpread / w.baseSpread - 1f) * 100f) + "%   " : "";
        string rec = oKick > 0.0001f && Mathf.Abs(w.cameraKick / oKick - 1f) > 0.01f
            ? "Recoil -" + Mathf.RoundToInt((1f - w.cameraKick / oKick) * 100f) + "%" : "";
        AddLine(acc + rec);
        UpgradeLines.Add("Ammo resupplied");
        BannerUntil = Time.unscaledTime + bannerSeconds;

        if (w.audioSource != null && upgradeClip != null) w.audioSource.PlayOneShot(upgradeClip, 0.9f);
    }

    void AddLine(string s) { s = s.Trim(); if (s.Length > 0) UpgradeLines.Add(s); }

    // "Damage 25 -> 29   " (empty when the stat did not change)
    static string Seg(string label, float before, float after, string fmt, string unit = "")
    {
        if (Mathf.Abs(before - after) < 0.0001f) return "";
        return label + " " + before.ToString(fmt) + unit + " -> " + after.ToString(fmt) + unit + "   ";
    }

    void UpdateVisuals(int level, Tier t)
    {
        if (gun == null || baseMat == null) return;

        // magazine grows with the magazine size
        if (magT != null)
        {
            float mul = 1f + (w.magazineSize - bMag) / (float)Mathf.Max(1, bMag) * 0.9f;
            magT.localScale = new Vector3(magBaseScale.x, magBaseScale.y * mul, magBaseScale.z);
            magRest = magBasePos + new Vector3(0f, -(mul - 1f) * magBaseScale.y * 0.5f, 0f);
        }

        if (optic != null) optic.SetActive(level >= 3);
        if (compensator != null) compensator.SetActive(level >= 4);
        if (prongs != null) prongs.SetActive(level < 4);
        if (laserDevice != null) laserDevice.SetActive(level >= 4);
        if (strips != null) strips.SetActive(level >= 4);
        if (rings != null) rings.SetActive(level >= 5);
        if (flashRoot != null) flashRoot.transform.localPosition = new Vector3(0, 0.01f, level >= 4 ? 1.08f : 0.86f);

        Color glow = level >= 5 ? new Color(0.2f, 0.9f, 1f) : new Color(1f, 0.5f, 0.1f);
        SetGlow(glowMat, glow, 3f);

        if (t.accent.a > 0f)
        {
            Tint(handguardR, t.accent, level >= 5);
            Tint(stockR, t.accent, level >= 5);
        }
    }

    static void Tint(Renderer r, Color c, bool shiny)
    {
        if (r == null) return;
        Material m = r.material;
        m.color = c;
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", shiny ? 0.8f : 0.2f);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", shiny ? 0.8f : 0.35f);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", shiny ? 0.8f : 0.35f);
    }

    // ------------------------------------------------------------ effects
    void HandleShot()
    {
        if (flashRoot != null)
        {
            flashUntil = Time.time + 0.045f;
            flashRoot.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 90f));
            flashRoot.transform.localScale = Vector3.one * Random.Range(0.8f, 1.3f) * (1f + 0.1f * (Level - 1));
            flashRoot.SetActive(true);
        }
        EjectCasing();
    }

    void EjectCasing()
    {
        if (gun == null || brassMat == null) return;
        GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Collider col = c.GetComponent<Collider>(); if (col != null) Destroy(col);
        c.transform.position = gun.TransformPoint(new Vector3(0.05f, 0.02f, 0.02f));
        c.transform.rotation = gun.rotation * Quaternion.Euler(Random.Range(0f, 360f), Random.Range(0f, 360f), 0f);
        c.transform.localScale = new Vector3(0.012f, 0.012f, 0.032f);
        Renderer r = c.GetComponent<Renderer>();
        r.sharedMaterial = brassMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var p = c.AddComponent<TempProjectile>();     // helper class from WeaponShooting.cs (moves under gravity, self-destroys)
        p.velocity = gun.right * Random.Range(1.5f, 2.6f) + gun.up * Random.Range(1f, 2f) - gun.forward * 0.3f;
        p.life = 0.5f;
    }

    void AnimateVisuals()
    {
        if (flashRoot != null && flashRoot.activeSelf && Time.time > flashUntil) flashRoot.SetActive(false);

        // reload: magazine drops out, a moment later slides back in
        if (magT != null)
        {
            float off = 0f;
            if (w.IsReloading)
            {
                float p = w.ReloadProgress;
                if (p < 0.3f) off = Mathf.Lerp(0f, 0.28f, p / 0.3f);
                else if (p < 0.55f) off = 0.28f;
                else if (p < 0.8f) off = Mathf.Lerp(0.28f, 0f, (p - 0.55f) / 0.25f);
            }
            magT.localPosition = magRest + new Vector3(0f, -off, 0f);
        }

        // laser dot shows where the (un-spread) bullet will land
        if (laserDot != null)
        {
            bool on = Level >= 4 && w.cam != null && GameManager.Instance != null && GameManager.Instance.IsActive;
            if (on && Physics.Raycast(w.cam.transform.position, w.cam.transform.forward, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore))
            {
                laserDot.position = hit.point + hit.normal * 0.01f;
                laserDot.localScale = Vector3.one * (0.02f + hit.distance * 0.004f);
                laserDot.gameObject.SetActive(true);
            }
            else laserDot.gameObject.SetActive(false);
        }
    }

    // ------------------------------------------------------------ synthesized sounds (no audio assets needed)
    const int Rate = 44100;

    static AudioClip MakeShotClip(float punch, float crack)
    {
        int n = (int)(Rate * 0.3f);
        float[] d = new float[n];
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float noise = Random.value * 2f - 1f;
            lp += (noise - lp) * 0.3f;                                   // low-passed noise = body of the bang
            float body = lp * Mathf.Exp(-t * 20f);
            float snap = noise * Mathf.Exp(-t * 100f) * crack;           // sharp crack at the start
            float thump = Mathf.Sin(2f * Mathf.PI * (60f + 100f * Mathf.Exp(-t * 35f)) * t) * Mathf.Exp(-t * 16f) * punch;
            d[i] = Mathf.Clamp((body * 0.9f + snap + thump) * 0.8f, -1f, 1f);
        }
        return Build("shot", d);
    }

    static AudioClip MakeReloadClip()
    {
        float[] d = new float[(int)(Rate * 1.5f)];
        AddClick(d, 0.25f, 0.9f, 260f);    // magazine out
        AddClick(d, 0.85f, 1.0f, 420f);    // magazine in
        AddClick(d, 1.2f, 0.8f, 700f);     // bolt
        return Build("reload", d);
    }

    static AudioClip MakeUpgradeClip()
    {
        float[] d = new float[(int)(Rate * 0.6f)];
        float[] notes = { 523f, 659f, 784f, 1047f };
        for (int k = 0; k < notes.Length; k++)
        {
            int start = (int)(k * 0.1f * Rate);
            for (int i = 0; start + i < d.Length && i < Rate * 0.25f; i++)
            {
                float t = (float)i / Rate;
                d[start + i] += Mathf.Sin(2f * Mathf.PI * notes[k] * t) * Mathf.Exp(-t * 9f) * 0.25f;
            }
        }
        return Build("upgrade", d);
    }

    static void AddClick(float[] d, float at, float amp, float freq)
    {
        int start = (int)(at * Rate), len = (int)(0.06f * Rate);
        for (int i = 0; i < len && start + i < d.Length; i++)
        {
            float t = (float)i / Rate;
            d[start + i] += (Random.value * 2f - 1f) * Mathf.Exp(-t * 110f) * amp * 0.5f
                          + Mathf.Sin(2f * Mathf.PI * freq * t) * Mathf.Exp(-t * 80f) * amp * 0.5f;
        }
    }

    static AudioClip Build(string name, float[] data)
    {
        AudioClip clip = AudioClip.Create(name, data.Length, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
