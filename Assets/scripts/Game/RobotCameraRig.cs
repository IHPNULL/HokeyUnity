using UnityEngine;

// The chase camera of one robot. The camera stays a child of the robot (MatchManager switches it
// on and off, sets its rect and culls the team's marker layer), but every LateUpdate this rig
// overrides its world pose:
// - follow: the robot's position and heading are followed with damping, so turns and bumps
//   don't weld the screen to the chassis. Impact spin (RobotMotor.ImpactYaw) is left out of the
//   heading the camera follows: the robot visibly twists, the view catches up slowly.
// - spring arm: a sphere-cast from above the robot to the chase spot, against the boards, the goals
//   and other robots (not the robot itself, the puck or the markers). When it's blocked the camera
//   comes in to the hit at once and eases back out slowly (ArmOutHalfLife). The shorter the arm, the
//   more it looks down at the robot and the wider the view (ArmRaise, ArmAimUp, ArmFov), so a robot
//   backed into the boards stays in frame with the rink ahead in view. The tilt and the wider view
//   follow a held, rate-limited copy of the arm (Zoom), so the boards don't pump the view.
// - field of view: the view's own (ViewFov: the prefab's, or MatchCameras.SplitFov in 2 Players),
//   widening toward ArmFov with the zoom; the camera's fieldOfView is written here every frame.
// - switch: when a team's player takes another robot, the new camera starts at the old camera's
//   pose and blends to its own over SwitchTime instead of cutting; across more than
//   SwitchCutDistance it cuts (a blend that long would sweep the whole rink in a quarter second).
// - online joiner: the robots already follow the host's snapshots eased (MatchManager.SmoothRemote),
//   so the follow here is only a short filter (Remote*HalfLife), and the impact spin left out of
//   the heading comes from the snapshot (MatchManager.RemoteImpactYaw).
// - goal: during GoalPause the view eases to a spot in front of the net that was scored in, with a
//   short shake on the goal, and eases back to the chase view for the kickoff.
// Only the camera (pose and field of view) is written, never the robot, so it doesn't fight the online joiner's
// snapshot smoothing (MatchManager.SmoothRemote), which runs in Update before this.
[DisallowMultipleComponent]
public class RobotCameraRig : MonoBehaviour
{
    // Tuning. Half-lives in seconds: the time to close half of the remaining gap.
    public const float PosHalfLife = 0.06f;     // ~120 units of lag at top speed, closes in ~0.4 s
    public const float YawHalfLife = 0.03f;     // turns: the view trails the nose a little (~13° at 300°/s)
    public const float MaxYawLag = 13f;         // never more, so the nose stays well inside the view
    public const float GoalCutDistance = 1500f; // a goal view farther than this is a cut, not a flight
    public const float ShakeArrive = 0.9f;      // the goal shake starts when the view has arrived
    public const float GoalMaxSpeed = 2300f;    // units/s: an eased goal view never moves faster (smoothstep peak = 1.5 x average)
    public const float SwitchTime = 0.25f;      // robot switch blend
    public const float SwitchCutDistance = 1500f; // a switch between views farther apart than this cuts
    public const float RemotePosHalfLife = 0.01f, RemoteYawHalfLife = 0.01f;   // joiner: the pose is already eased
    public const float ArmRadius = 20f;         // spring arm sphere-cast
    public const float ArmPivotUp = 0.5f;       // the cast starts above the robot: this share of the camera's height
    public const float ArmOutHalfLife = 0.15f;  // pull in at once, ease back out
    public const float ArmFlatMaxY = 100f;      // the low cast (boards only) runs at most this high: under the glass top
    // As the arm comes in, the camera rises a little, pitches down onto the robot and widens, so a
    // robot backed into the boards stays in frame instead of the view showing floor and two arm
    // tips, and the far side of the rink stays in view (pinned: ~32° down instead of sprint 3's
    // top-down ~74°). Static so a test can render the old tuning (sprint 3: 2.2, 6°, 40°).
    public static float ArmRaise = 0.1f;         // extra height at a fully pulled-in arm, x the chase height
    public static float ArmAimUp = 22f;          // ...looking at the robot, tipped up this much (deg): the robot sits low in the view, the ice ahead shows
    public static float ArmFov = 65f;            // vertical field of view at a fully pulled-in arm (never narrower than the view's own)
    public const float ArmTiltFrom = 0.1f, ArmTiltFull = 0.7f;   // rise / tilt / widen from an arm 10 % short to fully at 70 % short (pinned at the boards ~80 %)
    public const float ArmTiltInHalfLife = 0.05f; // ArmIn: the arm through a short filter (tests read it)
    // Zoom (sprint 6): the field of view and the tilt toward the robot don't follow the arm itself
    // but a calmer copy of how far it is pulled in (the share of the chase offset it is short), so a
    // robot hitting, sliding or bumping along the boards doesn't pump the view in and out. The copy
    // takes the arm's deepest pull-in and lets go only once the arm has been more than ZoomBand
    // further out for ZoomHold (a bounce off the boards or a wiggle while pinned keeps the view);
    // either way through a spring that never moves faster than ZoomMaxRate (share per second: the
    // whole zoom in no less than a second, at most 25 deg/s of field of view in 1 Player, 10 in 2).
    // The tilt looks at the robot from where the camera would be at that copied arm, so it is as calm.
    public const float ZoomHold = 0.6f, ZoomBand = 0.15f, ZoomSmoothTime = 0.2f, ZoomMaxRate = 0.6f;
    public const float GoalInTime = 0.7f, GoalOutTime = 0.6f;
    public const float GoalViewBack = 640f, GoalViewUp = 270f, GoalViewSide = 230f, GoalLookUp = 20f;
    public const float ShakeTime = 0.45f, ShakeAngle = 1.4f, ShakeFreq = 22f;
    public static bool ShakeOn = true;          // for an options toggle (roadmap: camera shake setting)

