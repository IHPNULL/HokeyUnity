using UnityEngine;

// Online joiner: the robots and the puck stop simulating and ease toward the host's snapshots
// (~25 a second; frames are faster).
public class RemoteView
{
    readonly TeamRoster roster;
    readonly GameObject puck;
    readonly Vector3[] netPos = new Vector3[7]; readonly Quaternion[] netRot = new Quaternion[7];
    // Impact spin in each robot's heading: the latest from the host, and eased with the same rate as
    // the pose, so the camera (RobotCameraRig) takes out exactly the spin the shown pose has.
    readonly float[] netImpactYaw = new float[6], shownImpactYaw = new float[6];

    public bool On { get; private set; }
    public bool HasPose { get; private set; }

    public RemoteView(TeamRoster roster, GameObject puck) { this.roster = roster; this.puck = puck; }

    GameObject Robot(int i) => roster.Robot(i / 3, i % 3);

    // The impact spin in this robot's shown heading (0 if it isn't one of the six).
    public float ImpactYaw(Transform robot)
    {
        for (int i = 0; i < 6; i++) if (Robot(i).transform == robot) return shownImpactYaw[i];
        return 0f;
    }

    public void Set(bool on)
    {
        On = on; HasPose = false;
        for (int i = 0; i < 6; i++)
        {
            var r = Robot(i);
            var rb = r.GetComponent<Rigidbody>();
            rb.isKinematic = on; rb.interpolation = on ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
            foreach (var b in new Behaviour[] { r.GetComponent<RobotMotor>(), r.GetComponent<RobotTools>() }) if (b) b.enabled = !on;
            if (r.TryGetComponent(out AIRobotInput a)) a.enabled = false;
        }
        var prb = puck.GetComponent<Rigidbody>();
        prb.isKinematic = on; prb.interpolation = on ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
        if (puck.TryGetComponent(out Puck pk)) pk.enabled = !on;
    }

    public void Apply(NetSession.RobotState[] robots, Vector3 puckPos, Quaternion puckRot)
    {
        for (int i = 0; i < 6; i++)
        {
            var r = Robot(i);
            if (r.activeSelf != robots[i].active) r.SetActive(robots[i].active);
            netPos[i] = robots[i].pos; netRot[i] = robots[i].rot;
            if (r.TryGetComponent(out RobotTools tl))
            {
                if (tl.flames != null) foreach (var f in tl.flames) if (f) f.gameObject.SetActive(robots[i].boost);
                tl.SetNetState(robots[i].cooldown, robots[i].holding);   // the HUD chip reads these
            }
            netImpactYaw[i] = robots[i].impactYaw;
        }
        netPos[6] = puckPos; netRot[6] = puckRot;
        if (!HasPose) { HasPose = true; Smooth(1f); }
    }

    // Ease toward the latest snapshot.
    public void Smooth(float k = -1f)
    {
        if (!HasPose) return;
        if (k < 0) k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f);
        for (int i = 0; i < 7; i++)
        {
            var tr = i < 6 ? Robot(i).transform : puck.transform;
            tr.SetPositionAndRotation(Vector3.Lerp(tr.position, netPos[i], k), Quaternion.Slerp(tr.rotation, netRot[i], k));
            if (i < 6) shownImpactYaw[i] = Mathf.Lerp(shownImpactYaw[i], netImpactYaw[i], k);
        }
    }
}
