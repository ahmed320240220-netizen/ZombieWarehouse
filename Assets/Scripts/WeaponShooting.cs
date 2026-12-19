using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hitscan rifle. Attach to the Main Camera.
/// LMB = fire (hold for auto), R = reload.
/// weaponModel = gun mesh (child of camera) used for the recoil animation.
/// Extras: headshots (x2), bullet spread that grows while firing/moving, camera kick,
/// tracer + impact effects (created at runtime, no prefabs needed).
/// </summary>
public class WeaponShooting : MonoBehaviour
{
    public Camera cam;
    public Transform weaponModel;
    public Light muzzleFlash;          // point light, disabled by default
    public AudioSource audioSource;    // optional
    public AudioClip shotClip, reloadClip;

    public float damage = 25f;
    public float headshotMultiplier = 2f;
    public float range = 100f;
    public float fireRate = 8f;        // bullets per second
    public int magazineSize = 30;
    public int reserveAmmo = 90;
    public float reloadTime = 1.5f;

    [Header("Accuracy / feel")]
    public float baseSpread = 0.2f;        // degrees
    public float spreadPerShot = 0.35f;    // degrees added per shot
    public float maxSpread = 3f;
    public float spreadRecovery = 5f;      // degrees per second
    public float cameraKick = 0.6f;        // degrees of upward kick per shot

    [Header("Controlled by WeaponUpgrades (changes every wave)")]
    public Color tracerColor = new Color(1f, 0.9f, 0.5f);
    public float tracerWidth = 0.015f;
    public int pierce = 0;                 // extra zombies a single bullet can pass through

    public int AmmoInMag { get; private set; }
    public int Reserve => reserveAmmo;
    public bool IsReloading { get; private set; }
    public float ReloadProgress { get; private set; }
    public float CurrentSpread => spread;
    public event Action OnHitEnemy;           // used by HUD for the hit marker
    public event Action<bool> OnHitDetailed;  // (headshot) -> gold hit marker
    public event Action OnShot;               // used by WeaponUpgrades (muzzle flash model, shell casings)
    public static event Action<Vector3, Vector3, bool, bool> OnBulletHitZombie;   // (point, normal, headshot, killed) used by BloodEffects

    // Set every frame by WeaponVisuals (walking bob, mouse-look sway, sprint pose, wall avoidance)
    [HideInInspector] public Vector3 SwayOffset;
    [HideInInspector] public Quaternion SwayRotation = Quaternion.identity;

    float nextFire, spread;
    Vector3 restPos;
    Quaternion restRot;
    CharacterController playerCC;
    PlayerController player;

    void Start()
    {
        AmmoInMag = magazineSize;
        if (cam == null) cam = Camera.main;
        if (weaponModel != null) { restPos = weaponModel.localPosition; restRot = weaponModel.localRotation; }
        if (muzzleFlash != null) muzzleFlash.enabled = false;
        playerCC = GetComponentInParent<CharacterController>();
        player = GetComponentInParent<PlayerController>();
        spread = baseSpread;

        // Weapon quality + per-wave upgrades live in WeaponUpgrades; add it automatically so no scene setup is needed
        if (GetComponent<WeaponUpgrades>() == null) gameObject.AddComponent<WeaponUpgrades>();
        // Surface detail, barrel heat and first-person weapon motion live in WeaponVisuals (also added automatically)
        if (GetComponent<WeaponVisuals>() == null) gameObject.AddComponent<WeaponVisuals>();
    }

    void Update()
    {
        if (GameManager.Instance != null && !GameManager.Instance.IsActive) return;

        // Recoil animation: weapon springs back to its rest position
        if (weaponModel != null)
        {
            weaponModel.localPosition = Vector3.Lerp(weaponModel.localPosition, restPos + SwayOffset, 15f * Time.deltaTime);
            Quaternion target = restRot * SwayRotation;
            if (IsReloading) target = restRot * SwayRotation * Quaternion.Euler(35f, 0, 0);   // gun dips while reloading
            weaponModel.localRotation = Quaternion.Slerp(weaponModel.localRotation, target, 10f * Time.deltaTime);
        }

        // Spread recovers over time; moving makes the gun less accurate
        float moveSpread = (playerCC != null && playerCC.velocity.sqrMagnitude > 1f) ? 0.8f : 0f;
        float floor = baseSpread + moveSpread;
        spread = Mathf.Max(floor, spread - spreadRecovery * Time.deltaTime);

        if (IsReloading) return;

        if (Input.GetKeyDown(KeyCode.R) && AmmoInMag < magazineSize && reserveAmmo > 0)
            StartCoroutine(Reload());
        else if (Input.GetMouseButton(0) && Time.time >= nextFire)
        {
            if (AmmoInMag > 0) Shoot();
            else if (reserveAmmo > 0) StartCoroutine(Reload());
        }
    }

