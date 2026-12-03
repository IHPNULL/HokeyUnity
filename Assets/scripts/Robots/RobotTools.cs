using System.Collections.Generic;
using UnityEngine;

// The robot's tool in play, plus strength on puck hits. Reads RobotMotor.Action (keyboard or AI)
// and triggers on the press. Positions are in the chassis' local frame (see RobotLoadout).
public class RobotTools : MonoBehaviour
{
    public RobotSpec spec;
    public RobotTool Tool => spec ? spec.tool : RobotTool.None;
    public float Cooldown => Mathf.Max(0f, readyAt - Time.time);
    public bool Holding { get; private set; }      // Claw: puck in the cradle
    // Claw: the puck sits deep in the pocket, carried or not (a robot standing still with the puck
    // in its claw isn't Holding: the cradle only carries while driving). Host; DISCO PRESO reads it.
    public bool InClaw { get; private set; }
    public int Uses { get; private set; }
    public int Grabs { get; private set; }         // Claw: catches (for tests)
    float heldAt = -10f;          // for tests

    [System.NonSerialized] public Vector3 originalScale; [System.NonSerialized] public bool originalSet;   // RobotLoadout
    [System.NonSerialized] public Transform kickPlate;
    [System.NonSerialized] public List<Renderer> flames;

    RobotMotor mover; Rigidbody body, puckRb;
    bool lastAction; float readyAt, kickAnimUntil, releasedAt = -10f;
    Vector3 plateRest;

    const float BoostTime = 0.7f, BoostCooldown = 3f, KickCooldown = 1f, KickMissCooldown = 0.4f, ClawCooldown = 0.6f;

    // Online joiner: the tools don't run here (the host's do); each snapshot sets the state the
    // HUD chip reads (Cooldown, Holding), so the chip works the same as on the host.
    public void SetNetState(float cooldown, bool holding)
    {
        readyAt = Time.time + Mathf.Max(0f, cooldown);
        Holding = holding;
    }

    public void Setup(RobotSpec s)
    {
        spec = s; readyAt = 0; Holding = InClaw = false; lastAction = false;
        mover = GetComponent<RobotMotor>(); body = GetComponent<Rigidbody>();
    }

    Rigidbody FindPuck()
    {
        if (puckRb) return puckRb;
        var p = FindAnyObjectByType<Puck>(FindObjectsInactive.Exclude);
        if (p) puckRb = p.GetComponent<Rigidbody>();
        return puckRb;
    }

    // World point of the puck's resting spot in the pocket / just ahead of the arms.
    Vector3 Local(float x, float y) => body.position + body.rotation * Vector3.Scale(new Vector3(x, y, 0f), transform.lossyScale);
    Vector3 Forward { get { var f = body.rotation * Vector3.down; f.y = 0; return f.normalized; } }

    void FixedUpdate()
    {
        if (spec == null || mover == null) return;
        bool action = mover.Action && !RobotMotor.Frozen;
        if (action && !lastAction) Trigger();
        lastAction = action;

        if (Tool == RobotTool.Claw) Cradle();
        if (Tool == RobotTool.Booster && flames != null) foreach (var f in flames) if (f) f.gameObject.SetActive(mover.Boosting);
        if (kickPlate)
        {
            if (plateRest == Vector3.zero) plateRest = kickPlate.localPosition;
            kickPlate.localPosition = plateRest + (Time.time < kickAnimUntil ? new Vector3(0, -0.35f, 0) : Vector3.zero);
        }
    }

    // Fire the tool now (the key press; tests call it directly).
    public void Trigger()
    {
        if (Time.time < readyAt || RobotMotor.Frozen) return;
        var p = FindPuck();
        switch (Tool)
        {
            case RobotTool.Booster:
                mover.boostUntil = Time.time + BoostTime; readyAt = Time.time + BoostCooldown; Uses++;
                break;
            case RobotTool.Kicker:
                kickAnimUntil = Time.time + 0.12f; Uses++;
                // A miss only costs a short cooldown, and the dry clack says the kick happened.
                if (p && InPocket(p.position, 1.25f)) { readyAt = Time.time + KickCooldown; Shoot(p, 1900f); }
                else { readyAt = Time.time + KickMissCooldown; GameSfxHook.From = gameObject; GameSfxHook.Whiff?.Invoke(body.position); GameSfxHook.From = null; }
                break;
            case RobotTool.Claw:
                if (Holding && p) { Shoot(p, 1300f); Holding = false; releasedAt = Time.time; readyAt = Time.time + ClawCooldown; Uses++; }
                break;
        }
    }

