using UnityEngine;

// Shared particle effects, built in code once per scene: crash sparks, skid spray, kicker flash,
// goal confetti. Particle systems only emit on request (no continuous emission), so every burst
// reuses the same pooled particles; nothing is created per effect.
public static class FxPool
{
    static ParticleSystem sparks, spray, flash, confetti;
    static Material additive, alpha, paper;
    static Texture2D dot, paperTex;
    static FxTicker ticker;

    public static int SparkCount => sparks ? sparks.particleCount : 0;   // tests
    public static int SprayCount => spray ? spray.particleCount : 0;

    public static Material Additive { get { Ensure(); return additive; } }

    static void Ensure()
    {
        if (sparks && spray && flash && confetti && ticker) return;
        if (dot == null) dot = SoftDot();
        if (paperTex == null) paperTex = PaperChip();
        if (additive == null) additive = Mat("Fx/FxAdditive", dot);
        if (alpha == null) alpha = Mat("Fx/FxAlpha", dot);
        if (paper == null) { paper = Mat("Fx/FxAlpha", paperTex); paper.name = "Paper confetti"; paper.SetFloat("_Cull", 0f); }   // both sides of the paper
        var root = GameObject.Find("Fx Pool") ?? new GameObject("Fx Pool");
        if (!sparks) sparks = Make(root.transform, "Sparks", additive, 600, 0.12f, true);
        if (!spray) spray = Make(root.transform, "Spray", alpha, 600, 0.02f, false);
        if (!flash) flash = Make(root.transform, "Flash", additive, 32, 0f, false);
        if (!confetti) confetti = MakeConfetti(root.transform);
        if (!ticker && !root.TryGetComponent(out ticker)) ticker = root.AddComponent<FxTicker>();
    }

    static Material Mat(string res, Texture2D tex)
    {
        var src = Resources.Load<Material>(res);
        var m = src ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
        m.SetTexture("_BaseMap", tex);
        return m;
    }

    static ParticleSystem Make(Transform root, string name, Material m, int max, float gravity, bool stretch)
    {
        var go = new GameObject(name); go.transform.SetParent(root, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false; main.playOnAwake = false; main.maxParticles = max;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = gravity;            // Physics.gravity is 5000 here
        main.startSpeed = 0f; main.startLifetime = 0.5f;
        var em = ps.emission; em.enabled = false;
        var shape = ps.shape; shape.enabled = false;
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                  new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = m;
        r.renderMode = stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
        if (stretch) { r.velocityScale = 0.035f; r.lengthScale = 1f; }
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();
        return ps;
    }

    // Crash sparks at a contact point; strength 0..1.
    public static void Sparks(Vector3 at, Vector3 normal, float strength)
    {
        Ensure();
        int n = Mathf.RoundToInt(Mathf.Lerp(8, 40, strength));
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < n; i++)
        {
            var dir = (normal.normalized * 0.6f + Random.onUnitSphere + Vector3.up * 0.5f).normalized;
            ep.position = at; ep.velocity = dir * Random.Range(400f, 1300f) * (0.5f + strength);
            ep.startLifetime = Random.Range(0.2f, 0.5f); ep.startSize = Random.Range(4f, 9f);
            ep.startColor = Color.Lerp(new Color(1f, 0.85f, 0.4f), new Color(1f, 0.45f, 0.1f), Random.value);
            sparks.Emit(ep, 1);
        }
    }

