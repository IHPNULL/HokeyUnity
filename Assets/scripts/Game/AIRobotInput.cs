using System.Collections.Generic;
using UnityEngine;

// Hand-written opponent (no ML, no NavMesh): the rink is an open box.
// Rule 1: get behind the puck on the line to the target goal, then charge through it;
//         if the robot is on the wrong side of the puck, swing around it instead of pushing it home.
// Rule 2: steer toward that point, slowing down for sharp turns; back up when stuck.
// Difficulty = top speed fraction + how late the AI sees the puck + how far it lets the puck drift
// + how often its no-delay keeper reflex fires + how fast it races back.
public class AIRobotInput : MonoBehaviour, IRobotInput
{
    public Transform puck;
    public bool blueTeam;                    // false = red (defends the +x goal)
    Vector3 attackGoal => blueTeam ? Rink.RedGoal : Rink.BlueGoal;   // goal the AI shoots at
    Vector3 ownGoal => blueTeam ? Rink.BlueGoal : Rink.RedGoal;      // goal the AI defends

    // 3x3: the team decides who goes for the puck. Attack = the 1x1 behaviour; Defend = hold
    // the slot between the puck and our net; Support = wait upfield on the far side for a pass.
    public enum Role { Attack, Defend, Support }
    public Role role = Role.Attack;

    public float speedFraction = 0.8f, reactionDelay = 0.18f, aimError = 40f;
    // G8: the keeper reflex reads the real puck with no delay, so on Fácil it only fires on some
    // chances (one roll per chance: the moment its condition starts; a condition that flickers off
    // for under ChanceGap keeps its roll), and racing back to defend tops out at sprintFraction
    // instead of 0.9 for everyone. The own-goal dodge stays on at every level: it never blocks the
    // player, it only stops the AI pushing the puck into its own net (rolling it made Fácil score
    // on itself and stall in its own corner).
    public float reflexChance = 1f, sprintFraction = 0.9f;
    public int KeeperTriggers { get; private set; }   // keeper reflexes that fired (tests, the sim)
    public int KeeperChances { get; private set; }    // ...and the chances it had
    bool keeperWas, keeperGo; float keeperEnded = -10f;
    const float ChanceGap = 0.2f;
    public System.Func<float> Roll = () => Random.value;   // tests can make the dice fixed

    public float Drive { get; private set; }
    public float Turn { get; private set; }
    public bool Action { get; private set; }   // use the robot's tool
    public Vector3 Target { get; private set; }
    public string Mode { get; private set; }

    const float BaseBehind = 110f, BaseRobotBack = 70f;
    float Size => transform.lossyScale.x / 100f;   // RobotSpec.size (chassis is 100x at size 1)
    float Behind => BaseBehind * Mathf.Max(1f, Size);
    float RobotBack => BaseRobotBack * Size;
    RobotTools tools;
    static readonly float[] Offsets = { 0, 20, -20, 40, -40, 60, -60, 80, -80, 100, -100 };
    readonly RaycastHit[] hits = new RaycastHit[8];

    // Pillars and goal posts in the straight path: detour around the side away from them.
    Vector3 AvoidObstacles(Vector3 me, Vector3 target)
    {
        Vector3 d = target - me; float dist = d.magnitude;
        if (dist < 1f) return target;
        d /= dist;
        int n = Physics.SphereCastNonAlloc(new Vector3(me.x, 70f, me.z), 55f, d, hits, dist, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; Collider obstacle = null;
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider; var b = c.bounds.size;
            if (c.attachedRigidbody != null || b.x > 300f || b.z > 300f || hits[i].distance <= 0f) continue;
            if (hits[i].distance < best) { best = hits[i].distance; obstacle = c; }
        }
        if (obstacle == null) return target;
        Vector3 oc = obstacle.bounds.center; oc.y = 0;
        Vector3 side = Vector3.Cross(Vector3.up, d);
        float s = Vector3.Dot(oc - me, side) > 0f ? -1f : 1f;
        float r = Mathf.Max(obstacle.bounds.extents.x, obstacle.bounds.extents.z);
        return oc + side * s * (r + 130f);
    }

