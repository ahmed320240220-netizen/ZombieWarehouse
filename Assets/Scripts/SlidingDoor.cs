using UnityEngine;

/// <summary>Warehouse door/shutter: press E near it to open or close (interaction + animation).</summary>
public class SlidingDoor : MonoBehaviour
{
    public Transform player;
    public Vector3 openOffset = new Vector3(0, 3.5f, 0);
    public float speed = 2f;
    public float interactDistance = 3.5f;

    Vector3 closedPos, openPos;
    bool isOpen;

    public bool PlayerInRange { get; private set; }

    void Start()
    {
        closedPos = transform.position;
        openPos = closedPos + openOffset;
        if (player == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) player = p.transform;
        }
    }

    void Update()
    {
        PlayerInRange = player != null && Vector3.Distance(player.position, transform.position) <= interactDistance;
        if (PlayerInRange && Input.GetKeyDown(KeyCode.E)) isOpen = !isOpen;

        transform.position = Vector3.MoveTowards(transform.position, isOpen ? openPos : closedPos, speed * Time.deltaTime);
    }
}