    void Shoot()
    {
        nextFire = Time.time + 1f / fireRate;
        AmmoInMag--;
        OnShot?.Invoke();

        if (weaponModel != null) weaponModel.localPosition -= new Vector3(0, 0, 0.08f); // kick back
        if (audioSource != null && shotClip != null) audioSource.PlayOneShot(shotClip);
        StartCoroutine(Flash());
        if (player != null) player.AddKick(cameraKick);

        // Ray from the centre of the screen, with random spread (a cone around the aim direction)
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Vector2 s = UnityEngine.Random.insideUnitCircle * spread;
        ray.direction = Quaternion.AngleAxis(s.x, cam.transform.up) * Quaternion.AngleAxis(s.y, cam.transform.right) * ray.direction;
        spread = Mathf.Min(maxSpread, spread + spreadPerShot);

        // RaycastAll so upgraded bullets can pass through zombies (pierce); bullets always stop on walls/crates/floor
        Vector3 endPoint = ray.origin + ray.direction * range;
        RaycastHit[] hits = Physics.RaycastAll(ray, range, ~0, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        var alreadyHit = new HashSet<Health>();
        int zombiesHit = 0;
        foreach (RaycastHit hit in hits)
        {
            Health h = hit.collider.GetComponentInParent<Health>();
            if (h != null && h.CompareTag("Player")) continue;      // never shoot ourselves
            if (h == null)                                          // level geometry: bullet stops here
            {
                endPoint = hit.point;
                SpawnImpact(hit.point, hit.normal, new Color(1f, 0.8f, 0.3f), 0.05f);
                break;
            }
            if (h.IsDead || !alreadyHit.Add(h)) continue;           // corpses / second collider of the same zombie

            endPoint = hit.point;
            // Headshot = hit in the top part of the collider
            bool headshot = hit.collider.bounds.max.y - hit.point.y < hit.collider.bounds.size.y * 0.22f;
            h.TakeDamage(headshot ? damage * headshotMultiplier : damage);
            OnHitEnemy?.Invoke();
            OnHitDetailed?.Invoke(headshot);
            if (h.IsDead && GameManager.Instance != null) GameManager.Instance.RegisterKill(headshot);
            OnBulletHitZombie?.Invoke(hit.point, hit.normal, headshot, h.IsDead);
            SpawnImpact(hit.point, hit.normal, new Color(0.7f, 0.05f, 0.05f), 0.08f);

            zombiesHit++;
            if (zombiesHit > pierce) break;
        }
        SpawnTracer(muzzleFlash != null ? muzzleFlash.transform.position : ray.origin + cam.transform.forward * 0.5f, endPoint);
    }

    void SpawnImpact(Vector3 point, Vector3 normal, Color c, float size)
    {
        for (int i = 0; i < 4; i++)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(g.GetComponent<Collider>());
            g.transform.position = point + normal * 0.02f;
            g.transform.localScale = Vector3.one * size * UnityEngine.Random.Range(0.4f, 1f);
            g.GetComponent<Renderer>().material.color = c;
            var p = g.AddComponent<TempProjectile>();
            p.velocity = (normal + UnityEngine.Random.insideUnitSphere * 0.8f) * UnityEngine.Random.Range(1.5f, 3.5f);
            p.life = 0.35f;
        }
    }

    void SpawnTracer(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        float len = d.magnitude;
        if (len < 0.5f) return;
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(g.GetComponent<Collider>());
        g.transform.position = from + d * 0.5f;
        g.transform.rotation = Quaternion.LookRotation(d);
        g.transform.localScale = new Vector3(tracerWidth, tracerWidth, len);
        g.GetComponent<Renderer>().material.color = tracerColor;
        Destroy(g, 0.04f);
    }

    IEnumerator Flash()
    {
        if (muzzleFlash == null) yield break;
        muzzleFlash.enabled = true;
        yield return new WaitForSeconds(0.05f);
        muzzleFlash.enabled = false;
    }

    IEnumerator Reload()
    {
        IsReloading = true;
        ReloadProgress = 0f;
        if (audioSource != null && reloadClip != null) audioSource.PlayOneShot(reloadClip);
        for (float t = 0; t < reloadTime; t += Time.deltaTime)
        {
            ReloadProgress = t / reloadTime;
            yield return null;
        }
        int needed = magazineSize - AmmoInMag;
        int taken = Mathf.Min(needed, reserveAmmo);
        AmmoInMag += taken;
        reserveAmmo -= taken;
        IsReloading = false;
        ReloadProgress = 0f;
    }

    public void AddAmmo(int amount) { reserveAmmo += amount; }

    /// <summary>Fills the magazine instantly (used by weapon upgrades).</summary>
    public void RefillMagazine() { AmmoInMag = magazineSize; }
}

/// <summary>Tiny helper: moves under gravity for a short time then destroys itself (impact sparks).</summary>
public class TempProjectile : MonoBehaviour
{
    public Vector3 velocity;
    public float life = 0.4f;
    void Start() { Destroy(gameObject, life); }
    void Update()
    {
        velocity += Physics.gravity * Time.deltaTime;
        transform.position += velocity * Time.deltaTime;
    }
}
