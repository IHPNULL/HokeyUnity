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
    const float GuardHorizon = 0.7f, GuardReach = 150f, GuardBrakeTime = 0.35f, GuardHeadOn = 70f;
    // Centre-to-centre distance at which the robot (claw arms included, size 1) and the puck touch.
    const float GuardContact = 125f;
    // Racing a puck back: from the defend threshold, to RaceSlot in front of our goal line; cuts across its
    // path once RaceCut ahead of it, and is done RaceDone ahead (then the normal goal-side play faces it).
    const float RaceSpeed = 350f, RaceSlot = 250f, RaceCut = 150f, RaceDone = 350f, RaceStop = 300f;
    bool racing, raceCut;   // raceCut: got ahead and cut across; stays so until the race ends

    int OwnNetGuard(Vector3 me, Vector3 og, bool race, ref Vector3 target)
    {
        if (puckBody == null || body == null) return 0;
        Vector3 rp = puckBody.position; rp.y = 0;
        Vector3 rel = body.linearVelocity - puckBody.linearVelocity; rel.y = 0;   // robot, seen from the puck
        Vector3 d = rp - me; float dist = d.magnitude;
        if (dist < 1f) return 0;
        Vector3 toOwn = (og - rp).normalized;
        float berth = Mathf.Lerp(1.55f, 1f, RobotMotor.Grip);              // slides wider on ice
        float reach = GuardReach * Mathf.Max(1f, Size) * berth;
        // The puck is already running at our net and we're behind it: race it back on a line beside its path
        // (4 = sprint, unless that way touches the puck toward our net), and once a robot length ahead of it,
        // cut across in front of it (5 = sprint, stopping on the spot). Seen 0.4 s late the puck looks behind
        // us, so Fácil stopped to set up behind it, or shadowed it from beside, while the real one slid the
        // length of the rink into our net; chasing it straight from behind pushes it in.
        Vector3 rpv = puckBody.linearVelocity; rpv.y = 0;
        float runSpeed = Vector3.Dot(rpv, toOwn);
        Vector3 run = rpv.sqrMagnitude > 1f ? rpv.normalized : toOwn;
        float ahead = Vector3.Dot(me - rp, run);                               // how far we're ahead of it on its run
        racing = race && (racing ? runSpeed > RaceSpeed * 0.6f && ahead < RaceDone : runSpeed > RaceSpeed && ahead < 40f);
        if (!racing) raceCut = false;
        else if (ahead >= RaceCut) raceCut = true;   // once ahead, stay ahead: the puck closing back in on the spot
                                                     // flipped it back to sprinting beside it, past the spot
        if (racing)
        {
            // Where its run crosses the slot in front of our net (or the slot itself if it's running wide).
            Vector3 outward = (og - Rink.Center).normalized;
            float toward = Vector3.Dot(run, outward);
            Vector3 block = toward > 0.2f ? rp + run * Mathf.Max(0f, (Vector3.Dot(og - rp, outward) - RaceSlot) / toward)
                                          : og - outward * RaceSlot + Vector3.forward * Mathf.Clamp(rp.z - og.z, -180f, 180f);
            block = RinkBuilder.ClampInside(block, 90f);
            Vector3 across = Vector3.Cross(Vector3.up, run);
            float rs = Vector3.Dot(me - rp, across) >= 0f ? 1f : -1f;
            Vector3 lane = across * rs * (reach + 90f);
            if (!Clear(rp, lane, lane.magnitude + RobotBack)) lane = -lane;   // boards on our side: the other side
            // Beside its path while behind it, closing in on the block spot as the puck nears it; once ahead of
            // it, straight to the block spot, across its path.
            float near = Mathf.Clamp01(Vector3.Distance(block, rp) / 800f);
            Vector3 line = !raceCut ? block + lane * near : block;
            target = RinkBuilder.ClampInside(line, 70f);   // then checked like any other way (below)
        }
        int none = racing ? (!raceCut ? 4 : 5) : 0;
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
        // Nose up against the puck, about to drive into it: from a near standstill the slide check sees
        // nothing coming, then the robot pulls away into the puck within a few steps.
        float contactR = GuardContact * Mathf.Max(1f, Size);
        Vector3 nose = body.rotation * Vector3.down; nose.y = 0; nose.Normalize();
        bool pressing = dist < contactR + 60f && Vector3.Dot(d, nose) > 0f && Mathf.Abs(Vector3.Dot(d, Vector3.Cross(Vector3.up, nose))) < contactR * 0.9f;
        if (!pathHits && !slideHits && !pressing) return none;
        // When we'd actually touch it, sliding as now: the closest approach above is measured centre to
        // centre, so it comes well after the touch (a robot already touching the puck still showed ~0.4 s to
        // go and never braked), and a dead-centre hit (miss ~0) gave it no contact normal at all.
        float closingV = Vector3.Dot(rel, d / dist);
        // The stricter stops below count where a knock can reach our net: anywhere on low grip (Gelo, where
        // the puck slides the length of the rink), outside the attacking third elsewhere. Braking at every
        // touch in the attacking third kept Fácil from scoring on Fábrica.
        Vector3 ag = attackGoal; ag.y = 0; Vector3 axisOut = (og - Rink.Center).normalized;
        bool reachable = RobotMotor.Grip < 0.5f || Vector3.Dot(og - rp, axisOut) < Vector3.Dot(og - ag, axisOut) * (2f / 3f);
        float th = float.MaxValue;
        if (slideHits)
        {
            float b = Vector3.Dot(d, rel), rr = rel.sqrMagnitude, disc = b * b - rr * (dist * dist - contactR * contactR);
            if (dist <= contactR) th = 0f;
            else if (disc >= 0f && b > 0f) th = (b - Mathf.Sqrt(disc)) / rr;
        }
        bool touch = th <= GuardHorizon;
        // Where the knock sends the puck: between the contact normal (robot -> puck) and the way the robot
        // is going (on ice a glancing touch still drags the puck along with the slide).
        Vector3 n = slideHits ? rp - (touch ? me + rel * th : at) : pathHits ? rp - pathAt : d;
        n = n.sqrMagnitude > 25f ? n.normalized : d / dist;
        Vector3 going = slideHits ? rel.normalized : pathHits ? seg / Mathf.Max(len, 1f) : nose;
        Vector3 knock = (n + going).normalized;
        // Toward our net, or a hard knock into the boards or a goal frame that comes back at it.
        bool home = Vector3.Dot(knock, toOwn) >= 0.15f
                 || slideHits && Vector3.Dot(rel, d / dist) > 250f && BouncesHome(rp, knock, og);
        // Sliding nearly head-on into the puck (within the claw's mouth): the puck glances off an arm or the
        // pocket wall, which the knock above doesn't model, and it came out toward our net. Brake (2) and
        // let it come, unless the knock clearly sends it away from our net.
        bool headOn = slideHits && miss < GuardHeadOn && closingV > 150f && Vector3.Dot(knock, toOwn) > -0.8f;
        // Any touch at speed within the brake time that doesn't clearly send the puck away from our net:
        // brake. On Gelo the robot slid into a puck drifting across its way to the setup spot at the
        // slow-approach 300 units/s, and the puck came off a claw arm toward our net.
        bool hard = reachable && touch && th < GuardBrakeTime && closingV > 150f && Vector3.Dot(knock, toOwn) > -0.5f;
        if (!home) return headOn || hard ? 2 : none;
        // Round the puck on the side we're already on, past it toward our net (where it will be in a
        // moment, so a puck drifting away doesn't keep us trailing behind it).
        Vector3 pv = puckBody.linearVelocity; pv.y = 0;
        Vector3 lead = RinkBuilder.ClampInside(rp + pv * 0.4f, 40f); lead.y = 0;
        Vector3 side = Vector3.Cross(Vector3.up, toOwn);
        float s = Vector3.Dot(me - rp, side) >= 0f ? 1f : -1f;
        Vector3 way = lead + side * s * (reach + 90f) + toOwn * 60f;
        if (!Clear(lead, way - lead, (way - lead).magnitude + RobotBack)) way = lead - side * s * (reach + 90f) + toOwn * 60f;   // boards that side
        target = RinkBuilder.ClampInside(way, 70f);
        if (reachable && pressing && Vector3.Dot(knock, toOwn) >= 0.15f) return 2;             // don't pull away into it: turn first
        if (!slideHits) return 3;                                                  // only the plan was wrong: new way, full speed
        if (miss < reach * 0.8f && Vector3.Dot(d, rel) / Mathf.Max(rel.sqrMagnitude, 1f) < GuardBrakeTime) return 2;
        if (reachable && touch && th < GuardBrakeTime && closingV > 100f) return 2;            // the touch itself is that close
        return closingV > 200f ? 1 : 3;   // closing fast: ease off; alongside a drifting puck: overtake it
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
    const float MaxShotAngle = 40f;   // Fácil: widest angle off the rink axis it shoots from
    const float SlowApproach = 300f;  // Fácil: slows into its setup spot behind a puck slower than this
    const float CarryCrawl = 200f;    // Fácil: slowest it drives with the puck in the claw (RobotTools holds from 120)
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
            // Fácil (guard on) also comes round to the slot from out wide: a shot from beside the net hits
            // the frame or the end boards and the rebound runs the length of the rink into our net.
            if (ownNetGuard && Vector3.Angle(aim - me, into) > MaxShotAngle) backingOut = true;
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
        if (!ownNetGuard || carry || lined) racing = raceCut = false;
        int guard = ownNetGuard && !carry && !lined ? OwnNetGuard(me, og, !keeper, ref target) : 0;
        if (guard > 0) { Mode = guard >= 4 ? "race" : "guard"; target = RinkBuilder.ClampInside(AvoidObstacles(me, target), 70f); }   // round the Fábrica pillars too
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
        // Fácil turning round with the puck in the claw: at its top speed the 0.15 crawl is under the cradle's
        // 120 units/s, so the puck dropped out, the own-net guard steered it on, the claw caught it again...
        // and it drifted the puck down the rink toward our own net. Keep rolling fast enough to carry it.
        if (carry && ownNetGuard)
        {
            if (mover == null) mover = GetComponent<RobotMotor>();
            drive = Mathf.Max(drive, CarryCrawl / (GameConfig.speed * speedFraction * (mover ? mover.speedMul : 1f)));
        }

        // Swinging around the puck on low grip: ease off close to it, or the slide knocks it toward our own net.
        if (Mode == "around" && RobotMotor.Grip < 0.5f && Vector3.Distance(me, p) < 320f) drive = Mathf.Min(drive, 0.55f);
        // Fácil (guard on) arrives at its setup spot slowly instead of crashing into the puck: a blind hit
        // into a corner or a goal frame is how a rebound runs the length of the rink into our net. Read from the
        // real puck, up to 300 units/s: with the late copy's step-to-step speed and a 150 limit, a puck drifting
        // on Gelo got the slow approach only on some steps, and the robot slid into it.
        Vector3 rpv0 = puckBody ? puckBody.linearVelocity : pv; rpv0.y = 0;
        if (ownNetGuard && Mode == "behind" && Vector3.Distance(me, p) < 350f && rpv0.magnitude < SlowApproach) drive = Mathf.Min(drive, 0.4f);
        if (guard == 4) { drive = Mathf.Max(drive, 0.8f); sprint = true; }   // racing the puck back: like defend
        else if (guard == 5) { sprint = true; drive = Mathf.Min(drive, Mathf.Max(0.15f, to.magnitude / RaceStop)); }   // ahead of it: stop on the spot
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
        Vector3 axis = aim - Rink.Center; axis.y = 0;
        bool ShotOk() => LaneOpen(me, aim) && !(ownNetGuard && Vector3.Angle(aim - me, axis) > MaxShotAngle);
        if (tools != null && now >= reverseUntil)
            switch (tools.Tool)
            {
                case RobotTool.Kicker: act = aimed && toGoal < 1300f * Rink.Scale.x && tools.InPocket(PuckPos, 1.25f) && ShotOk(); break;
                case RobotTool.Claw: act = tools.Holding && aimed && toGoal < 850f * Rink.Scale.x && ShotOk(); break;
                case RobotTool.Booster: act = (Mode == "charge" || Mode == "defend" || Mode == "behind" || Mode == "carry") && Mathf.Abs(angle) < 8f && to.magnitude > 450f; break;
            }
        Action = act;

        Drive = drive * ((sprint || keeper) && role != Role.Defend ? Mathf.Max(speedFraction, sprintFraction) : speedFraction);
        Turn = turn;
    }
}
