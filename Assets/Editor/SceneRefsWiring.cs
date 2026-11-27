using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Fills SceneRefs on "Game" and puts a Goal marker on each scoring trigger, from the scene's
// current object paths. Safe to run again. After this, the game no longer looks objects up by name.
// Headless: unity run <project> -- -executeMethod SceneRefsWiring.Run
public static class SceneRefsWiring
{
    [MenuItem("Puckbots/Wire Scene References")]
    static void Menu() => Debug.Log(Wire(EditorSceneManager.GetActiveScene()));

    public static void Run()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/MENU.unity");
        var log = Wire(scene);
        Debug.Log(log);
        if (log.Contains("MISSING")) EditorApplication.Exit(1);
    }

    static string Wire(UnityEngine.SceneManagement.Scene scene)
    {
        var log = new StringBuilder("SceneRefsWiring:\n");
        GameObject Need(string path) { var g = ShotTool.Find(path); log.AppendLine((g ? "  ok      " : "  MISSING ") + path); return g; }
        T C<T>(GameObject g) where T : Component => g && g.TryGetComponent(out T c) ? c : null;
        T Opt<T>(string path) where T : Component { var g = ShotTool.Find(path); log.AppendLine((g ? "  ok      " : "  (none)  ") + path); return C<T>(g); }

        var game = Need("Game"); if (!game) return log.ToString();
        if (!game.TryGetComponent(out SceneRefs refs)) refs = Undo.AddComponent<SceneRefs>(game);
        Undo.RecordObject(refs, "Wire Scene References");

        refs.arenaRoot = C<Transform>(Need("JOGANDO"));
        refs.arena = C<Transform>(Need("JOGANDO/arena"));
        refs.floor = C<Renderer>(Need("JOGANDO/arena/Plane"));
        refs.boards = C<Renderer>(Need("JOGANDO/arena/policarbonato"));
        refs.redGoal = Mark(Need("JOGANDO/arena/gol"), MatchManager.Team.Red);         // blue scores here
        refs.blueGoal = Mark(Need("JOGANDO/arena/gol (1)"), MatchManager.Team.Blue);   // red scores here
        refs.redGoalVisual = C<Transform>(Need("JOGANDO/arena/gol Visual"));
        refs.blueGoalVisual = C<Transform>(Need("JOGANDO/arena/gol (1) Visual"));
        refs.scoreboard = Opt<Transform>("JOGANDO/cenario externo/placar");
        refs.redRobot = Need("JOGANDO/unidades/unidadeverm");
        refs.blueRobot = Need("JOGANDO/unidades/Unidadeazul");
        refs.puck = C<Rigidbody>(Need("JOGANDO/arena/PUCK"));
        refs.lighting = Opt<Transform>("JOGANDO/Lighting");
        refs.keyLight = C<Light>(Need("JOGANDO/Lighting/Key Light"));
        refs.globalVolume = Opt<Volume>("Global Volume");
        refs.menuCamera = Opt<Camera>("Game/Menu Camera");
        refs.music = Opt<AudioSource>("Audio Source");

        EditorUtility.SetDirty(refs);
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        return log.ToString();
    }

    static Goal Mark(GameObject trigger, MatchManager.Team owner)
    {
        if (!trigger) return null;
        if (!trigger.TryGetComponent(out Goal g)) g = Undo.AddComponent<Goal>(trigger);
        Undo.RecordObject(g, "Goal owner");
        g.owner = owner;
        EditorUtility.SetDirty(g);
        return g;
    }
}
