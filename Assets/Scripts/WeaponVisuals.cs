using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Makes the rifle look and feel finished. Added automatically to the camera by WeaponShooting, so it works
/// with the generated scene (no rebuild, no assets):
///  - real surface detail: parkerized steel with edge wear + bevelled edges + scratches, stippled polymer grip,
///    ribbed magazine, grained furniture, stitched tactical gloves, camo sleeves (all generated textures + normal maps)
///  - extra parts: tritium night-sight dots, takedown pins, receiver seam, M-LOK slots, selector marking
///  - barrel heat: the barrel glows red-hot during long bursts and cools down afterwards
///  - first-person feel: idle breathing, walking bob, sprint pose, mouse-look sway, strafe/jump inertia and
///    the rifle is pulled back + raised near walls so it never pokes through them
/// It works on top of WeaponUpgrades (the per-wave attachments keep working and are textured too).
/// </summary>
public class WeaponVisuals : MonoBehaviour
{
    [Header("Feel")]
    public float bobAmount = 1f;
    public float swayAmount = 1f;
    public bool wallAvoidance = true;

    [Header("Barrel heat")]
    public float heatPerShot = 0.06f;
    public float coolPerSecond = 0.22f;

    WeaponShooting w;
    CharacterController cc;
    Camera cam;
    Transform gun;

    // generated assets
    Texture2D metalT, metalN, metalRT, metalRN, steelT, steelN, steelRT, steelRN;
    Texture2D polyT, polyN, polyRT, polyRN, magT, magN, furnT, furnN, furnRT, furnRN, gloveT, gloveN, sleeveT, sleeveN;
    Material metalM, metalRoundM, steelM, steelRoundM, polyM, polyRoundM, magM, heatMat, gloveM, sleeveM;
    Material tritiumM, seamM, redM;
    bool assetsReady;

    // animation state
    float bobT, sprintBlend, wallBlend, heat;
    Vector2 lag;

    // ------------------------------------------------------------ setup
    IEnumerator Start()
    {
        w = GetComponent<WeaponShooting>();
        if (w == null) { enabled = false; yield break; }
        cc = GetComponentInParent<CharacterController>();
        cam = w.cam != null ? w.cam : GetComponent<Camera>();
        w.OnShot += HandleShot;

        yield return null;          // let WeaponUpgrades build the rifle parts first
        yield return null;
        gun = w.weaponModel;
        if (gun == null) yield break;

        yield return StartCoroutine(BuildAssets());   // one texture per frame: no loading hitch
        ApplyMaterials();
        AddDetails();
        assetsReady = true;
    }

    void OnDestroy()
    {
        if (w != null) w.OnShot -= HandleShot;
    }

