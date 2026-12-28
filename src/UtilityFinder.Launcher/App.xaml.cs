namespace UtilityFinder.Launcher;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        // started by the launcher itself to make one map's data: no window
        if (e.Args is [MapDataUpdater.Command, _, _, _]) Environment.Exit(MapDataUpdater.RunCommand(e.Args[1..]));
        base.OnStartup(e);
    }
}
