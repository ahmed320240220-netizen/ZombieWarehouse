using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Gore and impact feedback. Creates itself when the game starts (no scene setup needed) and listens to the game:
///  - every bullet that hits a zombie sprays blood (more for headshots and killing blows),
///  - flying droplets are stretched along their path and leave splats on whatever they hit (floor, walls, crates),
///  - flesh chunks fly off killed zombies and stay on the floor for a few seconds,
///  - a dead zombie leaves a pool of blood that slowly spreads under the body,
///  - splats are capped (oldest are removed first) so it never costs performance.
/// Other scripts can call BloodEffects.Burst(...) to add blood anywhere.
/// </summary>
public class BloodEffects : MonoBehaviour
{
    public static BloodEffects Instance { get; private set; }

    [Header("Limits")]
    public int maxSplats = 140;

    Material dropMat, splatMat, poolMat, fleshMat, boneMat;
    readonly Queue<GameObject> splats = new Queue<GameObject>();

    // ------------------------------------------------------------ bootstrap
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Instance != null) return;
        GameObject go = new GameObject("BloodEffects");
        go.AddComponent<BloodEffects>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        // build the zombie textures now (game start) instead of when the first zombie spawns
        ZombieVisuals.Prepare();

        dropMat  = VisualKit.Make(new Color(0.50f, 0.02f, 0.02f), 0.9f, 0f);
        splatMat = VisualKit.Make(new Color(0.28f, 0.015f, 0.015f), 0.85f, 0f);
        poolMat  = VisualKit.Make(new Color(0.20f, 0.01f, 0.01f), 0.95f, 0f);
        fleshMat = VisualKit.Make(new Color(0.40f, 0.06f, 0.05f), 0.5f, 0f);
        boneMat  = VisualKit.Make(new Color(0.80f, 0.76f, 0.62f), 0.3f, 0f);

        WeaponShooting.OnBulletHitZombie += HandleHit;
        ZombieAI.OnAnyZombieDied += HandleDeath;
        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        WeaponShooting.OnBulletHitZombie -= HandleHit;
        ZombieAI.OnAnyZombieDied -= HandleDeath;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
    }

    void HandleSceneLoaded(Scene s, LoadSceneMode mode)
    {
        splats.Clear();      // the old splats were scene objects and are gone with the scene
        ZombieVisuals.Prepare();   // rebuild shared textures if Unity unloaded them
    }

    // ------------------------------------------------------------ public API
    /// <summary>Sprays <paramref name="count"/> blood droplets from a point in a direction.</summary>
    public static void Burst(Vector3 point, Vector3 direction, int count)
    {
        if (Instance != null) Instance.SpawnDrops(point, direction, count, 3.5f, 0.9f);
    }

    // ------------------------------------------------------------ events
    void HandleHit(Vector3 point, Vector3 normal, bool headshot, bool killed)
    {
        int count = killed ? (headshot ? 34 : 24) : (headshot ? 22 : 12);
        Vector3 shot = -normal;                                   // the bullet travels into the body
        SpawnDrops(point, shot, count * 6 / 10, 4.5f, 0.55f);     // exit spray, along the bullet
        SpawnDrops(point, normal, count * 4 / 10, 2.4f, 0.8f);    // mist back towards the shooter
        if (killed && headshot) SpawnChunks(point, 3);
    }

    void HandleDeath(ZombieAI z)
    {
        if (z == null) return;
        Vector3 p = z.transform.position;
        Vector3 fwd = z.transform.forward; fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.back;
        Vector3 chest = p + Vector3.up * 1.2f;

        SpawnDrops(chest, Vector3.up, 16, 3.2f, 1.1f);
        SpawnChunks(chest, 4);
        StartCoroutine(PoolLater(p - fwd * 1.2f, Random.Range(0.55f, 0.85f), 0.45f));   // the body tips over backwards
    }

    // ------------------------------------------------------------ spawning
    GameObject MakeObj(PrimitiveType type, Material mat, Vector3 pos, Vector3 scale, Quaternion rot)
    {
        GameObject g = new GameObject("Blood");
        g.transform.SetPositionAndRotation(pos, rot);
        g.transform.localScale = scale;
        g.AddComponent<MeshFilter>().sharedMesh = VisualKit.PrimMesh(type);
        MeshRenderer r = g.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return g;
    }

    void SpawnDrops(Vector3 origin, Vector3 dir, int count, float speed, float spread)
    {
        if (dir.sqrMagnitude < 0.0001f) dir = Vector3.up;
        dir.Normalize();
        for (int i = 0; i < count; i++)
        {
            float size = Random.Range(0.012f, 0.035f);
            Vector3 vel = dir * speed * Random.Range(0.4f, 1.2f) + Random.insideUnitSphere * speed * 0.35f * spread + Vector3.up * Random.Range(0f, 1.2f);
            GameObject g = MakeObj(PrimitiveType.Sphere, dropMat, origin + Random.insideUnitSphere * 0.04f, new Vector3(size, size, size * 2.2f), Quaternion.LookRotation(vel));
            BloodDrop d = g.AddComponent<BloodDrop>();
            d.owner = this;
            d.velocity = vel;
            d.size = size;
            d.life = Random.Range(1.2f, 2.2f);
        }
    }

    void SpawnChunks(Vector3 origin, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float size = Random.Range(0.045f, 0.1f);
            bool bone = Random.value < 0.25f;
            GameObject g = MakeObj(PrimitiveType.Cube, bone ? boneMat : fleshMat, origin,
                                   new Vector3(size, size * Random.Range(0.5f, 1f), size * Random.Range(0.7f, 1.3f)), Random.rotation);
            BloodDrop d = g.AddComponent<BloodDrop>();
            d.owner = this;
            d.chunk = true;
            d.size = size;
            d.life = 6f;
            d.velocity = Random.insideUnitSphere * 3f + Vector3.up * Random.Range(1.5f, 3.5f);
        }
    }

    /// <summary>A flat splat on a surface (called by flying droplets when they land).</summary>
    public void Splat(Vector3 point, Vector3 normal, float size)
    {
        float s = size * Random.Range(3.5f, 7f);
        Quaternion rot = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        GameObject g = MakeObj(PrimitiveType.Cylinder, splatMat, point + normal * (0.014f + Random.value * 0.012f),
                               new Vector3(s, 0.0015f, s * Random.Range(0.6f, 1f)), rot);
        Register(g);
    }

    IEnumerator PoolLater(Vector3 center, float radius, float delay)
    {
        yield return new WaitForSeconds(delay);

        GameObject root = new GameObject("BloodPool");
        root.transform.position = new Vector3(center.x, 0.014f, center.z);
        int n = Random.Range(5, 8);
        for (int i = 0; i < n; i++)
        {
            Vector2 o = Random.insideUnitCircle * radius * 0.55f;
            float s = radius * Random.Range(0.6f, 1.1f);
            GameObject d = MakeObj(PrimitiveType.Cylinder, poolMat, root.transform.position + new Vector3(o.x, i * 0.0004f, o.y),
                                   new Vector3(s, 0.0015f, s * Random.Range(0.6f, 1f)), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            d.transform.SetParent(root.transform, true);
        }
        Register(root);

        // slowly spreads (about 4 seconds)
        for (float k = 0f; k < 1f; k += Time.deltaTime / 4f)
        {
            if (root == null) yield break;
            float e = 1f - (1f - k) * (1f - k);
            root.transform.localScale = Vector3.one * Mathf.Lerp(0.25f, 1f, e);
            yield return null;
        }
        if (root != null) root.transform.localScale = Vector3.one;
    }

    void Register(GameObject g)
    {
        splats.Enqueue(g);
        while (splats.Count > maxSplats)
        {
            GameObject old = splats.Dequeue();
            if (old != null) Destroy(old);
        }
    }
}

