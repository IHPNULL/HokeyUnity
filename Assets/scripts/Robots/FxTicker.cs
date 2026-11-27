using UnityEngine;

// Runs FxPool's timed effects that aren't particles: the goal frame blink. Lives on "Fx Pool".
// The blink is a flat colour swap through a property block (no emission, so no bloom glow).
public class FxTicker : MonoBehaviour
{
    Renderer[] flashing; float flashStart; Color flashColor;
    MaterialPropertyBlock mpb;
    public bool FlashOn { get; private set; }

    public void Flash(Renderer[] renderers, Color c)
    {
        Clear();
        flashing = renderers; flashColor = c; flashStart = Time.unscaledTime;
        Apply(true);
    }

    void Update()
    {
        if (flashing == null) return;
        float t = Time.unscaledTime - flashStart;
        if (t >= FxPool.FrameFlashTime) { Clear(); return; }
        Apply(t < 0.15f || (t >= 0.4f && t < 0.55f) || t >= 0.8f);   // three blinks over ~1 s, so the goal view (0.7 s in) still catches them
    }

    void Apply(bool on)
    {
        if (on == FlashOn) return;
        FlashOn = on;
        mpb ??= new MaterialPropertyBlock();
        mpb.Clear();
        if (on) { mpb.SetColor("_BaseColor", flashColor); mpb.SetColor("_Color", flashColor); mpb.SetColor("_EmissionColor", Color.black); }
        foreach (var r in flashing) if (r) r.SetPropertyBlock(on ? mpb : null);
    }

    void Clear()
    {
        if (flashing != null) foreach (var r in flashing) if (r) r.SetPropertyBlock(null);
        flashing = null; FlashOn = false;
    }

    void OnDestroy() => Clear();
}