    Transform robot; RobotMotor mover; int team;   // 0 red, 1 blue (MatchManager.Team)
    Vector3 restPos; Quaternion restRot; bool restSet;
    Vector3 followPos, lastRobotPos; float followYaw; bool hasFollow;
    float arm; bool armSet;                     // spring arm length now (world units from the pivot)
    float armIn;                                // 0 arm out .. 1 fully in, the arm through a short filter (tests)
    float zoomShort, zoomVel, zoomHeld, zoomHoldT;   // the arm's shortfall (0 out .. 1), held and rate-limited
    float zoom;                                 // 0 .. 1 from zoomShort as armIn from the arm: drives the rise, tilt and field of view
    Vector3 armPivot, armDir;                   // the spring arm's line this frame
    static readonly RaycastHit[] hits = new RaycastHit[24];

    // Switch blend.
    Vector3 blendFromPos; Quaternion blendFromRot; float blendT = -1f;
    // Goal view.
    float goalAmt; float goalSide = 1f; bool goalViewSet; Vector3 goalPos; Quaternion goalRot;
    float shakeT = -1f; bool shakePending; int lastGoalSeen; float goalIn = GoalInTime;

    // The last pose each team's view showed, for the next camera of that team to blend from.
    static readonly Vector3[] lastPos = new Vector3[2]; static readonly Quaternion[] lastRot = new Quaternion[2];
    static readonly int[] lastFrame = { -10, -10 }; static readonly RobotCameraRig[] lastRig = new RobotCameraRig[2];

    public float GoalWeight => Smooth(goalAmt);
    public bool Blending => blendT >= 0f;
    public Vector3 FollowPosition => followPos;
    public float FollowYaw => followYaw;
    public bool ArmBlocked { get; private set; }  // the spring arm is shorter than the chase offset (tests)
    public float ArmLength => arm;
    public float ArmIn => armIn;
    public float Zoom => zoom;
    // Field of view: the prefab's (1 Player), or the one MatchCameras sets for the view (2 Players'
    // short halves); it opens toward ArmFov with the zoom as the arm comes in.
    Camera cam; float prefabFov, viewFov;
    public float PrefabFov { get { Init(); return prefabFov; } }
    public float ViewFov { get { Init(); return viewFov > 0f ? viewFov : prefabFov; } set { Init(); viewFov = value; if (cam) cam.fieldOfView = ViewFov; } }
    // Where the camera would be if it were still welded to the robot (the prefab pose).
    public Vector3 RestPosition => robot.TransformPoint(restPos);
    public Quaternion RestRotation => robot.rotation * restRot;

