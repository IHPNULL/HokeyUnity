using UnityEngine;

// Tank-style robot drive with momentum: the motor pulls the robot toward the wanted speed
// along its nose, sideways sliding is damped by tyre grip, and hits from other robots or
// the boards are kept (the robot is shoved and recovers instead of stopping dead).
public class RobotMotor : MonoBehaviour
{
    private Rigidbody b;

    public string horizontal;
    public string vertical;
    // Gravity (5000 cm/s², the scene is in cm) is set in Project Settings > Physics.
    private float rot;
    private float vel;

    public float Horizontal { get; private set; }
    public float Vertical { get; private set; }

    // Null = keyboard axes above. MatchManager sets this (AI opponents and teammates).
    public IRobotInput input;
    // Robots hold still during menus, countdowns and goal replays.
    public static bool Frozen;
    // 1 = normal grip; lower = the robot skids (the ice arena).
    public static float Grip = 1f;
    // Statics survive Play Mode without a domain reload: start every play session clean.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Frozen = false; Grip = 1f; }

    // Per-robot stats (RobotLoadout sets them from the chosen RobotSpec; 1 = standard chassis).
    [System.NonSerialized] public float speedMul = 1f, accelMul = 1f, turnMul = 1f, gripMul = 1f, sideGripMul = 1f, stunGrip = 0.2f;
    [System.NonSerialized] public float boostUntil;     // Booster tool
    public bool Boosting => Time.time < boostUntil;
    public bool Action { get; private set; }            // tool key this step

    // The handling setting is in degrees per 50 Hz step (the old menu's unit); scale by the
    // real step so turning speed doesn't depend on the physics rate.
    const float RefStep = 0.02f;

    // Motor: top speed in ~0.25 s. Coasting / braking and sideways grip are weaker,
    // so a robot that gets hit slides before it recovers.
    // Reverse against the motion brakes harder than letting go (coasting stays soft so a robot
    // that gets hit still slides).
    public const float DriveAccel = 4f, CoastDecel = 2.2f, BrakeDecel = 3.5f, SideGrip = 2.5f;   // x top speed per second
    float spin;      // deg per step from impacts, decays

    // Turn ramp for players (keys are digital): a held turn eases from TurnRampStart to full rate
    // over TurnRampTime, so a quick tap turns a few degrees and a hold still reaches the top rate.
    // AI robots skip it (their steering is tuned on the direct rate).
    public const float TurnRampStart = 0.4f, TurnRampTime = 0.15f;
    float turnHeld; int turnSign;
    public bool RampsTurn => !(input is AIRobotInput);

