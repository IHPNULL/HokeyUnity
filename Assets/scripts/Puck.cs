using UnityEngine;

public class Puck : MonoBehaviour
{
    public bool enter = false;
    // Face-off spot (follows the rink size in 3x3).
    public static Vector3 originalPos => Rink.W(668.3125f, 390.6067f, 67.53125f);

    Rigidbody rb;

    // Air drag: low, so a hit puck keeps its speed (floor friction still slows it gently).
    public const float Drag = 0.06f, IceDrag = 0.03f;
    // PhysX default (10/s) is far too slow at this scale (cm): a puck squeezed into a robot stayed
    // stuck in it. 1500/s pushes it out within a frame or two.
    public const float Depenetration = 1500f;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        rb.maxDepenetrationVelocity = Depenetration;
        ResetToCenter();
    }

    // Goals are trigger volumes inside each net, marked with a Goal component.
    void OnTriggerEnter(Collider other) => CheckGoal(other.gameObject);

    // Kept for scenes where the goal volume is still a solid collider.
    void OnCollisionEnter(Collision col) => CheckGoal(col.gameObject);

    // A goal in a match (state Playing) leaves the puck in the net for the goal pause: it is damped
    // to rest there, and MatchManager.Kickoff puts it back on the face-off spot (Rearm). Until then
    // no further goal counts, so a puck that rattles in and out of the trigger scores once.
    // Outside a match (menu backdrop, tests without one) a goal still resets the puck at once.
    public bool InNet { get; private set; }
    public static int GoalsCounted;   // for tests
    const float NetDamping = 0.8f;    // per physics step while resting in the net

    void CheckGoal(GameObject hit)
    {
        if (!enabled) return;   // online joiner: the host decides goals (trigger messages reach disabled scripts)
        if (!hit.TryGetComponent(out Goal goal)) return;
        if (InNet) return;      // already counted; waiting for the kickoff
        enter = true;
        var mm = MatchManager.Instance;
        bool inPlay = mm && mm.state == MatchManager.State.Playing;   // read first: the goal ends Playing
        if (!mm || mm.ScoreGoal(goal.Scorer)) GoalsCounted++;   // after the buzzer / in a pause it doesn't count
        if (inPlay)
        {
            InNet = true;
            if (rb != null) { rb.linearVelocity *= 0.3f; rb.angularVelocity *= 0.3f; }
        }
        else ResetToCenter();
    }

    // Keep the puck in play: hard hits off the robots' wedge noses can pop it up and over the
    // net or boards. Cap the lift, and if it still ends up outside the rink, put it back on the
    // spot and tell MatchManager (it shows "DISCO FORA" and runs a face-off during play).
    public static int OutOfPlayCount;   // for tests
    public static event System.Action OutOfPlay;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { GoalsCounted = 0; OutOfPlayCount = 0; OutOfPlay = null; }   // Play Mode without a domain reload
    void FixedUpdate()
    {
        if (rb == null) return;
        var v = rb.linearVelocity;
        if (v.y > 250f) { v.y = 250f; rb.linearVelocity = v; }
        if (InNet && !rb.isKinematic)
        {
            // Settle in the net: kill the slide quickly, keep gravity so it lies on the floor.
            rb.linearVelocity = new Vector3(v.x * NetDamping, Mathf.Min(v.y, 0f), v.z * NetDamping);
            rb.angularVelocity *= NetDamping;
        }
        var p = rb.position;
        float sx = Rink.Scale.x, sz = Rink.Scale.y;
        bool outX = p.x < Rink.BlueGoal.x - 260f * sx || p.x > Rink.RedGoal.x + 260f * sx;
        bool outZ = p.z < Rink.MinZ - 120f * sz || p.z > Rink.MaxZ + 120f * sz;
        if (outX || outZ || p.y < -60f || p.y > 600f) { OutOfPlayCount++; ResetToCenter(); OutOfPlay?.Invoke(); }
    }

    // Kickoff: back on the face-off spot and ready to score again.
    public void Rearm() => ResetToCenter();

    void ResetToCenter()
    {
        InNet = false;
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (rb != null && !rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
        if (rb != null) rb.position = originalPos;
        transform.position = originalPos;
    }

    void OnTriggerExit(Collider other)
    {
        enter = false;
    }
}