    // ------------------------------------------------------------ textures
    IEnumerator BuildAssets()
    {
        VisualKit.BuildMaps(192, 192, (int x, int y, float u, float v, out Color c, out float h) => MetalPixel(192, x, y, u, v, 0.17f, true, out c, out h), 3.2f, out metalT, out metalN);
        yield return null;
        VisualKit.BuildMaps(192, 192, (int x, int y, float u, float v, out Color c, out float h) => MetalPixel(192, x, y, u, v, 0.17f, false, out c, out h), 1.2f, out metalRT, out metalRN);
        yield return null;
        VisualKit.BuildMaps(192, 192, (int x, int y, float u, float v, out Color c, out float h) => MetalPixel(192, x, y, u, v, 0.30f, true, out c, out h), 3.2f, out steelT, out steelN);
        yield return null;
        VisualKit.BuildMaps(192, 192, (int x, int y, float u, float v, out Color c, out float h) => MetalPixel(192, x, y, u, v, 0.30f, false, out c, out h), 1.2f, out steelRT, out steelRN);
        yield return null;
        VisualKit.BuildMaps(192, 192, (int x, int y, float u, float v, out Color c, out float h) => PolyPixel(192, x, y, u, v, true, false, out c, out h), 2.6f, out polyT, out polyN);
        yield return null;
        VisualKit.BuildMaps(192, 192, (int x, int y, float u, float v, out Color c, out float h) => PolyPixel(192, x, y, u, v, false, false, out c, out h), 2.6f, out polyRT, out polyRN);
        yield return null;
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) => PolyPixel(128, x, y, u, v, true, true, out c, out h), 2.6f, out magT, out magN);
        yield return null;
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) => FurniturePixel(128, x, y, u, v, true, out c, out h), 1.6f, out furnT, out furnN);
        yield return null;
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) => FurniturePixel(128, x, y, u, v, false, out c, out h), 1.6f, out furnRT, out furnRN);
        yield return null;
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) => GlovePixel(x, y, u, v, out c, out h), 1.8f, out gloveT, out gloveN);
        VisualKit.BuildMaps(128, 128, (int x, int y, float u, float v, out Color c, out float h) => SleevePixel(x, y, u, v, out c, out h), 1.8f, out sleeveT, out sleeveN);
        yield return null;

        metalM      = VisualKit.Make(Color.white, 0.5f, 0.65f, metalT, metalN, 1f);
        metalRoundM = VisualKit.Make(Color.white, 0.5f, 0.65f, metalRT, metalRN, 1f);
        steelM      = VisualKit.Make(Color.white, 0.55f, 0.75f, steelT, steelN, 1f);
        steelRoundM = VisualKit.Make(Color.white, 0.55f, 0.75f, steelRT, steelRN, 1f);
        polyM       = VisualKit.Make(Color.white, 0.25f, 0.05f, polyT, polyN, 1f);
        polyRoundM  = VisualKit.Make(Color.white, 0.25f, 0.05f, polyRT, polyRN, 1f);
        magM        = VisualKit.Make(Color.white, 0.25f, 0.05f, magT, magN, 1f);
        heatMat     = VisualKit.Make(Color.white, 0.5f, 0.65f, metalRT, metalRN, 1f);
        VisualKit.SetGlow(heatMat, Color.black, 1f);      // enables emission; the colour is driven by the heat
        gloveM      = VisualKit.Make(Color.white, 0.12f, 0f, gloveT, gloveN, 1f);
        sleeveM     = VisualKit.Make(Color.white, 0.08f, 0f, sleeveT, sleeveN, 1f);
        tritiumM    = VisualKit.Make(new Color(0.35f, 1f, 0.45f), 0.4f, 0f, null, null, 1f, 2.4f);
        seamM       = VisualKit.Make(new Color(0.02f, 0.02f, 0.025f), 0.2f, 0f);
        redM        = VisualKit.Make(new Color(0.9f, 0.1f, 0.05f), 0.3f, 0f);
    }

    // dark parkerized steel: grain, mottling, bare-metal edge wear, light scratches, bevelled edges in the normal map
    static void MetalPixel(int n, int x, int y, float u, float v, float baseG, bool edges, out Color c, out float h)
    {
        float edge = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(y, n - 1 - y));
        float grain = VisualKit.Hash(x, y, 5);
        float mott = VisualKit.Fbm(u * 6f, v * 6f, 3, 11);
        float g = baseG + 0.05f * (mott - 0.5f) + 0.025f * (grain - 0.5f);
        float wearMask = VisualKit.Smooth(0.50f, 0.72f, VisualKit.Fbm(u * 10f + 3f, v * 10f, 3, 13));
        float edgeW = edges ? (1f - VisualKit.Smooth(0f, 6f, edge)) * wearMask : 0f;
        float scratch = VisualKit.Smooth(0.80f, 0.86f, VisualKit.VNoise(u * 3f, v * 90f, 19)) * (0.4f + 0.6f * wearMask);
        g = Mathf.Lerp(g, 0.62f, edgeW) + scratch * 0.16f;
        c = new Color(g, g, g * 1.04f, 1f);
        h = grain * 0.06f + (edges ? VisualKit.Smooth(0f, 5f, edge) * 0.6f : 0.6f) - scratch * 0.05f;
    }

    // matte polymer: stippled grip texture, optional magazine ribs, slightly worn edges
    static void PolyPixel(int n, int x, int y, float u, float v, bool edges, bool ribs, out Color c, out float h)
    {
        float edge = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(y, n - 1 - y));
        float dx = (x % 4) - 1.5f, dy = (y % 4) - 1.5f;
        float dot = 1f - VisualKit.Smooth(0.6f, 1.7f, Mathf.Sqrt(dx * dx + dy * dy));
        float grain = VisualKit.Hash(x, y, 7);
        float mott = VisualKit.Fbm(u * 5f, v * 5f, 2, 23);
        float g = 0.095f + 0.03f * (mott - 0.5f) + 0.015f * (grain - 0.5f) - 0.02f * dot;
        float edgeW = edges ? (1f - VisualKit.Smooth(0f, 3f, edge)) * VisualKit.Smooth(0.55f, 0.75f, VisualKit.Fbm(u * 9f, v * 9f, 3, 29)) : 0f;
        g = Mathf.Lerp(g, 0.22f, edgeW * 0.8f);
        h = dot * 0.5f + (edges ? VisualKit.Smooth(0f, 3f, edge) * 0.3f : 0.3f);
        if (ribs)
        {
            float rib = 0.5f + 0.5f * Mathf.Sin(y * 0.55f);
            h += rib * 0.6f;
            g *= 0.85f + 0.3f * rib;
        }
        c = new Color(g, g, g * 1.05f, 1f);
    }

    // light grained furniture (multiplied by the tan / dark accent colour WeaponUpgrades puts on it)
    static void FurniturePixel(int n, int x, int y, float u, float v, bool edges, out Color c, out float h)
    {
        float edge = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(y, n - 1 - y));
        float streak = VisualKit.Fbm(u * 45f, v * 4f, 3, 31);
        float scuff = VisualKit.Smooth(0.68f, 0.78f, VisualKit.Fbm(u * 8f, v * 8f, 3, 37));
        float g = 0.84f + 0.1f * (streak - 0.5f) - 0.22f * scuff;
        if (edges) g = Mathf.Lerp(g, 1f, (1f - VisualKit.Smooth(0f, 4f, edge)) * 0.8f);
        c = new Color(g, g, g, 1f);
        h = streak * 0.3f + (edges ? VisualKit.Smooth(0f, 4f, edge) * 0.4f : 0.4f);
    }

    static void GlovePixel(int x, int y, float u, float v, out Color c, out float h)
    {
        float weave = 0.5f + 0.5f * Mathf.Sin(x * 1.5f) * Mathf.Sin(y * 1.5f);
        float mott = VisualKit.Fbm(u * 6f, v * 6f, 3, 53);
        float g = 0.10f + 0.03f * weave + 0.05f * (mott - 0.4f);
        float seam = (y % 32 < 2) ? 0.05f : 0f;             // stitching lines
        g = Mathf.Max(0.02f, g - seam);
        c = new Color(g, g, g * 1.08f, 1f);
        h = weave * 0.3f - seam * 6f;
    }

    static void SleevePixel(int x, int y, float u, float v, out Color c, out float h)
    {
        float weave = 0.5f + 0.5f * Mathf.Sin(x * 1.4f) * Mathf.Sin(y * 1.4f);
        float n1 = VisualKit.Fbm(u * 4f + 2f, v * 4f, 3, 41);
        float n2 = VisualKit.Fbm(u * 5f, v * 5f + 7f, 3, 43);
        Color col = new Color(0.27f, 0.30f, 0.19f);                                   // olive
        col = Color.Lerp(col, new Color(0.13f, 0.15f, 0.09f), VisualKit.Smooth(0.50f, 0.56f, n1));   // dark blotches
        col = Color.Lerp(col, new Color(0.42f, 0.37f, 0.26f), VisualKit.Smooth(0.58f, 0.64f, n2));   // tan blotches
        col *= (0.9f + 0.1f * weave) * (0.7f + 0.4f * VisualKit.Fbm(u * 3f, v * 3f, 3, 47));
        col.a = 1f;
        c = col;
        h = weave * 0.3f;
    }

    // ------------------------------------------------------------ apply textures to the rifle built by WeaponUpgrades
    static readonly HashSet<string> SteelNames = new HashSet<string>
        { "BarrelNut", "HandguardCap", "ForwardAssist", "DustCover", "Selector", "MagRelease", "BoltCatch", "BufferTube", "SlingMount" };
    static readonly HashSet<string> HeatNames = new HashSet<string> { "Barrel", "BarrelSleeve", "GasBlock", "MuzzleBrake" };

    static bool IsGlove(string n)
    {
        return n.StartsWith("RHand") || n.StartsWith("RFinger") || n.StartsWith("LHand") || n.StartsWith("LFinger") ||
               n == "LThumb" || n.EndsWith("Cuff");
    }

    static void ApplyTex(Material m, Texture2D t, Texture2D nrm)
    {
        if (m == null) return;
        m.mainTexture = t;
        if (nrm != null && m.HasProperty("_BumpMap"))
        {
            m.SetTexture("_BumpMap", nrm);
            m.EnableKeyword("_NORMALMAP");
            if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1f);
        }
    }

    void ApplyMaterials()
    {
        Material metalRef = null, polyRef = null;
        Transform rec = gun.Find("Receiver"), rail = gun.Find("TopRail");
        if (rec != null && rec.GetComponent<Renderer>() != null) metalRef = rec.GetComponent<Renderer>().sharedMaterial;
        if (rail != null && rail.GetComponent<Renderer>() != null) polyRef = rail.GetComponent<Renderer>().sharedMaterial;

        foreach (Renderer r in gun.GetComponentsInChildren<Renderer>(true))
        {
            string n = r.gameObject.name;
            if (n.StartsWith("WV_")) continue;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            bool round = mf != null && mf.sharedMesh != null && mf.sharedMesh.name != "Cube";

            if (n == "Magazine") r.sharedMaterial = magM;
            else if (HeatNames.Contains(n)) r.sharedMaterial = heatMat;
            else if (IsGlove(n)) r.sharedMaterial = gloveM;
            else if (n.EndsWith("Forearm")) r.sharedMaterial = sleeveM;
            else if (n == "Stock") ApplyTex(r.material, furnT, furnN);                 // r.material = this part's own copy,
            else if (n == "HandguardRound") ApplyTex(r.material, furnRT, furnRN);      // WeaponUpgrades recolours it per tier
            else if (SteelNames.Contains(n)) r.sharedMaterial = round ? steelRoundM : steelM;
            else if (metalRef != null && r.sharedMaterial == metalRef) r.sharedMaterial = round ? metalRoundM : metalM;
            else if (polyRef != null && r.sharedMaterial == polyRef) r.sharedMaterial = round ? polyRoundM : polyM;
        }
    }

    GameObject D(PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat, Vector3 euler = default(Vector3))
    {
        return VisualKit.Part(type, "WV_" + name, gun, pos, scale, mat, euler, false);
    }

    // extra small parts that make the rifle read as a real, finished weapon
    void AddDetails()
    {
        // tritium night-sight dots (glow green, visible from behind the rifle)
        D(PrimitiveType.Sphere, "FrontDot", new Vector3(0f, 0.082f, 0.7275f), new Vector3(0.0075f, 0.0075f, 0.004f), tritiumM);
        D(PrimitiveType.Sphere, "RearDotL", new Vector3(-0.009f, 0.082f, -0.1105f), new Vector3(0.0065f, 0.0065f, 0.003f), tritiumM);
        D(PrimitiveType.Sphere, "RearDotR", new Vector3(0.009f, 0.082f, -0.1105f), new Vector3(0.0065f, 0.0065f, 0.003f), tritiumM);

        // upper / lower receiver seam and the two push pins
        D(PrimitiveType.Cube, "Seam", new Vector3(0f, -0.018f, 0f), new Vector3(0.0765f, 0.0022f, 0.42f), seamM);
        D(PrimitiveType.Cylinder, "PinRear", new Vector3(0f, -0.025f, -0.185f), new Vector3(0.013f, 0.0398f, 0.013f), steelRoundM, new Vector3(0f, 0f, 90f));
        D(PrimitiveType.Cylinder, "PinFront", new Vector3(0f, -0.03f, 0.175f), new Vector3(0.013f, 0.0398f, 0.013f), steelRoundM, new Vector3(0f, 0f, 90f));

        // M-LOK slots under the handguard
        for (int i = 0; i < 4; i++)
            D(PrimitiveType.Cube, "Mlok" + i, new Vector3(0f, -0.0485f, 0.30f + i * 0.06f), new Vector3(0.016f, 0.004f, 0.04f), seamM);

        // red mark next to the fire-selector
        D(PrimitiveType.Cube, "SelectorMark", new Vector3(-0.0437f, -0.012f, -0.1f), new Vector3(0.002f, 0.006f, 0.012f), redM);
    }

    // ------------------------------------------------------------ per frame
    void HandleShot()
    {
        heat = Mathf.Min(1f, heat + heatPerShot);
    }

    void Update()
    {
        if (w == null) return;
        GameManager gm = GameManager.Instance;
        bool active = gm == null || gm.IsActive;
        float dt = Time.deltaTime;

        UpdateSway(active, dt);

        // barrel heat -> emission on the barrel parts
        heat = Mathf.Max(0f, heat - coolPerSecond * dt);
        if (assetsReady && heatMat != null)
            VisualKit.SetEmission(heatMat, new Color(1f, 0.28f, 0.05f), Mathf.Max(0f, heat - 0.15f) * 2.2f);
    }

    void UpdateSway(bool active, float dt)
    {
        Vector3 vel = cc != null ? cc.velocity : Vector3.zero;
        bool grounded = cc == null || cc.isGrounded;
        float vy = grounded ? 0f : vel.y;
        vel.y = 0f;
        float speed = vel.magnitude;
        float move01 = Mathf.Clamp01(speed / 5f) * (grounded ? 1f : 0.2f);
        bool sprint = speed > 6.5f && grounded;

        if (active) bobT += dt * speed * 1.6f;

        Vector3 pos = Vector3.zero;
        float rx = 0f, ry = 0f, rz = 0f;

        // idle breathing
        pos.y += Mathf.Sin(Time.time * 1.6f) * 0.0022f;
        rx += Mathf.Sin(Time.time * 1.2f) * 0.35f;

        // walking bob (bigger while sprinting)
        float amp = move01 * (sprint ? 1.6f : 1f) * bobAmount;
        pos.x += Mathf.Sin(bobT) * 0.008f * amp;
        pos.y += (Mathf.Abs(Mathf.Sin(bobT)) - 0.5f) * 0.012f * amp;
        rz += Mathf.Sin(bobT) * 0.9f * amp;
        ry += Mathf.Cos(bobT) * 0.6f * amp;

        // sprint pose: rifle lowered and angled across the body
        sprintBlend = Mathf.MoveTowards(sprintBlend, (sprint && !w.IsReloading) ? 1f : 0f, dt * 5f);
        pos += sprintBlend * new Vector3(-0.04f, -0.05f, -0.03f);
        rx += sprintBlend * 12f;
        ry += sprintBlend * 14f;
        rz += sprintBlend * -8f;

        // mouse-look sway: the rifle lags a little behind the view
        Vector2 look = Vector2.zero;
        float strafe = 0f;
        if (active)
        {
            look = new Vector2(Mathf.Clamp(Input.GetAxis("Mouse X"), -3f, 3f), Mathf.Clamp(Input.GetAxis("Mouse Y"), -3f, 3f));
            strafe = Input.GetAxisRaw("Horizontal");
        }
        lag = Vector2.Lerp(lag, look, dt * 14f);
        ry -= lag.x * 1.6f * swayAmount;
        rx += lag.y * 1.4f * swayAmount;
        pos.x -= lag.x * 0.004f * swayAmount;
        pos.y -= lag.y * 0.003f * swayAmount;

        // strafe tilt and jump / landing inertia
        rz -= strafe * 1.6f * move01;
        pos.y -= Mathf.Clamp(vy * 0.003f, -0.025f, 0.025f);

        // near a wall: pull the rifle back and raise the muzzle so it does not clip through
        float wallTarget = 0f;
        if (wallAvoidance && cam != null)
        {
            RaycastHit hit;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out hit, 1.6f, ~0, QueryTriggerInteraction.Ignore))
                wallTarget = Mathf.Clamp01((1.6f - hit.distance) / 0.7f);
        }
        wallBlend = Mathf.Lerp(wallBlend, wallTarget, dt * 12f);
        pos.z -= wallBlend * 0.55f;
        pos.y += wallBlend * 0.03f;
        rx -= wallBlend * 32f;

        w.SwayOffset = pos;                                   // WeaponShooting eases the gun towards these every frame
        w.SwayRotation = Quaternion.Euler(rx, ry, rz);
    }
}
