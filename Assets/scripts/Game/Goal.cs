using UnityEngine;

// A scoring trigger inside a net. owner = the team defending this net; a puck entering it is a
// goal for the other team.
public class Goal : MonoBehaviour
{
    public MatchManager.Team owner;
    public MatchManager.Team Scorer => owner == MatchManager.Team.Red ? MatchManager.Team.Blue : MatchManager.Team.Red;
}
