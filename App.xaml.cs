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
            // Developer aid: "Empire.exe --render-preview <folder>" writes sample map renders as
            // PNGs and exits without opening the game (see EmpireGame.RenderPreview).
            int flag = System.Array.IndexOf(e.Args, "--render-preview");
            bool measureStarts = false;
            if (flag < 0)
            {
                // "Empire.exe --measure-starts <folder>" generates many maps and reports how far
                // apart the players start (see RenderPreview.MeasureStarts).
                flag = System.Array.IndexOf(e.Args, "--measure-starts");
                measureStarts = flag >= 0;
            }
            if (flag >= 0 && flag + 1 < e.Args.Length)
            {
                int exitCode = 0;
                // The preview creates and discards windows; none of them closing should
                // end the run early.
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    if (measureStarts) EmpireGame.RenderPreview.MeasureStarts(e.Args[flag + 1]);
                    else EmpireGame.RenderPreview.Run(e.Args[flag + 1]);
                }
                catch (System.Exception ex)
                {
                    exitCode = 1;
                    try { System.IO.File.WriteAllText(System.IO.Path.Combine(e.Args[flag + 1], "error.txt"), ex.ToString()); }
                    catch { /* nowhere left to report it */ }
                }
                Shutdown(exitCode);
                return;
            }

            base.OnStartup(e);

            // The main window is opened here rather than through StartupUri in App.xaml so
            // the preview switch above can run without it.
            var window = new EmpireGame.MainWindow();
            // Cancelling the start form closes the window from inside its constructor;
            // a closed window cannot be shown, so just leave.
            if (Windows.OfType<EmpireGame.MainWindow>().Any())
                window.Show();
            else
                Shutdown();
        }
    }

}