    // A spot between the puck and our net, reached without touching the puck: if the straight
    // path would brush past it, swing wide around its side first.
    static Vector3 GoalSide(Vector3 me, Vector3 p, Vector3 toOwn)
    {
        Vector3 side = Vector3.Cross(Vector3.up, toOwn);
        float s = Mathf.Sign(Vector3.Dot(me - p, side)); if (s == 0) s = 1;
        Vector3 spot = p + toOwn * 200f;
        Vector3 seg = spot - me; float len = seg.magnitude;
        float along = len > 1f ? Mathf.Clamp(Vector3.Dot(p - me, seg / len), 0f, len) : 0f;
        Vector3 closest = me + (len > 1f ? seg / len : Vector3.zero) * along;
        if (Vector3.Distance(closest, p) < 170f) return p + side * s * 250f + toOwn * 40f;   // around, not through
        return spot;
    }

    // Sprint 6: Fácil reacts late (it sees the puck 0.4 s ago), so its swing around the puck, and the
    // dodge meant to stop an own goal, ran into the real puck from its far side; on Gelo that knock
    // slides the length of the ice into our net. With the guard on, the AI checks the real puck now:
    // if, in the next GuardHorizon seconds (sliding as now, or along the planned path), it would touch
    // the puck so the knock goes toward our net, directly or hard off the boards / a goal frame, it
    // steers round the puck's goal side instead: at full speed when only the plan was wrong (3),
    // easing off when closing fast (1), braking when the touch is close (2). Returns 0 = no change.
    // It still reacts late to everything else.
    public bool ownNetGuard;
    const float GuardHorizon = 0.7f, GuardReach = 150f, GuardBrakeTime = 0.35f;

    int OwnNetGuard(Vector3 me, Vector3 og, ref Vector3 target)
    {
        if (puckBody == null || body == null) return 0;
        Vector3 rp = puckBody.position; rp.y = 0;
        Vector3 rel = body.linearVelocity - puckBody.linearVelocity; rel.y = 0;   // robot, seen from the puck
        Vector3 d = rp - me; float dist = d.magnitude;
        if (dist < 1f) return 0;
        Vector3 toOwn = (og - rp).normalized;
        float berth = Mathf.Lerp(1.55f, 1f, RobotMotor.Grip);              // slides wider on ice
        float reach = GuardReach * Mathf.Max(1f, Size) * berth;
        // Closest approach over the horizon, if we keep sliding as now.
        float tc = rel.sqrMagnitude > 1f ? Mathf.Clamp(Vector3.Dot(d, rel) / rel.sqrMagnitude, 0f, GuardHorizon) : 0f;
        Vector3 at = me + rel * tc;
        float miss = Vector3.Distance(at, rp);
        bool closing = Vector3.Dot(rel, d / dist) > 40f;
        // The way we're steering also counts: the planned path passing the puck within reach.
        Vector3 seg = target - me; float len = seg.magnitude;
        float along = len > 1f ? Mathf.Clamp(Vector3.Dot(d, seg / len), 0f, len) : 0f;
        Vector3 pathAt = me + (len > 1f ? seg / len : Vector3.zero) * along;
        bool pathHits = Vector3.Distance(pathAt, rp) < reach && along < 500f;
        bool slideHits = closing && miss < reach;
        if (!pathHits && !slideHits) return 0;
        // Where the knock sends the puck: between the contact normal (robot -> puck) and the way the robot
        // is going (on ice a glancing touch still drags the puck along with the slide).
        Vector3 n = ((slideHits ? rp - at : rp - pathAt)).normalized;
        if (n == Vector3.zero) n = d / dist;
        Vector3 going = slideHits ? rel.normalized : seg / Mathf.Max(len, 1f);
        Vector3 knock = (n + going).normalized;
        // Toward our net, or a hard knock into the boards or a goal frame that comes back at it.
        bool home = Vector3.Dot(knock, toOwn) >= 0.15f
                 || slideHits && Vector3.Dot(rel, d / dist) > 250f && BouncesHome(rp, knock, og);
        if (!home) return 0;
        // Round the puck on the side we're already on, past it toward our net (where it will be in a
        // moment, so a puck drifting away doesn't keep us trailing behind it).
        Vector3 pv = puckBody.linearVelocity; pv.y = 0;
        Vector3 lead = RinkBuilder.ClampInside(rp + pv * 0.4f, 40f); lead.y = 0;
        Vector3 side = Vector3.Cross(Vector3.up, toOwn);
        float s = Vector3.Dot(me - rp, side) >= 0f ? 1f : -1f;
        Vector3 way = lead + side * s * (reach + 90f) + toOwn * 60f;
        if (!Clear(lead, way - lead, (way - lead).magnitude + RobotBack)) way = lead - side * s * (reach + 90f) + toOwn * 60f;   // boards that side
        target = RinkBuilder.ClampInside(way, 70f);
        if (!slideHits) return 3;                                                  // only the plan was wrong: new way, full speed
        if (miss < reach * 0.8f && Vector3.Dot(d, rel) / Mathf.Max(rel.sqrMagnitude, 1f) < GuardBrakeTime) return 2;
        return Vector3.Dot(rel, d / dist) > 200f ? 1 : 3;   // closing fast: ease off; alongside a drifting puck: overtake it
    }

