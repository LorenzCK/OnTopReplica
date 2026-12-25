using System.Runtime.InteropServices;
using OnTopReplica.Core.Services;

namespace OnTopReplica.App;

static class Program {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

    [STAThread]
    static void Main(string[] args) {
        // Per-monitor V2 DPI: thumbnails/crop stay sharp when dragged between monitors of different scaling.
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { /* manifest also declares it */ }

        var cli = CliOptions.Parse(args);
        var log = new SimpleLog();
        if (cli.ShowHelp) { MessageBox.Show(CliOptions.HelpText, "OnTopReplica — command line"); return; }
        if (cli.Error is not null) { MessageBox.Show(cli.Error + "\n\n" + CliOptions.HelpText, "OnTopReplica — invalid command line"); return; }
        using var mutex = new Mutex(initiallyOwned: true, "OnTopReplica-SingleInstance", out bool created);
        if (!created) {
            MessageBox.Show("OnTopReplica is already running (check the tray).", "OnTopReplica");
            return;
        }

        // One friendly diagnostic, not the old dump-file-per-crash spam (issue #151).
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(log, e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(log, e.ExceptionObject as Exception);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        log.Write("Starting OnTopReplica 4.0 (.NET 8)");
        Application.Run(new MainForm(cli));
        mutex.ReleaseMutex();
    }

    static void Report(SimpleLog log, Exception? ex) {
        if (ex is null) return;
        log.WriteException("Unhandled", ex);
        try {
            string p = Path.Combine(Path.GetDirectoryName(log.Path)!, "last-error.txt");
            File.WriteAllText(p, ex.ToString()); // overwritten each time, never spammed
        } catch { /* ignore */ }
        try { MessageBox.Show("OnTopReplica hit an error and logged it.\nSee %LocalAppData%\\OnTopReplica\\last-error.txt\n\n" + ex.Message, "OnTopReplica", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
    }
}
