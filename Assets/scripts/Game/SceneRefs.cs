using UnityEngine;
using UnityEngine.Rendering;

// The scene objects the game code drives, wired by hand in the Inspector (on "Game", next to
// MatchManager), so renaming or moving something in the Hierarchy can't silently break the game.
// Puckbots > Wire Scene References (Editor/SceneRefsWiring.cs) fills it from the scene.
public class SceneRefs : MonoBehaviour
{
    [Header("Arena")]
    public Transform arenaRoot;            // JOGANDO: the whole arena, also the menu backdrop
    public Transform arena;                // JOGANDO/arena: stretched for the big rink
    public Renderer floor;                 // arena/Plane: original floor, keeps its collider
    public Renderer boards;                // arena/policarbonato: original boards, hidden
    public Goal redGoal, blueGoal;         // scoring triggers inside each net
    public Transform redGoalVisual, blueGoalVisual;
    public Transform scoreboard;           // optional: cenario externo/placar

    [Header("Play")]
    public GameObject redRobot, blueRobot;
    public Rigidbody puck;

    [Header("Look and sound")]
    public Transform lighting;             // optional: floodlights parent
    public Light keyLight;
    public Volume globalVolume;            // optional: color grading per arena
    public Camera menuCamera;              // optional
    public AudioSource music;              // optional

    static SceneRefs current;
    public static SceneRefs Current =>
        current ? current : (current = FindAnyObjectByType<SceneRefs>(FindObjectsInactive.Include));

    void Awake() => current = this;
    void OnDestroy() { if (current == this) current = null; }

    // The references the game can't run without. Throws naming each missing one.
    public void Require()
    {
        var missing = new System.Collections.Generic.List<string>();
        void Need(Object o, string n) { if (!o) missing.Add(n); }
        Need(arenaRoot, nameof(arenaRoot)); Need(arena, nameof(arena)); Need(floor, nameof(floor)); Need(boards, nameof(boards));
        Need(redGoal, nameof(redGoal)); Need(blueGoal, nameof(blueGoal));
        Need(redGoalVisual, nameof(redGoalVisual)); Need(blueGoalVisual, nameof(blueGoalVisual));
        Need(redRobot, nameof(redRobot)); Need(blueRobot, nameof(blueRobot)); Need(puck, nameof(puck)); Need(keyLight, nameof(keyLight));
        if (missing.Count > 0)
            throw new System.Exception("SceneRefs on '" + name + "' is missing: " + string.Join(", ", missing) +
                                       ". Run Puckbots > Wire Scene References, or set them in the Inspector.");
    }
}
