using System.Configuration;
using System.Data;
using System.Windows;

namespace Empire
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            // Developer switches. Each takes a folder for its output and exits without opening
            // the game:
            //   --render-preview  stills of a sample map, the combat window, icons, the main window
            //   --measure-starts  how far apart players start, over many generated maps
            //   --self-test       engine rule checks; exit code 0 only if all pass
            //   --playthrough     whole games played without the window, audited every turn
            foreach (string name in new[] { "--render-preview", "--measure-starts", "--self-test", "--playthrough" })
            {
                int flag = System.Array.IndexOf(e.Args, name);
                if (flag < 0 || flag + 1 >= e.Args.Length)
                    continue;

                string folder = e.Args[flag + 1];
                int exitCode = 0;
                // These create and discard windows; none of them closing should end the run.
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    if (name == "--render-preview") EmpireGame.RenderPreview.Run(folder);
                    else if (name == "--measure-starts") EmpireGame.RenderPreview.MeasureStarts(folder);
                    else if (name == "--playthrough") EmpireGame.Playthrough.Run(folder);
                    else if (!EmpireGame.EngineSelfTest.Run(folder)) exitCode = 2;
                }
                catch (System.Exception ex)
                {
                    exitCode = 1;
                    try { System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "error.txt"), ex.ToString()); }
                    catch { /* nowhere left to report it */ }
                }
                Shutdown(exitCode);
                return;
            }

            base.OnStartup(e);

            // The splash is the first window WPF sees, and with the default shutdown mode
            // the app would end the moment it closed, before the game window exists. So the
            // app is told to stay up for just that moment, and the normal rule is put back
            // as soon as the splash has gone: kept any longer, a failure while the game
            // window was being made could leave Empire.exe running with no window.
            ShutdownMode previous = ShutdownMode;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { new EmpireGame.SplashWindow().ShowDialog(); }   // closes itself after a moment, or on a click or key
            catch (System.Exception) { /* no splash, then: the game still opens */ }
            ShutdownMode = previous;
            // WPF made the splash the application's main window, and it is closed now. With
            // none, WPF takes the next window made, the game's, before the Start form.
            MainWindow = null;

            // The main window is opened here rather than through StartupUri in App.xaml so
            // the preview switch above can run without it.
            var window = new EmpireGame.MainWindow();
            // Cancelling the start form closes the window from inside its constructor;
            // a closed window cannot be shown, so just leave.
            if (Windows.OfType<EmpireGame.MainWindow>().Any())
            {
                MainWindow = window;
                window.Show();
            }
            else
                Shutdown();
        }
    }

}