    void Awake() => Init();

    void Init()
    {
        if (restSet) return;
        restPos = transform.localPosition; restRot = transform.localRotation; restSet = true;
        cam = GetComponent<Camera>(); prefabFov = cam ? cam.fieldOfView : 60f;
        mover = GetComponentInParent<RobotMotor>(true);
        robot = mover ? mover.transform : transform.parent;
        team = robot && robot.name.StartsWith("unidadeverm") ? 0 : 1;
    }

    void OnEnable()
    {
        Init();
        hasFollow = false; blendT = -1f; armSet = false;
        // Another camera of this team was showing up to a moment ago: start from its pose, unless
        // it is across the rink (then cut: OnDisable left this camera at its rest pose).
        var prev = lastRig[team];
        if (prev != null && prev != this && lastFrame[team] >= Time.frameCount - 2 && (lastPos[team] - transform.position).magnitude <= SwitchCutDistance)
        { blendFromPos = lastPos[team]; blendFromRot = lastRot[team]; blendT = 0f; }
        // Pick up a goal in progress (the view was switched on mid-pause) without a shake.
        Goals.Track(); lastGoalSeen = Goals.Count;
        var mm = MatchManager.Instance;
        bool inGoal = mm != null && (mm.state == MatchManager.State.GoalPause || (mm.state == MatchManager.State.Paused && goalAmt > 0f));
        if (!inGoal) { goalAmt = 0f; goalViewSet = false; }
    }

    // Put the camera back where the prefab had it (clones and the next match start from the rest pose).
    void OnDisable() { if (restSet) transform.SetLocalPositionAndRotation(restPos, restRot); }

    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    static float Damp(float halfLife, float dt) => 1f - Mathf.Pow(2f, -dt / Mathf.Max(halfLife, 1e-4f));
    static float Heading(Quaternion r) { var f = r * Vector3.down; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }   // nose = -up