    // Skid spray / dust puffs.
    public static void Spray(Vector3 at, Vector3 away, Color color, int n)
    {
        Ensure();
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < n; i++)
        {
            ep.position = at + Random.insideUnitSphere * 10f;
            ep.velocity = (away.normalized * Random.Range(80f, 260f)) + Vector3.up * Random.Range(40f, 140f) + Random.insideUnitSphere * 50f;
            ep.startLifetime = Random.Range(0.35f, 0.8f); ep.startSize = Random.Range(18f, 40f);
            ep.startColor = color;
            spray.Emit(ep, 1);
        }
    }

    // A short bright flash (kicker).
    public static void Flash(Vector3 at, Color color)
    {
        Ensure();
        var ep = new ParticleSystem.EmitParams { position = at, startLifetime = 0.12f, startSize = 140f, startColor = color, velocity = Vector3.zero };
        flash.Emit(ep, 1);
        Sparks(at, Vector3.up, 0.3f);
    }

    // ---- the goal moment ---------------------------------------------------------------------
    // Flat paper confetti (art direction v3: paper and ink, no glow): small card strips with an ink
    // outline, unlit, opaque, in the scoring team's colour with a few plain paper ones. They flip in
    // 3D as they fall, so they flutter like paper, and shrink away at the end instead of fading.
    public const int GoalBurstPieces = 90;
    public const float GoalBurstLife = 2.6f;   // longest piece, seconds
    public static readonly Color PaperColor = new Color(0.953f, 0.937f, 0.902f);   // Papel #F3EFE6
    public static readonly Color GoalFlashColor = new Color(1f, 0.882f, 0.302f);   // Amarelo Centelha #FFE14D: the goal
    public static ParticleSystem Confetti { get { Ensure(); return confetti; } }   // tests
    public static int ConfettiCount => confetti ? confetti.particleCount : 0;
    public static int GoalBursts { get; private set; }

    static ParticleSystem MakeConfetti(Transform root)
    {
        var go = new GameObject("Goal Confetti"); go.transform.SetParent(root, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false; main.playOnAwake = false; main.maxParticles = GoalBurstPieces * 3;   // overlapping bursts reuse the pool
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0.07f;              // Physics.gravity is 5000 here: ~350/s², drag makes it drift down
        main.startSpeed = 0f; main.startLifetime = 2f;
        main.startRotation3D = true; main.startSize3D = true;
        var em = ps.emission; em.enabled = false;
        var shape = ps.shape; shape.enabled = false;
        var drag = ps.limitVelocityOverLifetime; drag.enabled = true; drag.limit = 100000f; drag.drag = 3.6f;
        drag.multiplyDragByParticleSize = false; drag.multiplyDragByParticleVelocity = false;
        var rot = ps.rotationOverLifetime; rot.enabled = true; rot.separateAxes = true;
        rot.x = new ParticleSystem.MinMaxCurve(-9f, 9f); rot.y = new ParticleSystem.MinMaxCurve(-6f, 6f); rot.z = new ParticleSystem.MinMaxCurve(-4f, 4f);
        var size = ps.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0f)));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = paper;
        r.renderMode = ParticleSystemRenderMode.Mesh;
        r.mesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        r.alignment = ParticleSystemRenderSpace.World;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play();
        return ps;
    }

    // Confetti out of a net: a fountain up and along the goal mouth, only a little toward the rink.
    // The goal camera (RobotCameraRig) sits on the rink side of the net, so pieces thrown outward
    // flew past its lens as big slabs; kept over the net they stay in its frame.
    // teamColor = the scoring team.
    public static void GoalBurst(Vector3 at, Vector3 outward, Color teamColor)
    {
        Ensure();
        GoalBursts++;
        outward.y = 0; outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : Vector3.zero;
        var along = Vector3.Cross(Vector3.up, outward);   // across the goal mouth
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < GoalBurstPieces; i++)
        {
            var dir = (outward * Random.Range(0f, 0.3f) + along * Random.Range(-0.7f, 0.7f) + Vector3.up * Random.Range(1f, 1.6f) + Random.insideUnitSphere * 0.3f).normalized;
            ep.position = at + Vector3.up * 30f + Random.insideUnitSphere * 25f;
            ep.velocity = dir * Random.Range(300f, 620f);   // peaks ~100-170 over the crossbar, inside the goal view
            ep.startLifetime = Random.Range(1.7f, GoalBurstLife);
            float len = Random.Range(18f, 30f);
            ep.startSize3D = new Vector3(len, len * Random.Range(0.45f, 0.7f), 1f);
            ep.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
            ep.startColor = i % 5 == 4 ? PaperColor : teamColor;   // one in five is plain paper
            confetti.Emit(ep, 1);
        }
    }

    // The scored-on goal blinks Centelha three times over ~1 s (flat colour, no emission), then back to normal.
    public const float FrameFlashTime = 0.95f;
    public static bool FrameFlashing => ticker && ticker.FlashOn;   // tests
    public static void GoalFrameFlash(Transform frame)
    {
        Ensure();
        ticker.Flash(frame.GetComponentsInChildren<Renderer>(), GoalFlashColor);
    }

    // A card chip: white fill with a 2 px ink (Graxa #050F1F) outline. The particle colour tints the
    // fill; the ink stays nearly black.
    static Texture2D PaperChip()
    {
        const int N = 16;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point, name = "Paper chip" };
        var ink = new Color(0.02f, 0.06f, 0.12f, 1f);
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
                px[y * N + x] = x < 2 || y < 2 || x >= N - 2 || y >= N - 2 ? ink : Color.white;
        t.SetPixels(px); t.Apply();
        return t;
    }

    static Texture2D SoftDot()
    {
        const int N = 32;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Soft dot" };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(N / 2f, N / 2f)) / (N / 2f);
                float a = Mathf.Clamp01(1f - d); a *= a;
                px[y * N + x] = new Color(1, 1, 1, a);
            }
        t.SetPixels(px); t.Apply();
        return t;
    }
}
