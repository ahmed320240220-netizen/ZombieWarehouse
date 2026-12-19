using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Spawns zombies in waves (tougher + faster each wave, size variation, alive cap).
/// Zombies sometimes drop ammo / medkits. Win after the final wave is cleared.
/// </summary>
public class ZombieSpawner : MonoBehaviour
{
    public GameObject zombiePrefab;
    public Transform[] spawnPoints;
    public int totalWaves = 5;
    public int zombiesFirstWave = 4;
    public int extraPerWave = 3;
    public float spawnInterval = 1.2f;
    public float intermission = 4f;
    public float baseSpeed = 2.2f;
    public float speedPerWave = 0.3f;

    [Header("Difficulty / drops")]
    public int maxAliveAtOnce = 12;
    public float healthPerWave = 8f;       // extra max HP per wave
    public float speedVariation = 0.25f;   // +/- random speed
    [Range(0f, 1f)] public float dropChance = 0.25f;
    public int ammoDropAmount = 20;
    public int healthDropAmount = 25;

    int alive;

    void OnEnable()  { ZombieAI.OnAnyZombieDied += HandleZombieDied; }
    void OnDisable() { ZombieAI.OnAnyZombieDied -= HandleZombieDied; }

    void HandleZombieDied(ZombieAI z)
    {
        alive--;
        if (Random.value <= dropChance) DropPickup(z.transform.position);
    }

    void Start() { StartCoroutine(WaveLoop()); }

    IEnumerator WaveLoop()
    {
        var gm = GameManager.Instance;
        for (int wave = 1; wave <= totalWaves; wave++)
        {
            gm.SetWave(wave, totalWaves);
            gm.Announce(wave == totalWaves ? "FINAL WAVE" : "WAVE " + wave, intermission);
            yield return new WaitForSeconds(intermission);

            int count = zombiesFirstWave + (wave - 1) * extraPerWave;
            for (int i = 0; i < count; i++)
            {
                if (gm.State != GameState.Playing) yield break;
                while (alive >= maxAliveAtOnce)   // don't flood the map
                {
                    if (gm.State != GameState.Playing) yield break;
                    yield return null;
                }
                SpawnOne(wave);
                yield return new WaitForSeconds(spawnInterval);
            }

            // wait until every zombie of this wave is dead
            while (alive > 0)
            {
                if (gm.State != GameState.Playing) yield break;
                yield return null;
            }
            if (wave < totalWaves) gm.Announce("WAVE " + wave + " CLEARED", 2f);
        }
        gm.Win();
    }

    void SpawnOne(int wave)
    {
        Transform sp = spawnPoints[Random.Range(0, spawnPoints.Length)];
        Vector3 pos = sp.position;
        if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 3f, NavMesh.AllAreas)) pos = hit.position;

        GameObject z = Instantiate(zombiePrefab, pos, sp.rotation);
        float size = Random.Range(0.9f, 1.15f);
        z.transform.localScale *= size;

        float speed = baseSpeed + (wave - 1) * speedPerWave + Random.Range(-speedVariation, speedVariation);
        z.GetComponent<ZombieAI>().SetSpeed(Mathf.Max(1f, speed));

        Health h = z.GetComponent<Health>();
        h.SetMax(h.maxHealth + (wave - 1) * healthPerWave);
        alive++;
    }

    // Procedural drop (no prefab needed): small glowing cube using the existing Pickup script
    void DropPickup(Vector3 pos)
    {
        bool ammo = Random.value < 0.6f;
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = ammo ? "DropAmmo" : "DropMedKit";
        g.transform.position = new Vector3(pos.x, 0.7f, pos.z);
        g.transform.localScale = new Vector3(0.4f, 0.3f, 0.4f);
        g.GetComponent<Renderer>().material.color = ammo ? new Color(1f, 0.8f, 0.1f) : new Color(0.1f, 0.9f, 0.2f);
        var col = g.GetComponent<Collider>(); col.isTrigger = true;
        ((BoxCollider)col).size = new Vector3(3f, 3f, 3f);    // generous pickup radius
        var p = g.AddComponent<Pickup>();
        p.type = ammo ? PickupType.Ammo : PickupType.Health;
        p.amount = ammo ? ammoDropAmount : healthDropAmount;
        p.lifetime = 20f;
    }
}