    void LateUpdate()
    {
        if (robot == null) return;
        float dt = Time.deltaTime;
        Goals.Track();

        // ---- chase pose ------------------------------------------------------------------
        Vector3 p = robot.position;
        float yaw = Heading(robot.rotation);
        var unyaw = Quaternion.Euler(0, -yaw, 0);
        // The prefab's offset, in the robot's yaw frame (so robot size still scales it).
        Vector3 relPos = unyaw * (robot.TransformPoint(restPos) - p);
        Quaternion relRot = unyaw * (robot.rotation * restRot);
        var mm = MatchManager.Instance;
        bool remote = NetSession.IsClient && !(mover && mover.enabled);   // joiner: the pose comes eased from snapshots
        float impact = mover && mover.enabled ? mover.ImpactYawNow : remote && mm != null ? mm.RemoteImpactYaw(robot) : 0f;
        float target = yaw - impact;

        float jump = (p - lastRobotPos).magnitude;
        bool teleport = !hasFollow || jump > Mathf.Max(600f, 3000f * dt);   // first frame or a teleport (kickoff, reset)
        if (teleport)
        { followPos = p; followYaw = target; hasFollow = true; }
        else if (dt > 0f)
        {
            followPos = Vector3.Lerp(followPos, p, Damp(remote ? RemotePosHalfLife : PosHalfLife, dt));
            followYaw += Mathf.DeltaAngle(followYaw, target) * Damp(remote ? RemoteYawHalfLife : YawHalfLife, dt);
            float lag = Mathf.DeltaAngle(followYaw, target);
            if (Mathf.Abs(lag) > MaxYawLag) followYaw = target - Mathf.Sign(lag) * MaxYawLag;
        }
        lastRobotPos = p;
        var yr = Quaternion.Euler(0, followYaw, 0);
        Vector3 pos = followPos + yr * relPos;
        Quaternion rot = yr * relRot;
        float full = relPos.magnitude;
        pos = SpringArm(followPos + Vector3.up * (relPos.y * ArmPivotUp), pos, dt, teleport);
        ArmTilt(ref pos, ref rot, full, yr, relPos, dt, teleport);

        // ---- goal view -------------------------------------------------------------------
        var st = mm != null ? mm.state : MatchManager.State.Menu;
        if (Goals.Count != lastGoalSeen)
        {
            lastGoalSeen = Goals.Count;
            if (st == MatchManager.State.GoalPause) { goalViewSet = false; shakePending = ShakeOn; shakeT = -1f; }
        }
        if (st == MatchManager.State.GoalPause)
        {
            if (!goalViewSet)
            {
                SetGoalView(pos);
                // From far away (the other end of the rink) a flight would swoop thousands of units
                // in 0.7 s: cut straight to the goal view instead.
                float d = (goalPos - pos).magnitude;
                if (d > GoalCutDistance) goalAmt = 1f;
                goalIn = Mathf.Max(GoalInTime, 1.5f * d / GoalMaxSpeed);   // longer flights ease slower
            }
            goalAmt = Mathf.MoveTowards(goalAmt, 1f, dt / goalIn);
            if (shakePending && goalAmt >= ShakeArrive) { shakePending = false; shakeT = 0f; }   // shake on arrival, not in flight
        }
        else if (st != MatchManager.State.Paused)
        {
            // Back to a chase spot at the other end of the rink (kickoff): cut, don't fly.
            if (goalViewSet && goalAmt > 0f && (goalPos - pos).magnitude > GoalCutDistance) goalAmt = 0f;
            goalAmt = Mathf.MoveTowards(goalAmt, 0f, dt / Mathf.Max(GoalOutTime, 1.5f * (goalPos - pos).magnitude / GoalMaxSpeed));
        }
        if (goalAmt <= 0f) goalViewSet = false;
        float g = Smooth(goalAmt);
        if (g > 0f && goalViewSet) { pos = Vector3.Lerp(pos, goalPos, g); rot = Quaternion.Slerp(rot, goalRot, g); }

        // ---- robot switch blend ----------------------------------------------------------
        if (blendT >= 0f)
        {
            blendT += dt;
            float w = Smooth(blendT / SwitchTime);
            pos = Vector3.Lerp(blendFromPos, pos, w); rot = Quaternion.Slerp(blendFromRot, rot, w);
            if (blendT >= SwitchTime) blendT = -1f;
        }

        lastPos[team] = pos; lastRot[team] = rot; lastFrame[team] = Time.frameCount; lastRig[team] = this;

        // ---- shake (not recorded in the hand-off pose) ------------------------------------
        if (shakeT >= 0f)
        {
            shakeT += dt;
            float k = 1f - shakeT / ShakeTime;
            if (k <= 0f) shakeT = -1f;
            else
            {
                float a = ShakeAngle * k * k, t = shakeT * ShakeFreq;
                rot *= Quaternion.Euler((Mathf.PerlinNoise(t, 0.3f) - 0.5f) * 2f * a, (Mathf.PerlinNoise(0.7f, t) - 0.5f) * 2f * a, (Mathf.PerlinNoise(t, 5.1f) - 0.5f) * a);
            }
        }
        transform.SetPositionAndRotation(pos, rot);
        if (cam) { float b = ViewFov; cam.fieldOfView = Mathf.Lerp(b, Mathf.Max(b, ArmFov), zoom * (1f - g)); }
    }

    // Spring arm: the camera sits on the line pivot -> want, no farther out than the first thing in
    // the way. Two sphere-casts: along that line (boards, goals, other robots), and a flat one under
    // the glass top toward the same spot (boards and goals only), because behind a robot near the
    // boards the line itself can pass over the 140-unit glass and leave the camera outside the rink.
    // In: at once (never a frame inside a board). Out: eased with ArmOutHalfLife, so a robot sliding
    // past doesn't pump the view.
    Vector3 SpringArm(Vector3 pivot, Vector3 want, float dt, bool reset)
    {
        Vector3 d = want - pivot; float len = d.magnitude;
        armPivot = pivot; armDir = Vector3.zero;
        if (len < 1f) { arm = len; armSet = true; ArmBlocked = false; return want; }
        Vector3 dir = d / len; armDir = dir;
        float allowed = Mathf.Min(len, Cast(pivot, dir, len, false));
        Vector3 flat = new Vector3(d.x, 0f, d.z); float fl = flat.magnitude;
        if (fl > 1f)
        {
            var low = new Vector3(pivot.x, Mathf.Min(pivot.y, ArmFlatMaxY), pivot.z);
            float h = Cast(low, flat / fl, fl, true);
            if (h < fl) allowed = Mathf.Min(allowed, len * h / fl);
        }
        allowed = Mathf.Max(allowed, 0f);
        if (!armSet || reset || allowed <= arm) arm = allowed;
        else arm = Mathf.Min(allowed, arm + (allowed - arm) * Damp(ArmOutHalfLife, dt));
        armSet = true;
        ArmBlocked = arm < len - 0.5f;
        return pivot + dir * arm;
    }

