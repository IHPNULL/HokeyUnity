using UnityEngine;

// The chase camera of one robot. The camera stays a child of the robot (MatchManager switches it
// on and off, sets its rect and culls the team's marker layer), but every LateUpdate this rig
// overrides its world pose:
// - follow: the robot's position and heading are followed with damping, so turns and bumps
//   don't weld the screen to the chassis. Impact spin (moverp1.ImpactYaw) is left out of the
//   heading the camera follows: the robot visibly twists, the view catches up slowly.
// - switch: when a team's player takes another robot, the new camera starts at the old camera's
//   pose and blends to its own over SwitchTime instead of cutting.
// - goal: during GoalPause the view eases to a spot in front of the net that was scored in, with a
//   short shake on the goal, and eases back to the chase view for the kickoff.
// Only the camera transform is written (never the robot), so it doesn't fight the online joiner's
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
    public const float GoalInTime = 0.7f, GoalOutTime = 0.6f;
    public const float GoalViewBack = 640f, GoalViewUp = 270f, GoalViewSide = 230f, GoalLookUp = 20f;
    public const float ShakeTime = 0.45f, ShakeAngle = 1.4f, ShakeFreq = 22f;
    public static bool ShakeOn = true;          // for an options toggle (roadmap: camera shake setting)

    Transform robot; moverp1 mover; int team;   // 0 red, 1 blue (MatchManager.Team)
    Vector3 restPos; Quaternion restRot; bool restSet;
    Vector3 followPos, lastRobotPos; float followYaw; bool hasFollow;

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
    // Where the camera would be if it were still welded to the robot (the prefab pose).
    public Vector3 RestPosition => robot.TransformPoint(restPos);
    public Quaternion RestRotation => robot.rotation * restRot;

    void Awake() => Init();

    void Init()
    {
        if (restSet) return;
        restPos = transform.localPosition; restRot = transform.localRotation; restSet = true;
        mover = GetComponentInParent<moverp1>(true);
        robot = mover ? mover.transform : transform.parent;
        team = robot && robot.name.StartsWith("unidadeverm") ? 0 : 1;
    }

    void OnEnable()
    {
        Init();
        hasFollow = false; blendT = -1f;
        // Another camera of this team was showing up to a moment ago: start from its pose.
        var prev = lastRig[team];
        if (prev != null && prev != this && lastFrame[team] >= Time.frameCount - 2)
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
        float target = yaw - (mover && mover.enabled ? mover.ImpactYawNow : 0f);

        float jump = (p - lastRobotPos).magnitude;
        if (!hasFollow || jump > Mathf.Max(600f, 3000f * dt))   // first frame or a teleport (kickoff, reset)
        { followPos = p; followYaw = target; hasFollow = true; }
        else if (dt > 0f)
        {
            followPos = Vector3.Lerp(followPos, p, Damp(PosHalfLife, dt));
            followYaw += Mathf.DeltaAngle(followYaw, target) * Damp(YawHalfLife, dt);
            float lag = Mathf.DeltaAngle(followYaw, target);
            if (Mathf.Abs(lag) > MaxYawLag) followYaw = target - Mathf.Sign(lag) * MaxYawLag;
        }
        lastRobotPos = p;
        var yr = Quaternion.Euler(0, followYaw, 0);
        Vector3 pos = followPos + yr * relPos;
        Quaternion rot = yr * relRot;

        // ---- goal view -------------------------------------------------------------------
        var mm = MatchManager.Instance;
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
