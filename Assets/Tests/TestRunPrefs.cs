using System.Collections.Generic;
using NUnit.Framework;

// Whole test run (no namespace: applies to every test in the assembly). The editor's PlayerPrefs are
// the developer's own, shared with play mode: keep a copy of the saved options and match setup,
// start from the built-in setup and the Padrão palette, and put the copy back at the end.
[SetUpFixture]
public class TestRunPrefs
{
    Dictionary<string, object> saved;

    [OneTimeSetUp]
    public void Before()
    {
        saved = Settings.Snapshot();
        Settings.ClearSetup();
        Settings.ResetSetup();
        Settings.TeamColours = TeamPalette.Scheme.Standard;
        TeamPalette.Set(TeamPalette.Scheme.Standard);
    }

    [OneTimeTearDown]
    public void After()
    {
        if (saved != null) Settings.Restore(saved);
    }
}
