using System;
using System.Collections.Generic;
using UnityEngine;

// Every team colour in the game, in one place (Sprint 5, J1/J2). Two schemes:
//   Padrão     - brand red #F24D4D vs blue #4D94FF.
//   Daltonismo - brand Laranja Trator #F28C1A vs the same blue: apart in hue and lightness for
//                protan, deutan and tritan vision (CIEDE2000 >= 58 from the blue in each Machado
//                2009 simulation). The red team keeps its name (VERMELHO) in every text.
// Text, HUD, robot lights, arena neon, the scoreboard, markers, confetti, crowd shirts and the ice
// lines all read from here.
// Things built once (materials, UI images, particles) register with Follow() and are repainted
// live when the scheme changes (OPÇÕES > Cores dos times).
public static class TeamPalette
{
    public enum Scheme { Standard, ColourBlind }

    public static Scheme Current { get; private set; } = Scheme.Standard;
    public static event Action Changed;
    public static int Version { get; private set; }   // bumps on every change (caches compare it)

    public static void Set(Scheme s)
    {
        if (s == Current) return;
        Current = s; Version++;
        for (int i = follows.Count - 1; i >= 0; i--)
        {
            var (owner, apply) = follows[i];
            if (!owner) { follows.RemoveAt(i); continue; }
            apply();
        }
        Changed?.Invoke();
    }

    public static string SchemeName(Scheme s) => s == Scheme.ColourBlind ? "Daltonismo" : "Padrão";

    // ---- colours (sRGB) -------------------------------------------------------------------------

    static bool CB => Current == Scheme.ColourBlind;

    // HUD, text, robot lights, markers, confetti: the team's "light" colour (LDR).
    public static Color Light(bool red) => red ? (CB ? new Color(0.949f, 0.549f, 0.102f) : new Color(0.95f, 0.30f, 0.30f)) : new Color(0.30f, 0.58f, 1f);
    public static Color Red => Light(true);
    public static Color Blue => Light(false);
    public static string Hex(bool red) => ColorUtility.ToHtmlStringRGB(Light(red));
    public static string Name(bool red) => red ? "VERMELHO" : "AZUL";

    // Text on a team-coloured fill (HUD score boxes, view tags): white, or Marinho #0A1221 when the
    // fill is too light for white (the Daltonismo orange: white on it is only 2:1).
    public static readonly Color Marinho = new Color(0.039f, 0.071f, 0.129f);
    public static Color OnFill(bool red) => Vision.Contrast(Light(red), Color.white) >= 2.9f ? Color.white : Marinho;

    // Robot hull paint (deep, lit).
    public static Color Paint(bool red) => red ? (CB ? new Color(0.88f, 0.42f, 0.0f) : new Color(0.78f, 0.06f, 0.08f)) : new Color(0.06f, 0.24f, 0.95f);

    // Emissive hue for arena neon and the scoreboard LEDs; multiply by the intensity at the call site (HDR).
    public static Color Glow(bool red) => red ? (CB ? new Color(1f, 0.42f, 0.02f) : new Color(1f, 0.07f, 0.04f)) : new Color(0.08f, 0.42f, 1f);

    // Base (albedo) of neon tubes and LED frames, under their glow.
    public static Color Neon(bool red) => red ? (CB ? new Color(0.75f, 0.32f, 0.02f) : new Color(0.7f, 0.08f, 0.05f)) : new Color(0.1f, 0.3f, 0.7f);

    // Scoreboard LED digits.
    public static Color Led(bool red) => red ? (CB ? new Color(1f, 0.58f, 0.1f) : new Color(1f, 0.2f, 0.15f)) : new Color(0.2f, 0.5f, 1f);

    // Dark banner cloth hanging from the trusses (base, emission).
    public static Color Cloth(bool red) => red ? (CB ? new Color(0.22f, 0.1f, 0.01f) : new Color(0.22f, 0.025f, 0.02f)) : new Color(0.03f, 0.08f, 0.22f);
    public static Color ClothGlow(bool red) => red ? (CB ? new Color(0.2f, 0.09f, 0.01f) : new Color(0.2f, 0.02f, 0.015f)) : new Color(0.02f, 0.06f, 0.2f);

    // Fans' team shirts in the stands (whole figure, lit, no emission). Padrão = the FanRed / FanBlue
    // assets' colours; Daltonismo = the deep robot orange.
    public static Color Shirt(bool red) => red ? (CB ? new Color(0.88f, 0.42f, 0.0f) : new Color(0.78f, 0.1f, 0.08f)) : new Color(0.08f, 0.25f, 0.8f);

