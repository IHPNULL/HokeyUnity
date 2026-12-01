using UnityEngine;

// The rink's size and what moves with it: the scene's rink is stretched to the big rink (every
// format plays on it), goals keep their real size, the boards and floor are generated for the
// size, the scoreboard hangs over the far boards and the floodlights spread out.
public class ArenaLayout
{
    readonly SceneRefs refs;
    readonly Transform arena, placar; readonly Vector3 placarPos;
    readonly Light[] floods; readonly Vector3[] floodPos;

    public ArenaLayout(SceneRefs refs)
    {
        this.refs = refs;
        arena = refs.arena;
        if (refs.scoreboard) { placar = refs.scoreboard; placarPos = placar.position; }
        var lights = refs.lighting;
        floods = lights ? System.Array.FindAll(lights.GetComponentsInChildren<Light>(true), l => l.type == LightType.Spot) : new Light[0];
        floodPos = System.Array.ConvertAll(floods, l => l.transform.position);
    }

    // Once, at the scene's own size (arena decorations are built at it).
    public void Setup()
    {
        Rink.Scale = Vector2.one;
        if (arena) arena.localScale = Vector3.one;
        // Goals keep their real size on the stretched rink: each scoring trigger moves under its goal
        // model, and the models undo the stretch.
        foreach (var (vis, trig) in new[] { (refs.redGoalVisual, refs.redGoal.transform), (refs.blueGoalVisual, refs.blueGoal.transform) })
        {
            trig.SetParent(vis, true);
            Rink.KeepSize(vis);
        }
        // Rounded boards and floor, generated per rink size (the scene's stretched boards and
        // square floor are retired; the floor plane keeps only its collider).
        var boards = refs.boards; var plane = refs.floor;
        var boardsCol = boards.GetComponent<Collider>();
        RinkBuilder.Setup(refs.arenaRoot, plane.sharedMaterial, boards.sharedMaterial, boardsCol.sharedMaterial);
        boards.enabled = false; boardsCol.enabled = false;
        plane.enabled = false;
    }

    // Stretch to the big rink and move everything that follows its size.
    public void Apply()
    {
        Rink.Scale = Rink.BigScale;
        if (arena) arena.localScale = new Vector3(Rink.Scale.x, 1f, Rink.Scale.y);
        Rink.ApplyKeeps();
        RinkBuilder.Rebuild();
        // Scoreboard: hung from the roof above the far boards, facing the rink (no room for its pole).
        if (placar)
        {
            placar.gameObject.SetActive(true);
            var sb = placar.GetComponent<ScoreboardDisplay>();
            var hang = new Vector3(Rink.Center.x, ScoreboardDisplay.HangHeight, Rink.MaxZ + ScoreboardDisplay.HangOutside);
            if (sb) sb.HangAt(hang); else placar.position = placarPos;
        }
        for (int i = 0; i < floods.Length; i++) { var f = floodPos[i]; floods[i].transform.position = Rink.W(f.x, f.z, f.y); }
    }
}