    // Fácil (guard on) holds its shot while another robot stands in the lane to the goal: a point-blank
    // shot into a robot comes straight back the length of the rink. Other levels shoot anyway.
    bool LaneOpen(Vector3 me, Vector3 aim)
    {
        if (!ownNetGuard) return true;
        Vector3 d = aim - me; d.y = 0; float dist = d.magnitude;
        if (dist < 1f) return true;
        int n = Physics.SphereCastNonAlloc(new Vector3(me.x, 30f, me.z), 45f, d / dist, hits, dist, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var rb = hits[i].collider.attachedRigidbody;
            if (rb && rb != body && rb.GetComponent<RobotMotor>() && hits[i].distance > 0f) return false;
        }
        return true;
    }

    // A puck knocked from p along dir hits something static (boards, goal frame) within reach and
    // bounces back toward our net (og).
    bool BouncesHome(Vector3 p, Vector3 dir, Vector3 og)
    {
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, 30f, p.z), dir, hits, 700f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; RaycastHit hit = default;
        for (int i = 0; i < n; i++)
            if (hits[i].collider.attachedRigidbody == null && hits[i].distance < best) { best = hits[i].distance; hit = hits[i]; }
        if (best == float.MaxValue) return false;
        Vector3 normal = hit.normal; normal.y = 0; if (normal.sqrMagnitude < 1e-4f) return false;
        Vector3 back = Vector3.Reflect(dir, normal.normalized); back.y = 0;
        Vector3 at = hit.point; at.y = 0;
        return Vector3.Dot(back.normalized, (og - at).normalized) > 0.5f;
    }

    // True when nothing static (boards, goal frame) is within dist of p along dir.
    bool Clear(Vector3 p, Vector3 dir, float dist)
    {
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, 30f, p.z), dir.normalized, hits, dist, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (hits[i].collider.attachedRigidbody == null) return false;
        return true;
    }

    readonly Queue<(float t, Vector3 p)> seen = new Queue<(float, Vector3)>();
    Vector3 lastPos, lastSeen; float stuckTime, reverseUntil, noise;
    bool backingOut;
    RobotMotor mover;   // carrying the puck too close to (or past) the goal line: drive out to the slot first
    const float SlotDepth = 420f, TooDeep = 240f;   // distances in front of the goal along the rink axis

    public void SetDifficulty(GameConfig.Difficulty d)
    {
        switch (d)
        {
            case GameConfig.Difficulty.Easy: speedFraction = 0.55f; reactionDelay = 0.40f; aimError = 110f; reflexChance = 0.5f; sprintFraction = 0.7f; ownNetGuard = true; break;
            case GameConfig.Difficulty.Medium: speedFraction = 0.78f; reactionDelay = 0.20f; aimError = 55f; reflexChance = 0.8f; sprintFraction = 0.9f; ownNetGuard = false; break;
            default: speedFraction = 0.97f; reactionDelay = 0.06f; aimError = 15f; reflexChance = 1f; sprintFraction = 0.9f; ownNetGuard = false; break;
        }
    }

    Rigidbody body, puckBody;
    // Physics-step positions: with interpolation on, transform.position lags the simulation.
    Vector3 MyPos => body ? body.position : transform.position;
    Vector3 PuckPos => puckBody ? puckBody.position : puck.position;

    void OnEnable() { seen.Clear(); body = GetComponent<Rigidbody>(); puckBody = puck ? puck.GetComponent<Rigidbody>() : null; lastPos = MyPos; lastSeen = puck ? PuckPos : Vector3.zero; lastSeen.y = 0; stuckTime = 0; reverseUntil = 0; }

    void FixedUpdate()
    {
        if (puck == null || RobotMotor.Frozen) { Drive = Turn = 0; Action = false; stuckTime = 0; lastPos = MyPos; lastPos.y = 0; return; }
        float now = Time.time;
        if (puckBody == null || puckBody.transform != puck) puckBody = puck.GetComponent<Rigidbody>();
        seen.Enqueue((now, PuckPos));
        while (seen.Count > 1 && seen.Peek().t < now - reactionDelay) seen.Dequeue();
        Vector3 p = seen.Peek().p; p.y = 0;

        Quaternion rot = body ? body.rotation : transform.rotation;
        Vector3 me = MyPos; me.y = 0;
        Vector3 fwd = rot * Vector3.down; fwd.y = 0; fwd.Normalize();
        Vector3 up = rot * Vector3.forward; // robot's spin axis (world up)

        // Aim point inside the attack goal, wobbling with difficulty.
        noise = Mathf.PerlinNoise(now * 0.3f, 7f) * 2f - 1f;
        Vector3 aim = attackGoal + new Vector3(0, 0, noise * aimError); aim.y = 0;
        Vector3 wanted = (aim - p).normalized;

        // Pick the shot direction closest to "at the goal" that leaves room behind the puck for the
        // robot (a puck on the boards can only be played along them or knocked loose).
        Vector3 shotDir = wanted; bool room = false;
        for (int i = 0; i < Offsets.Length && !room; i++)
        {
            var d = Quaternion.Euler(0, Offsets[i], 0) * wanted;
            // Room behind the puck: nothing in the way and the setup spot inside the (round-cornered) rink.
            var setup = p - d * (Behind + RobotBack);
            if (Clear(p, -d, Behind + RobotBack) && Vector3.Distance(RinkBuilder.ClampInside(setup, 40f), setup) < 25f) { shotDir = d; room = true; }
        }
        Vector3 behind = p - shotDir * Behind;

        bool wrongSide = Vector3.Dot(me - p, shotDir) > -20f;   // robot is between the puck and where it should go
        bool lined = !wrongSide && Vector3.Distance(me, behind) < 140f && Vector3.Angle(fwd, shotDir) < 35f;

        Vector3 target;
        Vector3 og = ownGoal; og.y = 0;
        Vector3 toOwn = (og - p).normalized;
        bool ramHome = Vector3.Dot((p - me).normalized, toOwn) > 0.2f;   // ramming would send it toward our net
        if (!room && !ramHome)
        {
            // Pinned puck: ram it to knock it loose.
            target = p + (p - me).normalized * 150f;
            lined = true;
        }
        else if (!room)
        {
            // Pinned puck and we're on the wrong side of it: get between it and our net first.
            target = GoalSide(me, p, toOwn);
            lined = false; wrongSide = true;
        }
        else if (lined) target = p + shotDir * 200f;             // charge through the puck
        else if (wrongSide)
        {
            // Swing around the puck on whichever side the robot already is.
            Vector3 side = Vector3.Cross(Vector3.up, shotDir);
            float s = Mathf.Sign(Vector3.Dot(me - p, side)); if (s == 0) s = 1;
            // On ice the robot slides wide; give the puck a wider berth so the swing doesn't clip it toward our net.
            float berth = Mathf.Lerp(1.55f, 1f, RobotMotor.Grip);
            target = p - shotDir * 140f * berth + side * s * 170f * berth;
            if (!Clear(p, target - p, (target - p).magnitude + RobotBack)) target = p - shotDir * 140f * berth - side * s * 170f * berth;
        }
        else if (Vector3.Distance(me, behind) < 150f) target = p;   // at the setup spot: turn to face the puck
        else target = behind;
        // Defend: puck sliding toward our net and we're not between them -> race back to the goal mouth.
        Vector3 pv = (p - lastSeen) / Mathf.Max(Time.fixedDeltaTime, 1e-4f); lastSeen = p;
        Vector3 outward = (og - Rink.Center).normalized;   // from rink center toward our net
        bool goalSide = (me - og).magnitude < (p - og).magnitude - 40f;
        bool defend = Vector3.Dot(pv, outward) > 350f && !goalSide;
        bool sprint = defend;   // racing the puck back to our net: every difficulty hustles
        if (defend) { target = og - outward * 200f + Vector3.forward * Mathf.Clamp(p.z - og.z, -180f, 180f); lined = false; }

        // Puck loose near our net and we're on the wrong side of it: get goal-side first
        // (swinging around it there is how a missed shot's rebound ends up in our own net).
        bool danger = !defend && !goalSide && (p - og).magnitude < 650f * Rink.Scale.x;
        if (danger) { target = GoalSide(me, p, toOwn); lined = false; }

        // Team roles (3x3). A defender or supporter still plays the puck when it comes close.
        float puckDist = Vector3.Distance(me, p);
        if (role == Role.Defend && !(puckDist < 260f && goalSide))
        {
            Vector3 toPuck = p - og; float d = toPuck.magnitude;
            target = og + toPuck / Mathf.Max(d, 1f) * Mathf.Clamp(d * 0.4f, 220f, 650f);
            if (Vector3.Distance(me, target) < 80f) target = p;   // in the slot: face the puck
            lined = false; defend = true;
        }
        else if (role == Role.Support && puckDist > 300f)
        {
            Vector3 ag = attackGoal; ag.y = 0;
            target = new Vector3(Mathf.Lerp(p.x, ag.x, 0.45f), 0, Rink.Center.z + (Rink.Center.z - p.z) * 0.6f);
            if (Vector3.Distance(me, target) < 80f) target = p;
            lined = false;
        }

        // Claw: carrying the puck -> drive at the goal (the tool code below shoots when aimed).
        if (tools == null) tools = GetComponent<RobotTools>();
        bool carry = tools != null && tools.Holding;
        if (carry)
        {
            // Shoot from the slot in front of the net. A robot that carried the puck down beside the net or past
            // the goal line can't turn to face the goal there (the aim point sits inside its turning circle), so it
            // backs out to the slot first; hysteresis keeps it from flip-flopping.
            Vector3 into = aim - Rink.Center; into.y = 0; into.Normalize();          // rink centre -> into the net
            float depth = Vector3.Dot(me - aim, into);                                // 0 on the goal line, < 0 in front
            if (depth > -TooDeep) backingOut = true;
            else if (depth < -SlotDepth + 60f) backingOut = false;
            target = backingOut ? aim - into * SlotDepth : aim;
            lined = !backingOut; defend = false;
        }
        else backingOut = false;

        // Never loiter in our own net: drive back out in front of it.
        bool inNet = Vector3.Dot(me - og, outward) > -40f;
        if (inNet) { target = og - outward * 260f; lined = false; }

        Mode = inNet ? "exit" : carry ? (backingOut ? "carry-out" : "carry") : role == Role.Support && puckDist > 300f ? "support" : defend ? "defend" : danger ? "goal-side" : !room ? (ramHome ? "goal-side" : "ram") : lined ? "charge" : wrongSide ? "around" : "behind";

        target = AvoidObstacles(me, target);

        target.x = Mathf.Clamp(target.x, Rink.MinX + 60f, Rink.MaxX - 60f);
        target.z = Mathf.Clamp(target.z, Rink.MinZ + 60f, Rink.MaxZ - 60f);
        target = RinkBuilder.ClampInside(target, 70f);   // the corners are round

        // Reflex (no reaction delay): about to bump the puck toward our own net -> sidestep and ease off.
        bool reflex = false;
        {
            Vector3 rp = PuckPos; rp.y = 0;
            Vector3 toP = rp - me; float dp = toP.magnitude;
            Vector3 myV = body ? body.linearVelocity : Vector3.zero; myV.y = 0;
            if (!carry && dp < 260f && dp > 1f && myV.magnitude > 120f && Vector3.Dot(myV.normalized, toP / dp) > 0.5f
                && Vector3.Dot(toP / dp, (og - rp).normalized) > 0.35f)
            {
                // Go past the puck on its far side (toward our net), not into it.
                Vector3 side = Vector3.Cross(Vector3.up, toP / dp);
                float s = Vector3.Dot(me - rp, side) >= 0f ? 1f : -1f;   // the side we're already on
                target = RinkBuilder.ClampInside(rp + side * s * 190f + (og - rp).normalized * 150f, 70f);
                reflex = true; lined = false;
            }
        }
        if (reflex) Mode = "dodge";

        // Goalkeeper reflex (real puck, no reaction delay): puck close to our net and drifting in ->
        // block the goal line between the puck and the net.
        bool keeper = false;
        if (puckBody != null)
        {
            Vector3 rp = PuckPos; rp.y = 0; Vector3 rv = puckBody.linearVelocity; rv.y = 0;
            Vector3 toNet = og - rp; float dn = toNet.magnitude;
            bool chance = !carry && dn < 520f && Vector3.Dot(rv, toNet / Mathf.Max(dn, 1f)) > 100f && Vector3.Distance(me, og) > Vector3.Distance(rp, og) - 30f;
            if (chance && !keeperWas && now - keeperEnded > ChanceGap) { keeperGo = Roll() < reflexChance; KeeperChances++; if (keeperGo) KeeperTriggers++; }
            if (!chance && keeperWas) keeperEnded = now;
            keeperWas = chance;
            if (chance && keeperGo)
            {
                Vector3 block = og - outward * 70f + Vector3.forward * Mathf.Clamp(rp.z - og.z, -200f, 200f);
                // Reach the block point around the puck's far side, never through it.
                target = RinkBuilder.ClampInside(GoalSide(me, rp, (og - rp).normalized) * 0.4f + block * 0.6f, 60f);
                keeper = true; lined = false; Mode = "keeper";
            }
        }

        // Fácil's own-net guard (real puck, no delay): about to touch the puck from its far side, so the
        // knock would send it toward our net -> go round it on the goal side, and brake if the touch is close.
        int guard = ownNetGuard && !carry && !lined ? OwnNetGuard(me, og, ref target) : 0;
        if (guard > 0) Mode = "guard";
        Target = target;

        Vector3 to = target - me;
        float angle = Vector3.SignedAngle(fwd, to, up);
        float turn = Mathf.Clamp(angle / 25f, -1f, 1f);
        float drive = Mathf.Abs(angle) < 50f ? 1f : Mathf.Abs(angle) < 100f ? 0.45f : 0.15f;
        if (to.magnitude < 60f && !lined) drive *= 0.4f;
        // Turning circle at full speed is ~vel/turnRate; slow down when the target is inside it.
        float turnRadius = GameConfig.speed * speedFraction * 0.02f / (Mathf.Max(1, GameConfig.rotation) * Mathf.Deg2Rad);   // rotation = deg per 50 Hz step
        if (Mathf.Abs(angle) > 30f && to.magnitude < turnRadius * 1.6f) drive *= 0.35f;
        if (reflex) drive = Mathf.Max(drive, 0.8f);   // overtake, don't hang back
        if (keeper) drive = Mathf.Max(drive, 0.9f);

        // Swinging around the puck on low grip: ease off close to it, or the slide knocks it toward our own net.
        if (Mode == "around" && RobotMotor.Grip < 0.5f && Vector3.Distance(me, p) < 320f) drive = Mathf.Min(drive, 0.55f);
        // Fácil (guard on) arrives at its setup spot slowly instead of crashing into the puck: a blind hit
        // into a corner or a goal frame is how a rebound runs the length of the rink into our net.
        if (ownNetGuard && Mode == "behind" && Vector3.Distance(me, p) < 350f && pv.magnitude < 150f) drive = Mathf.Min(drive, 0.4f);
        if (guard == 1) drive = Mathf.Min(drive, 0.35f);
        else if (guard == 2) { float vf = body ? Vector3.Dot(body.linearVelocity, fwd) : 0f; drive = Mathf.Abs(vf) > 40f ? -Mathf.Sign(vf) : 0f; }   // brake

        // Never overrun our own goal line: racing back (defend, dodge, keeper) at full speed, a robot on ice
        // (a third of the grip) slides ~400 units before it stops and shoves the puck into its own net.
        // Lift off once the stopping distance, from the real grip, reaches the room left before the line.
        if (!carry && body)
        {
            Vector3 v = body.linearVelocity; v.y = 0;
            float vOut = Vector3.Dot(v, outward);                                   // speed toward our goal line
            if (vOut > 150f)
            {
                if (mover == null) mover = GetComponent<RobotMotor>();
                float grip = Mathf.Lerp(0.35f, 1f, RobotMotor.Grip) * (mover ? mover.gripMul : 1f);
                float brake = 2.2f * GameConfig.speed * (mover ? mover.speedMul : 1f) * grip;   // RobotMotor coast decel
                float lineRoom = Vector3.Dot(og - me, outward) - 120f;                // stop a bit in front of the line
                if (vOut * vOut / (2f * Mathf.Max(brake, 1f)) > lineRoom && Vector3.Dot(fwd, outward) > 0f) drive = 0f;
            }
        }

        // Unstick: pinned against a wall or the other robot.
        float moved = (me - lastPos).magnitude / Mathf.Max(Time.fixedDeltaTime, 1e-4f);
        lastPos = me;
        stuckTime = (drive > 0.4f && moved < 60f) ? stuckTime + Time.fixedDeltaTime : 0f;
        if (stuckTime > 0.8f) { reverseUntil = now + 0.5f; stuckTime = 0; }
        if (now < reverseUntil) { drive = -1f; turn = 0.6f; }

        // Tool use.
        Vector3 agp = attackGoal; agp.y = 0;
        bool aimed = Vector3.Angle(fwd, aim - me) < 12f;
        float toGoal = Vector3.Distance(me, agp);
        bool act = false;
        if (tools != null && now >= reverseUntil)
            switch (tools.Tool)
            {
                case RobotTool.Kicker: act = aimed && toGoal < 1300f * Rink.Scale.x && tools.InPocket(PuckPos, 1.25f) && LaneOpen(me, aim); break;
                case RobotTool.Claw: act = tools.Holding && aimed && toGoal < 850f * Rink.Scale.x && LaneOpen(me, aim); break;
                case RobotTool.Booster: act = (Mode == "charge" || Mode == "defend" || Mode == "behind" || Mode == "carry") && Mathf.Abs(angle) < 8f && to.magnitude > 450f; break;
            }
        Action = act;

        Drive = drive * ((sprint || keeper) && role != Role.Defend ? Mathf.Max(speedFraction, sprintFraction) : speedFraction);
        Turn = turn;
    }
}