/// <summary>One flying blood droplet or flesh chunk: simple gravity + drag, lands as a splat.</summary>
public class BloodDrop : MonoBehaviour
{
    public BloodEffects owner;
    public Vector3 velocity;
    public float size = 0.02f;
    public float life = 2f;
    public bool chunk;

    float age;
    bool resting;

    void Update()
    {
        if (resting) return;
        float dt = Time.deltaTime;
        age += dt;
        if (age > life) { Destroy(gameObject); return; }

        velocity += Physics.gravity * dt;
        velocity *= 1f - 0.6f * dt;                      // a little air drag

        Vector3 step = velocity * dt;
        float dist = step.magnitude;
        if (dist > 0.0001f)
        {
            RaycastHit hit;
            if (Physics.Raycast(transform.position, step / dist, out hit, dist + size * 0.5f, ~0, QueryTriggerInteraction.Ignore))
            {
                bool living = hit.collider.GetComponentInParent<Health>() != null;   // flies on past zombies and the player
                if (!living)
                {
                    if (owner != null) owner.Splat(hit.point, hit.normal, chunk ? size * 0.6f : size);
                    if (chunk)
                    {
                        transform.position = hit.point + hit.normal * size * 0.4f;
                        resting = true;
                        Destroy(gameObject, 6f);
                    }
                    else Destroy(gameObject);
                    return;
                }
            }
        }

        transform.position += step;
        if (!chunk && velocity.sqrMagnitude > 0.25f) transform.rotation = Quaternion.LookRotation(velocity);   // streak along the path
        else if (chunk) transform.Rotate(velocity.magnitude * 90f * dt, velocity.magnitude * 60f * dt, 0f);
    }
}
