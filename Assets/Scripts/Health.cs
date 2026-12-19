using System;
using UnityEngine;

/// <summary>Shared health component for the player and zombies. Optional regeneration (player).</summary>
public class Health : MonoBehaviour
{
    public float maxHealth = 100f;
    public float regenPerSecond = 0f;   // 0 = no regen
    public float regenDelay = 5f;       // seconds without damage before regen starts

    public float Current { get; private set; }
    public float Percent => maxHealth > 0f ? Current / maxHealth : 0f;
    public bool IsDead => Current <= 0f;

    public event Action<float> OnDamaged;
    public event Action OnDied;

    float lastDamageTime = -999f;

    void Awake() { Current = maxHealth; }

    void Update()
    {
        if (regenPerSecond > 0f && !IsDead && Current < maxHealth && Time.time - lastDamageTime >= regenDelay)
            Current = Mathf.Min(maxHealth, Current + regenPerSecond * Time.deltaTime);
    }

    /// <summary>Change max health at runtime (e.g. tougher zombies in later waves) and refill.</summary>
    public void SetMax(float value) { maxHealth = value; Current = value; }

    public void TakeDamage(float amount)
    {
        if (IsDead) return;
        lastDamageTime = Time.time;
        Current = Mathf.Max(0f, Current - amount);
        OnDamaged?.Invoke(amount);
        if (Current <= 0f) OnDied?.Invoke();
    }

    public void Heal(float amount) { Current = Mathf.Min(maxHealth, Current + amount); }
}
