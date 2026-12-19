using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Zombie: chases the player (NavMesh if baked, otherwise straight-line fallback),
/// attacks in melee with a short wind-up, flashes red + staggers when shot, tips over when dead.
/// Stops when the player is dead.
/// </summary>
[RequireComponent(typeof(NavMeshAgent), typeof(Health))]
public class ZombieAI : MonoBehaviour
{
    public static event Action<ZombieAI> OnAnyZombieDied;

    public Transform modelRoot;        // visual child, used for the walking sway
    public Transform armL, armR, legL, legR;      // optional limb pivots (walk animation)
    public Quaternion baseArmL = Quaternion.identity, baseArmR = Quaternion.identity;
    public float attackRange = 1.6f;
    public float attackDamage = 10f;
    public float attackCooldown = 1f;
    public float attackWindup = 0.3f;  // delay between starting a swing and the damage landing
    public float staggerTime = 0.15f;  // brief slow-down when hit
    public int scoreValue = 100;

    NavMeshAgent agent;
    Health health;
    Health targetHealth;
    Transform target;
    Renderer[] rends;
    MaterialPropertyBlock mpb;
    float nextAttack, swayOffset, moveSpeed, staggerUntil, flashUntil;
    bool dead, attacking;

    public bool IsAttacking => attacking;
    public bool IsDead => dead;

    /// <summary>Re-collects the renderers (ZombieVisuals adds parts after Awake) so every part flashes when shot.</summary>
    public void RefreshRenderers() { rends = GetComponentsInChildren<Renderer>(); }

    public void SetSpeed(float s)
    {
        moveSpeed = s;
        if (agent != null) agent.speed = s;
    }

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        health = GetComponent<Health>();
        moveSpeed = agent.speed;
        swayOffset = UnityEngine.Random.value * 10f;
        rends = GetComponentsInChildren<Renderer>();
        mpb = new MaterialPropertyBlock();

        // Detailed skin, clothes, face and animation extras live in ZombieVisuals (added automatically)
        if (GetComponent<ZombieVisuals>() == null) gameObject.AddComponent<ZombieVisuals>();
    }

    void Start()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null) { target = p.transform; targetHealth = p.GetComponent<Health>(); }
        health.OnDied += Die;
        health.OnDamaged += OnHurt;
        if (!agent.isOnNavMesh) agent.enabled = false;   // no NavMesh here -> use fallback movement
    }

    void OnHurt(float amount)
    {
        if (dead) return;
        staggerUntil = Time.time + staggerTime;
        flashUntil = Time.time + 0.1f;
        SetTint(new Color(1f, 0.2f, 0.2f));
    }

    void SetTint(Color c)
    {
        mpb.SetColor("_Color", c);       // built-in / Standard
        mpb.SetColor("_BaseColor", c);   // URP / HDRP Lit
        foreach (var r in rends) if (r != null) r.SetPropertyBlock(mpb);
    }

    void ClearTint()
    {
        foreach (var r in rends) if (r != null) r.SetPropertyBlock(null);
    }

    void Update()
    {
        if (dead) return;
        if (flashUntil > 0f && Time.time > flashUntil) { flashUntil = 0f; ClearTint(); }
        if (target == null) return;
        if (targetHealth != null && targetHealth.IsDead) { if (agent.enabled && agent.isOnNavMesh) agent.isStopped = true; return; }

        bool useNav = agent.enabled && agent.isOnNavMesh;
        bool staggered = Time.time < staggerUntil;
        float dist = Vector3.Distance(transform.position, target.position);
        Vector3 flat = target.position - transform.position; flat.y = 0;

        if (dist <= attackRange)
        {
            if (useNav) agent.isStopped = true;
            if (flat.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(flat);

            if (Time.time >= nextAttack && !attacking && !staggered)
            {
                nextAttack = Time.time + attackCooldown;
                StartCoroutine(Attack());
            }
        }
        else if (useNav)
        {
            agent.isStopped = false;
            agent.speed = staggered ? moveSpeed * 0.2f : moveSpeed;
            agent.SetDestination(target.position);
        }
        else if (flat.sqrMagnitude > 0.01f)
        {
            Vector3 dir = flat.normalized;
            transform.rotation = Quaternion.LookRotation(dir);
            transform.position += dir * (staggered ? moveSpeed * 0.2f : moveSpeed) * Time.deltaTime;
        }

        // Walking animation: side-to-side sway (stronger when faster)
        float cycle = Time.time * (3f + moveSpeed * 1.5f) + swayOffset;
        if (modelRoot != null && !attacking)
            modelRoot.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(cycle) * 6f);
        if (legL != null) legL.localRotation = Quaternion.Euler(Mathf.Sin(cycle) * 30f, 0, 0);       // legs swing
        if (legR != null) legR.localRotation = Quaternion.Euler(-Mathf.Sin(cycle) * 30f, 0, 0);
        float reach = attacking ? -35f : Mathf.Sin(cycle * 0.5f) * 8f;                                  // arms lunge when attacking
        if (armL != null) armL.localRotation = baseArmL * Quaternion.Euler(reach, 0, 0);
        if (armR != null) armR.localRotation = baseArmR * Quaternion.Euler(reach * 0.8f, 0, 0);
    }

    // Attack animation: lean back (wind-up), lunge forward, then damage lands if the player is still in reach
    IEnumerator Attack()
    {
        attacking = true;
        for (float t = 0; t < attackWindup && !dead; t += Time.deltaTime)
        {
            if (modelRoot != null) modelRoot.localRotation = Quaternion.Euler(-15f * (t / attackWindup), 0, 0);
            yield return null;
        }
        if (!dead)
        {
            if (modelRoot != null) modelRoot.localRotation = Quaternion.Euler(25f, 0, 0);
            if (target != null && targetHealth != null && !targetHealth.IsDead &&
                Vector3.Distance(transform.position, target.position) <= attackRange + 0.6f)
                targetHealth.TakeDamage(attackDamage);
            yield return new WaitForSeconds(0.15f);
        }
        attacking = false;
    }

    void Die()
    {
        if (dead) return;
        dead = true;
        StopAllCoroutines();
        ClearTint();
        agent.enabled = false;
        foreach (Collider c in GetComponentsInChildren<Collider>()) c.enabled = false;

        if (GameManager.Instance != null) GameManager.Instance.AddScore(scoreValue);
        OnAnyZombieDied?.Invoke(this);
        StartCoroutine(FallOver());
        Destroy(gameObject, 4f);
    }

    // Death animation: tip over backwards, then sink into the floor
    IEnumerator FallOver()
    {
        Quaternion start = transform.rotation;
        Quaternion end = start * Quaternion.Euler(-90f, 0, 0);
        for (float t = 0; t < 1f; t += Time.deltaTime / 0.6f)
        {
            transform.rotation = Quaternion.Slerp(start, end, t);
            yield return null;
        }
        transform.rotation = end;
        yield return new WaitForSeconds(2f);
        for (float t = 0; t < 1f; t += Time.deltaTime / 1f)
        {
            transform.position += Vector3.down * 0.5f * Time.deltaTime;
            yield return null;
        }
    }
}
