using UnityEngine;

/// <summary>
/// First-person controller: WASD move, Shift sprint (uses stamina), Space jump, mouse look,
/// head bob and sprint FOV kick. Slow health regeneration after a few seconds without damage.
/// Attach to the Player object (needs CharacterController, tag = "Player").
/// cameraPivot = the Main Camera (child of Player, at eye height).
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    public Transform cameraPivot;
    public float walkSpeed = 5f;
    public float sprintSpeed = 8f;
    public float jumpHeight = 1.2f;
    public float gravity = -20f;
    public float mouseSensitivity = 2f;

    [Header("Stamina")]
    public float maxStamina = 100f;
    public float staminaDrain = 25f;      // per second while sprinting
    public float staminaRegen = 18f;      // per second while not sprinting
    public float staminaRegenDelay = 1f;

    [Header("Feel")]
    public float bobSpeed = 11f;
    public float bobAmount = 0.05f;
    public float sprintFovBoost = 8f;
    public float healthRegen = 2f;        // HP per second after regenDelay without damage (0 = off)

    public float Stamina { get; private set; }

    CharacterController cc;
    Camera cam;
    Health health;
    float pitch;          // up/down camera rotation
    float verticalVelocity;
    float baseFov, bobTimer, camBaseY, lastSprintTime, kick;
    bool exhausted;

    void Start()
    {
        cc = GetComponent<CharacterController>();
        health = GetComponent<Health>();
        if (health != null && health.regenPerSecond <= 0f) health.regenPerSecond = healthRegen;
        cam = cameraPivot.GetComponent<Camera>();
        if (cam != null) baseFov = cam.fieldOfView;
        camBaseY = cameraPivot.localPosition.y;
        Stamina = maxStamina;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void Update()
    {
        if (GameManager.Instance != null && !GameManager.Instance.IsActive) return;
        Look();
        Move();
        CameraFeel();
    }

    /// <summary>Visual camera kick (degrees upward), called by the weapon on every shot.</summary>
    public void AddKick(float degrees) { kick = Mathf.Min(kick + degrees, 6f); }

    // Mouse look: yaw rotates the body (Y axis), pitch rotates only the camera (X axis)
    void Look()
    {
        float mx = Input.GetAxis("Mouse X") * mouseSensitivity;
        float my = Input.GetAxis("Mouse Y") * mouseSensitivity;
        transform.Rotate(Vector3.up * mx);
        pitch = Mathf.Clamp(pitch - my, -80f, 80f);
        kick = Mathf.Lerp(kick, 0f, 10f * Time.deltaTime);   // recoil kick eases back
        cameraPivot.localRotation = Quaternion.Euler(pitch - kick, 0f, 0f);
    }

    // Movement is translated in local space, then gravity/jump is applied
    void Move()
    {
        Vector3 input = new Vector3(Input.GetAxisRaw("Horizontal"), 0, Input.GetAxisRaw("Vertical")).normalized;
        bool moving = input.sqrMagnitude > 0.01f;

        // Sprint needs stamina; once empty you must recover a bit before sprinting again
        if (Stamina <= 0f) exhausted = true;
        if (Stamina > maxStamina * 0.25f) exhausted = false;
        bool sprinting = Input.GetKey(KeyCode.LeftShift) && moving && !exhausted && cc.isGrounded;

        if (sprinting)
        {
            Stamina = Mathf.Max(0f, Stamina - staminaDrain * Time.deltaTime);
            lastSprintTime = Time.time;
        }
        else if (Time.time - lastSprintTime > staminaRegenDelay)
            Stamina = Mathf.Min(maxStamina, Stamina + staminaRegen * Time.deltaTime);

        float speed = sprinting ? sprintSpeed : walkSpeed;
        Vector3 move = transform.TransformDirection(input) * speed;

        if (cc.isGrounded && verticalVelocity < 0) verticalVelocity = -2f;
        if (cc.isGrounded && Input.GetKeyDown(KeyCode.Space))
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        verticalVelocity += gravity * Time.deltaTime;

        move.y = verticalVelocity;
        cc.Move(move * Time.deltaTime);
    }

    // Head bob while walking + FOV kick while sprinting
    void CameraFeel()
    {
        Vector3 flatVel = cc.velocity; flatVel.y = 0;
        float speed = flatVel.magnitude;
        bool sprinting = speed > walkSpeed + 0.5f;

        if (cc.isGrounded && speed > 0.5f)
        {
            bobTimer += Time.deltaTime * bobSpeed * (sprinting ? 1.3f : 1f);
            float y = camBaseY + Mathf.Sin(bobTimer) * bobAmount * (speed / sprintSpeed + 0.3f);
            Vector3 p = cameraPivot.localPosition; p.y = y; cameraPivot.localPosition = p;
        }
        else
        {
            Vector3 p = cameraPivot.localPosition;
            p.y = Mathf.Lerp(p.y, camBaseY, 10f * Time.deltaTime);
            cameraPivot.localPosition = p;
        }

        if (cam != null)
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, baseFov + (sprinting ? sprintFovBoost : 0f), 8f * Time.deltaTime);
    }
}