    // World yaw (deg) the impact spin has added lately, fading back to 0: the chase camera
    // (RobotCameraRig) leaves it out, so a hit twists the robot, not the whole view.
    public const float ImpactYawHalfLife = 0.25f;
    float impactYaw, impactYawPrev;
    public float ImpactYaw => impactYaw;
    // Interpolated between physics steps, like the Rigidbody pose the camera sees.
    public float ImpactYawNow => Mathf.Lerp(impactYawPrev, impactYaw, Time.fixedDeltaTime > 0f ? Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime) : 1f);
    float hitUntil;  // just hit by another robot: tyres lose grip, the robot slides

    static PhysicsMaterial hull;

    // Each robot's chase camera gets the follow rig.
    void Awake()
    {
        var cam = GetComponentInChildren<Camera>(true);
        if (cam && !cam.GetComponent<RobotCameraRig>()) cam.gameObject.AddComponent<RobotCameraRig>();
    }

    void OnDisable() { spin = 0f; impactYaw = impactYawPrev = 0f; turnHeld = 0f; turnSign = 0; }

    void Start()
    {
        b = GetComponent<Rigidbody>();
        b.linearDamping = 1f;   // same for every robot (the scene had 1 on red, 0 on blue)
        // Grip is simulated above, so the hull itself is frictionless (floor friction would stop
        // a shoved robot dead) and a little bouncy against the other robots.
        if (hull == null) hull = new PhysicsMaterial("Robot hull") { dynamicFriction = 0f, staticFriction = 0f, bounciness = 0.3f, frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Average };
        foreach (var c in GetComponentsInChildren<Collider>(true)) if (!c.isTrigger) c.sharedMaterial = hull;
    }

    void FixedUpdate()
    {
        // A stop (goal, buzzer, countdown) ends a running boost: it would otherwise keep charging
        // the robot forward through the freeze (QA-02).
        if (Frozen) boostUntil = 0f;
        bool boost = Boosting;
        rot = GameConfig.rotation * turnMul;
        vel = GameConfig.speed * speedMul * (boost ? 1.5f : 1f);
        float drive, turn;
        if (Frozen) { drive = 0; turn = 0; Action = false; }
        else if (input != null) { drive = input.Drive; turn = input.Turn; Action = input.Action; }
        else { drive = Input.GetAxis(horizontal); turn = Input.GetAxis(vertical); Action = false; }
        if (boost) drive = 1f;   // a boost is a straight charge

        float dt = Time.fixedDeltaTime;
        if (RampsTurn)
        {
            int sgn = Mathf.Abs(turn) > 0.05f ? (turn > 0f ? 1 : -1) : 0;
            if (sgn == 0 || sgn != turnSign) turnHeld = 0f;
            turnSign = sgn;
            turn *= Mathf.Lerp(TurnRampStart, 1f, turnHeld / TurnRampTime);
            if (sgn != 0) turnHeld += dt;
        }
        Horizontal = drive; Vertical = turn;

        spin *= Mathf.Pow(0.85f, dt / RefStep);
        float spinStep = spin * dt / RefStep;
        // Turn through the Rigidbody (not transform.Rotate) so interpolation and collisions see it.
        b.MoveRotation(b.rotation * Quaternion.Euler(0, 0, turn * rot * dt / RefStep + spinStep));
        // Local Z is the robot's up: a turn about it is a world yaw, signed by which way Z points.
        impactYawPrev = impactYaw;
        impactYaw = impactYaw * Mathf.Pow(0.5f, dt / ImpactYawHalfLife) + spinStep * (Vector3.Dot(transform.forward, Vector3.up) >= 0f ? 1f : -1f);

        float grip = Mathf.Min(Mathf.Lerp(0.35f, 1f, Grip) * gripMul, 1.2f);   // ice keeps a third of the grip
        if (Time.time < hitUntil) grip *= stunGrip;
        Vector3 fwd = b.rotation * Vector3.down; fwd.y = 0; fwd.Normalize();   // nose = -up of the model
        Vector3 side = Vector3.Cross(Vector3.up, fwd);
        Vector3 v = b.linearVelocity;
        float vf = Vector3.Dot(v, fwd), vs = Vector3.Dot(v, side);

        float wanted = drive * vel;
        bool pushing = Mathf.Abs(drive) > 0.05f && (Mathf.Sign(wanted) == Mathf.Sign(vf) || Mathf.Abs(vf) < 1f);
        bool braking = Mathf.Abs(drive) > 0.05f && !pushing;   // reverse held against the motion
        float accel = (pushing ? DriveAccel * accelMul * (boost ? 2f : 1f) : braking ? BrakeDecel : CoastDecel) * vel * grip;
        if (Frozen) accel = 20f * vel;   // countdown / kickoff: stand still
        vf = Mathf.MoveTowards(vf, wanted, accel * dt);
        vs = Mathf.MoveTowards(vs, 0f, SideGrip * sideGripMul * vel * grip * (Frozen ? 8f : 1f) * dt);

        b.linearVelocity = fwd * vf + side * vs + Vector3.up * v.y;
    }

    // Glancing robot-on-robot hits also twist the robot a little.
    void OnCollisionEnter(Collision c)
    {
        if (b == null || c.rigidbody == null || c.rigidbody.GetComponent<RobotMotor>() == null) return;
        Vector3 rel = c.relativeVelocity; rel.y = 0;
        if (rel.magnitude > 300f) hitUntil = Time.time + Mathf.Lerp(0.15f, 0.45f, Mathf.InverseLerp(300f, 1800f, rel.magnitude));
        Vector3 arm = c.GetContact(0).point - b.worldCenterOfMass; arm.y = 0;
        float torque = Vector3.Cross(arm.normalized, rel).y;   // signed, units/s
        spin = Mathf.Clamp(torque * 0.004f, -6f, 6f) * (Vector3.Dot(transform.forward, Vector3.up) >= 0 ? 1f : -1f);
    }
}