    void Shoot(Rigidbody p, float speed)
    {
        Vector3 v = Forward * speed * spec.strength + Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up) * 0.5f;
        v.y = 0;
        p.linearVelocity = v;
        GameSfxHook.Kick?.Invoke(p.position);
    }

    // Is the point inside the pocket between the arms (reach scales the depth past the arm tips)?
    public bool InPocket(Vector3 world, float reach = 1f)
    {
        var l = transform.InverseTransformPoint(world);   // chassis local (scale removed)
        return Mathf.Abs(l.x) < RobotLoadout.ArmInner + 0.05f && l.y < PocketBack + 0.05f && l.y > RobotLoadout.ArmTip * reach - 0.1f;
    }

    // Back wall of this robot's pocket (chassis local y) and where a puck resting against it sits.
    public float PocketBack => RobotLoadout.BackFor(Tool);
    public float CradleY => PocketBack - 0.32f;

    // Claw: a puck in the pocket follows the robot while it isn't turning hard or getting hit.
    void Cradle()
    {
        var p = FindPuck(); if (!p || RobotMotor.Frozen) { Holding = InClaw = false; return; }
        if (Time.time - releasedAt < ClawCooldown) { Holding = InClaw = false; return; }
        Vector3 rv = body.linearVelocity; rv.y = 0;
        Vector3 pv = p.linearVelocity; pv.y = 0;
        // Only a puck deep in the pocket, while the robot is really driving (pinned against the
        // boards the cradle would just squeeze the puck out sideways).
        var l = transform.InverseTransformPoint(p.position);
        bool inside = InPocket(p.position) && l.y > PocketBack - 0.55f;
        InClaw = inside;
        float spin = Mathf.Abs(mover.Vertical) * GameConfig.rotation * mover.turnMul;   // deg per 50 Hz step
        bool slip = (pv - rv).magnitude > 1100f || spin > 7.5f || rv.magnitude < 120f;
        if (!inside || slip) { Holding = false; return; }
        if (!Holding && Time.time - heldAt > 0.4f) { Grabs++; GameSfxHook.From = gameObject; GameSfxHook.Grab?.Invoke(p.position); GameSfxHook.From = null; }   // a fresh catch, not a flicker
        Holding = true; heldAt = Time.time;
        // Pull the puck to the cradle spot (just ahead of the body front) and carry it.
        Vector3 spot = Local(0f, CradleY); spot.y = p.position.y;
        Vector3 want = rv + Vector3.ClampMagnitude((spot - p.position) * 10f, 300f);
        Vector3 nv = Vector3.Lerp(pv, want, 0.35f); nv.y = p.linearVelocity.y;
        p.linearVelocity = nv;
    }

    // Strength: harder hits on the puck from the robot's body.
    void OnCollisionEnter(Collision c)
    {
        if (spec == null || c.rigidbody == null || c.rigidbody.GetComponent<Puck>() == null) return;
        if (Mathf.Approximately(spec.strength, 1f) || Tool == RobotTool.Claw && Holding) return;
        Vector3 away = c.rigidbody.position - body.position; away.y = 0;   // robot -> puck
        float hit = c.relativeVelocity.magnitude;
        if (hit <= 150f || away.sqrMagnitude < 1f) return;
        c.rigidbody.AddForce(away.normalized * hit * (spec.strength - 1f) * 0.6f, ForceMode.VelocityChange);
    }
}

// Optional sound hook (GameSfx sets it) so the tool code doesn't depend on the audio code.
// From: the robot whose tool fired the sound (set just before Whiff / Grab are invoked).
public static class GameSfxHook { public static System.Action<Vector3> Kick, Whiff, Grab; public static GameObject From; }
