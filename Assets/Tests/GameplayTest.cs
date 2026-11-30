using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

public class GameplayTest
{
    static GameObject Find(string name) =>
        Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());

    [UnityTest]
    public IEnumerator PuckStaysOnIceAndGoalsScore()
    {
        SceneManager.LoadScene("MENU");
        yield return null;
        Find("JOGANDO").SetActive(true);
        var puck = Find("PUCK");
        puck.SetActive(true);
        Assert.IsNotNull(Find("gol").GetComponent<Collider>(), "gol collider");
        Assert.IsNotNull(Find("gol (1)").GetComponent<Collider>(), "gol (1) collider");
        var refs = SceneRefs.Current;
        Assert.IsNotNull(refs, "SceneRefs in the scene");
        Assert.DoesNotThrow(refs.Require, "SceneRefs fully wired");
        Assert.AreEqual(MatchManager.Team.Red, refs.redGoal.owner, "\"gol\" is red's net");
        Assert.AreEqual(MatchManager.Team.Blue, refs.blueGoal.owner, "\"gol (1)\" is blue's net");

        yield return new WaitForSeconds(2f);
        Debug.Log("TEST puck after settle: " + puck.transform.position);
        Assert.Greater(puck.transform.position.y, 9f, "puck fell through the ice");

        Find("unidades").SetActive(false);   // keep the robots out of the shot lane
        var rb = puck.GetComponent<Rigidbody>();
        var mm = MatchManager.Instance;
        int azul = mm.GoalsBlue;
        rb.linearVelocity = new Vector3(1500, 0, 0);   // toward "gol" -> blue scores
        float t = 0; while (mm.GoalsBlue == azul && t < 5) { t += Time.deltaTime; yield return null; }
        Debug.Log("TEST azul " + azul + " -> " + mm.GoalsBlue + " puck " + puck.transform.position);
        Assert.AreEqual(azul + 1, mm.GoalsBlue, "shot at gol did not score");

        yield return new WaitForSeconds(1f);
        int verm = mm.GoalsRed;
        rb.linearVelocity = new Vector3(-1500, 0, 0);  // toward "gol (1)" -> red scores
        t = 0; while (mm.GoalsRed == verm && t < 5) { t += Time.deltaTime; yield return null; }
        Debug.Log("TEST verm " + verm + " -> " + mm.GoalsRed + " puck " + puck.transform.position);
        Assert.AreEqual(verm + 1, mm.GoalsRed, "shot at gol (1) did not score");
    }
}
