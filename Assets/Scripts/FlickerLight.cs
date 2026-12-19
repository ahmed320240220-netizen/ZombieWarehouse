using UnityEngine;

/// <summary>Broken warehouse lamp: randomly flickers intensity (animated lighting).</summary>
[RequireComponent(typeof(Light))]
public class FlickerLight : MonoBehaviour
{
    public float minIntensity = 0.2f;
    public float maxIntensity = 1.5f;
    public float flickerSpeed = 12f;

    Light lamp;
    float seed;

    void Awake() { lamp = GetComponent<Light>(); seed = Random.value * 100f; }

    void Update()
    {
        float n = Mathf.PerlinNoise(seed, Time.time * flickerSpeed);
        lamp.intensity = Mathf.Lerp(minIntensity, maxIntensity, n);
    }
}
