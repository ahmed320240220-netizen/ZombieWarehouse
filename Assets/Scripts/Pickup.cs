using UnityEngine;

public enum PickupType { Ammo, Health }

/// <summary>Collectable that spins and bobs (animation). Needs a trigger collider.
/// lifetime &gt; 0 makes it despawn (blinking at the end) - used for zombie drops.</summary>
public class Pickup : MonoBehaviour
{
    public PickupType type = PickupType.Ammo;
    public int amount = 30;
    public float spinSpeed = 90f;
    public float bobHeight = 0.2f;
    public float bobSpeed = 2f;
    public float lifetime = 0f;

    Vector3 startPos;
    float spawnTime;
    Renderer[] rends;

    void Start()
    {
        startPos = transform.position;
        spawnTime = Time.time;
        rends = GetComponentsInChildren<Renderer>();
    }

    void Update()
    {
        transform.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.World);
        transform.position = startPos + Vector3.up * Mathf.Sin(Time.time * bobSpeed) * bobHeight;

        if (lifetime > 0f)
        {
            float left = lifetime - (Time.time - spawnTime);
            if (left <= 0f) { Destroy(gameObject); return; }
            if (left < 4f)   // blink before disappearing
            {
                bool on = Mathf.Repeat(Time.time * 6f, 1f) > 0.5f;
                foreach (var r in rends) if (r != null) r.enabled = on;
            }
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag("Player")) return;

        if (type == PickupType.Ammo)
        {
            WeaponShooting w = other.GetComponentInChildren<WeaponShooting>();
            if (w == null) return;
            w.AddAmmo(amount);
        }
        else
        {
            Health h = other.GetComponent<Health>();
            if (h == null || h.Current >= h.maxHealth) return;   // don't waste a medkit at full health
            h.Heal(amount);
        }
        Destroy(gameObject);
    }
}