    // Ice lines on Gelo drawn in a team hue (centre and goal lines red, zone lines and centre circle
    // blue). They are rule lines, not one team's, but in Daltonismo the arena only shows the two team
    // hues, so the red lines turn burnt orange (#CC5400, 3.3:1 on the ice, like the red's 3.9:1).
    public static Color Line(bool red) => red ? (CB ? new Color(0.8f, 0.33f, 0.0f) : new Color(0.85f, 0.10f, 0.12f)) : new Color(0.10f, 0.30f, 0.85f);

    // ---- robot accent trim (J3) ------------------------------------------------------------------

    // A robot's own accent is trim only, but trim can still look like the other team (Trator's orange
    // on a blue robot reads as red for deutan and protan vision, and as the orange team in
    // Daltonismo). The accent loses saturation until it stays at least MinTrimDelta (CIEDE2000)
    // from the other team's light in normal, protan, deutan and tritan vision.
    public const float MinTrimDelta = 20f;
    static readonly Dictionary<(Color, bool, Scheme), Color> trimCache = new();

    public static Color Trim(Color accent, bool red)
    {
        var key = (accent, red, Current);
        if (trimCache.TryGetValue(key, out var done)) return done;
        var other = Light(!red);
        float luma = Vision.Luma(accent);
        var grey = new Color(luma, luma, luma, accent.a);
        var c = accent;
        for (int i = 0; i <= 10; i++)
        {
            c = Color.Lerp(accent, grey, i / 10f);
            if (Vision.MinDelta(c, other) >= MinTrimDelta) break;
        }
        trimCache[key] = c;
        return c;
    }

    // ---- live repaint ----------------------------------------------------------------------------

    static readonly List<(UnityEngine.Object owner, Action apply)> follows = new();

    // Runs apply now and again on every scheme change, while owner lives.
    public static void Follow(UnityEngine.Object owner, Action apply)
    {
        if (!owner || apply == null) return;
        apply();
        follows.Add((owner, apply));
        if (follows.Count % 256 == 0) follows.RemoveAll(f => !f.owner);   // drop dead owners now and then
    }

