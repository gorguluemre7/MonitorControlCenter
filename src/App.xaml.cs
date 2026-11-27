using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace MonitorKontrol;

public partial class App : Application
{
    Mutex? _single;

    static readonly string LogPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorControlCenter", "hata.log");

    static void Log(Exception ex)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(LogPath)!);
            System.IO.File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Beklenmeyen bir hata programı sessizce kapatmasın: kayda yaz, çalışmaya devam et
        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) Log(ex); };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) => { Log(args.Exception); args.SetObserved(); };

        _single = new Mutex(true, "MonitorControlCenter_SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("Monitor Control Center zaten çalışıyor (sistem tepsisine bakın).", "Monitor Control Center");
            Shutdown();
            return;
        }

        bool startHidden = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        var win = new MainWindow();
        MainWindow = win;
        if (!startHidden) win.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