    // The shorter the arm, the higher the camera and the more it looks down at the robot: at a fully
    // pulled-in arm it sits ArmRaise x the chase height higher, looking down at the robot (ArmAimUp above it),
    // with the field of view opened to ArmFov (applied at the end of LateUpdate).
    // Straight up from a spot the arm already cleared, so it never crosses the glass. All of it follows
    // the zoom (UpdateZoom), not the arm, so the boards don't pump or nod the view.
    void ArmTilt(ref Vector3 pos, ref Quaternion rot, float full, Quaternion yr, Vector3 relPos, float dt, bool reset)
    {
        float want = full > 1f ? Mathf.Clamp01((1f - arm / full - ArmTiltFrom) / (ArmTiltFull - ArmTiltFrom)) : 0f;
        if (reset || dt <= 0f) armIn = want;
        else armIn += (want - armIn) * Damp(want > armIn ? ArmTiltInHalfLife : ArmOutHalfLife, dt);
        UpdateZoom(full > 1f ? Mathf.Clamp01(1f - arm / full) : 0f, dt, reset);
        float k = zoom;
        if (k <= 1e-4f) return;
        // Straight up from the spot the arm cleared (inside the rink, so never over the glass).
        Vector3 raise = Vector3.up * (Mathf.Max(relPos.y, 0f) * ArmRaise * Smooth(k));
        pos += raise;
        // Looking at the robot from the zoom's arm, not the arm's: a bounce doesn't nod the view.
        Vector3 from = armPivot + armDir * (full * (1f - zoomShort)) + raise;
        Vector3 look = followPos - from;
        if (look.sqrMagnitude < 1f) return;
        // Up hint between world up and the nose: looking steeply down, the top of the view is still
        // the way the robot faces (no spin from a degenerate world-up look).
        Vector3 nose = yr * Vector3.forward;
        var down = Quaternion.LookRotation(look, Vector3.up + nose) * Quaternion.Euler(-ArmAimUp, 0f, 0f);
        rot = Quaternion.Slerp(rot, down, k);
    }

    // The zoom holds the arm's deepest shortfall until the arm has been out past the band for
    // ZoomHold, and follows that through a rate-limited spring.
    void UpdateZoom(float shortfall, float dt, bool reset)
    {
        if (reset || dt <= 0f) { zoomShort = zoomHeld = shortfall; zoomVel = 0f; zoomHoldT = 0f; }
        else
        {
            if (shortfall >= zoomHeld) { zoomHeld = shortfall; zoomHoldT = 0f; }
            else if (shortfall > zoomHeld - ZoomBand) zoomHoldT = 0f;
            else if ((zoomHoldT += dt) >= ZoomHold) zoomHeld = shortfall;
            zoomShort = Mathf.Clamp01(Mathf.SmoothDamp(zoomShort, zoomHeld, ref zoomVel, ZoomSmoothTime, ZoomMaxRate, dt));
        }
        zoom = Mathf.Clamp01((zoomShort - ArmTiltFrom) / (ArmTiltFull - ArmTiltFrom));
    }