    // A material in team colours: base and emission from the current scheme (emission optional).
    public static Material Tint(Material m, bool red, Func<bool, Color> baseOf, Func<bool, Color> emissionOf = null)
    {
        Follow(m, () =>
        {
            var c = baseOf(red);
            m.SetColor("_BaseColor", c); m.SetColor("_Color", c);
            if (emissionOf != null) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emissionOf(red)); }
        });
        return m;
    }

    // ---- colour-vision simulation (Machado, Oliveira and Fernandes 2009, severity 1.0) -------------

    public enum Cvd { Normal, Protan, Deutan, Tritan }

    public static class Vision
    {
        static readonly float[][,] M =
        {
            null,
            new[,] { { 0.152286f, 1.052583f, -0.204868f }, { 0.114503f, 0.786281f, 0.099216f }, { -0.003882f, -0.048116f, 1.051998f } },
            new[,] { { 0.367322f, 0.860646f, -0.227968f }, { 0.280085f, 0.672501f, 0.047413f }, { -0.011820f, 0.042940f, 0.968881f } },
            new[,] { { 1.255528f, -0.076749f, -0.178779f }, { -0.078411f, 0.930809f, 0.147602f }, { 0.004733f, 0.691367f, 0.303900f } },
        };

        static float Lin(float c) => c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
        static float Srgb(float c) { c = Mathf.Clamp01(c); return c <= 0.0031308f ? c * 12.92f : 1.055f * Mathf.Pow(c, 1f / 2.4f) - 0.055f; }

        // sRGB in, sRGB out.
        public static Color Simulate(Color c, Cvd k)
        {
            if (k == Cvd.Normal) return c;
            var m = M[(int)k];
            float r = Lin(c.r), g = Lin(c.g), b = Lin(c.b);
            return new Color(Srgb(m[0, 0] * r + m[0, 1] * g + m[0, 2] * b), Srgb(m[1, 0] * r + m[1, 1] * g + m[1, 2] * b), Srgb(m[2, 0] * r + m[2, 1] * g + m[2, 2] * b), c.a);
        }

        public static float Luma(Color c) => Srgb(Lin(c.r) * 0.2126f + Lin(c.g) * 0.7152f + Lin(c.b) * 0.0722f);
        public static float RelativeLuminance(Color c) => Lin(c.r) * 0.2126f + Lin(c.g) * 0.7152f + Lin(c.b) * 0.0722f;
        public static float Contrast(Color a, Color b)
        {
            float x = RelativeLuminance(a), y = RelativeLuminance(b);
            return (Mathf.Max(x, y) + 0.05f) / (Mathf.Min(x, y) + 0.05f);
        }

        public static Vector3 Lab(Color c)
        {
            float r = Lin(c.r), g = Lin(c.g), b = Lin(c.b);
            float x = (0.4124564f * r + 0.3575761f * g + 0.1804375f * b) / 0.95047f;
            float y = 0.2126729f * r + 0.7151522f * g + 0.0721750f * b;
            float z = (0.0193339f * r + 0.1191920f * g + 0.9503041f * b) / 1.08883f;
            static float F(float t) => t > 216f / 24389f ? Mathf.Pow(t, 1f / 3f) : (24389f / 27f * t + 16f) / 116f;
            float fx = F(x), fy = F(y), fz = F(z);
            return new Vector3(116f * fy - 16f, 500f * (fx - fy), 200f * (fy - fz));
        }

        // CIEDE2000.
        public static float DeltaE(Color c1, Color c2)
        {
            var l1 = Lab(c1); var l2 = Lab(c2);
            double L1 = l1.x, a1 = l1.y, b1 = l1.z, L2 = l2.x, a2 = l2.y, b2 = l2.z;
            double C1 = Math.Sqrt(a1 * a1 + b1 * b1), C2 = Math.Sqrt(a2 * a2 + b2 * b2), Cb = (C1 + C2) / 2;
            double G = 0.5 * (1 - Math.Sqrt(Math.Pow(Cb, 7) / (Math.Pow(Cb, 7) + Math.Pow(25, 7))));
            double a1p = (1 + G) * a1, a2p = (1 + G) * a2;
            double C1p = Math.Sqrt(a1p * a1p + b1 * b1), C2p = Math.Sqrt(a2p * a2p + b2 * b2);
            static double Deg(double rad) => rad * 180 / Math.PI;
            static double Rad(double deg) => deg * Math.PI / 180;
            double h1p = (Deg(Math.Atan2(b1, a1p)) + 360) % 360, h2p = (Deg(Math.Atan2(b2, a2p)) + 360) % 360;
            double dLp = L2 - L1, dCp = C2p - C1p, dh = h2p - h1p;
            if (C1p * C2p == 0) dh = 0; else if (dh > 180) dh -= 360; else if (dh < -180) dh += 360;
            double dHp = 2 * Math.Sqrt(C1p * C2p) * Math.Sin(Rad(dh / 2));
            double Lbp = (L1 + L2) / 2, Cbp = (C1p + C2p) / 2, hbp;
            if (C1p * C2p == 0) hbp = h1p + h2p;
            else if (Math.Abs(h1p - h2p) > 180) hbp = h1p + h2p < 360 ? (h1p + h2p + 360) / 2 : (h1p + h2p - 360) / 2;
            else hbp = (h1p + h2p) / 2;
            double T = 1 - 0.17 * Math.Cos(Rad(hbp - 30)) + 0.24 * Math.Cos(Rad(2 * hbp)) + 0.32 * Math.Cos(Rad(3 * hbp + 6)) - 0.20 * Math.Cos(Rad(4 * hbp - 63));
            double dTh = 30 * Math.Exp(-Math.Pow((hbp - 275) / 25, 2));
            double Rc = 2 * Math.Sqrt(Math.Pow(Cbp, 7) / (Math.Pow(Cbp, 7) + Math.Pow(25, 7)));
            double Sl = 1 + 0.015 * Math.Pow(Lbp - 50, 2) / Math.Sqrt(20 + Math.Pow(Lbp - 50, 2));
            double Sc = 1 + 0.045 * Cbp, Sh = 1 + 0.015 * Cbp * T, Rt = -Math.Sin(Rad(2 * dTh)) * Rc;
            return (float)Math.Sqrt(Math.Pow(dLp / Sl, 2) + Math.Pow(dCp / Sc, 2) + Math.Pow(dHp / Sh, 2) + Rt * (dCp / Sc) * (dHp / Sh));
        }

        // The smallest difference between two colours over normal, protan, deutan and tritan vision.
        public static float MinDelta(Color a, Color b)
        {
            float min = float.MaxValue;
            foreach (Cvd k in Enum.GetValues(typeof(Cvd))) min = Mathf.Min(min, DeltaE(Simulate(a, k), Simulate(b, k)));
            return min;
        }
    }
}
