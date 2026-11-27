using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Keyboard focus you can see: an outline (and a small lift) on the selected button only.
// GameUI adds it to every button it builds.
public class SelectionRing : MonoBehaviour, ISelectHandler, IDeselectHandler
{
    public Outline ring;

    void Awake() { Show(false); }
    void OnDisable() { Show(false); }

    public void OnSelect(BaseEventData e) => Show(true);
    public void OnDeselect(BaseEventData e) => Show(false);

    void Show(bool on)
    {
        if (ring) ring.enabled = on;
        transform.localScale = on ? Vector3.one * 1.04f : Vector3.one;
    }
}