    // Distance the sphere travels before it touches something that should stop the camera.
    float Cast(Vector3 from, Vector3 dir, float len, bool staticOnly)
    {
        int mask = Physics.DefaultRaycastLayers;
        foreach (var t in new[] { MatchManager.Team.Red, MatchManager.Team.Blue }) { int l = MatchManager.MarkerLayer(t); if (l != 0) mask &= ~(1 << l); }
        int n = Physics.SphereCastNonAlloc(from, ArmRadius, dir, hits, len, mask, QueryTriggerInteraction.Ignore);
        float best = len;
        for (int i = 0; i < n; i++)
        {
            var h = hits[i]; var c = h.collider;
            if (c == null || c.transform.IsChildOf(robot)) continue; // this robot
            var rb = h.rigidbody;
            if (rb != null && (staticOnly || rb.GetComponent<Puck>() != null)) continue;   // the puck never; the low cast: only the static rink
            // Already overlapping at the start: the boards / a goal mean no room at all; a robot
            // pressed against this one isn't "in the way" of the view over it.
            if (h.distance <= 0f) { if (rb == null) return 0f; continue; }
            if (h.distance < best) best = h.distance;
        }
        return best;
    }

    // A spot in front of the net the puck went in, above the ice, on the side this view came from.
    void SetGoalView(Vector3 from)
    {
        Vector3 net = Goals.NetCenter(Goals.LastScorer);
        Vector3 inward = Rink.Center - net; inward.y = 0;
        if (inward.sqrMagnitude < 1f) inward = Vector3.right;
        inward.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, inward);
        goalSide = Vector3.Dot(from - net, side) >= 0f ? 1f : -1f;
        goalPos = net + inward * GoalViewBack + side * goalSide * GoalViewSide + Vector3.up * GoalViewUp;
        goalRot = Quaternion.LookRotation(net + Vector3.up * GoalLookUp - goalPos, Vector3.up);
        goalViewSet = true;
    }

    // Which side scored: read from the score counters as GoalPause starts (MatchManager isn't changed).
    public static class Goals
    {
        public static int Count { get; private set; }                 // goals seen since load
        public static MatchManager.Team LastScorer { get; private set; } = MatchManager.Team.Blue;
        static int frame = -1, seenRed, seenBlue; static MatchManager.State prev = MatchManager.State.Menu; static MatchManager seenMm;
        static MatchManager.Team pending; static int pendingFrame = -100;

        public static void Track()
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            var mm = MatchManager.Instance;
            if (mm == null) return;
            if (mm != seenMm) { seenMm = mm; prev = mm.state; seenRed = mm.GoalsRed; seenBlue = mm.GoalsBlue; return; }
            var s = mm.state;
            if (s == MatchManager.State.Paused) return;   // pause and unpause inside a goal pause is not a new goal
            // A counter can go up a frame before GoalPause starts (the puck's trigger vs MatchManager's Update).
            if (mm.GoalsBlue > seenBlue) { pending = MatchManager.Team.Blue; pendingFrame = frame; }
            else if (mm.GoalsRed > seenRed) { pending = MatchManager.Team.Red; pendingFrame = frame; }
            if (s == MatchManager.State.GoalPause && prev != MatchManager.State.GoalPause)
            {
                LastScorer = pendingFrame >= frame - 10 ? pending : NearestNet(mm);
                pendingFrame = -100;
                Count++;
            }
            prev = s; seenRed = mm.GoalsRed; seenBlue = mm.GoalsBlue;
        }

        // Fallback when the counters didn't move (e.g. the view came on mid-pause): the net nearest the puck.
        static MatchManager.Team NearestNet(MatchManager mm)
        {
            if (mm.Puck == null) return LastScorer;
            var pp = mm.Puck.transform.position;
            return (pp - NetCenter(MatchManager.Team.Blue)).sqrMagnitude <= (pp - NetCenter(MatchManager.Team.Red)).sqrMagnitude ? MatchManager.Team.Blue : MatchManager.Team.Red;
        }

        // The net the scorer put the puck in (the one the other team defends).
        public static Vector3 NetCenter(MatchManager.Team scorer)
        {
            var refs = SceneRefs.Current;
            var goal = refs ? (scorer == MatchManager.Team.Blue ? refs.redGoal : refs.blueGoal) : null;
            if (goal)
            {
                var c = goal.GetComponent<Collider>();
                var at = c ? c.bounds.center : goal.transform.position;
                at.y = Mathf.Min(at.y, 60f);
                return at;
            }
            return scorer == MatchManager.Team.Blue ? Rink.RedGoal : Rink.BlueGoal;
        }
    }
}
