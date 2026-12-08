using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace RiftEmulation
{
    public sealed class LaunchOptions
    {
        public string Root = "";
        public string? Script;     // test hook: scripted key presses / screenshots
        public string? ShotDir;    // where scripted screenshots go
        public int? Width, Height; // test hook: fixed window size (borderless, windowed)
        public bool? Windowed;

        public static LaunchOptions Parse(string[] args)
        {
            var o = new LaunchOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string? next = i + 1 < args.Length ? args[i + 1] : null;
                switch (a.ToLowerInvariant())
                {
                    case "--root" when next != null:
                        o.Root = Path.GetFullPath(next).TrimEnd('\\', '/'); i++; break;
                    case "--script" when next != null:
                        o.Script = next; i++; break;
                    case "--shot-dir" when next != null:
                        o.ShotDir = next; i++; break;
                    case "--size" when next != null:
                        var p = next.ToLowerInvariant().Split('x');
                        if (p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h))
                        { o.Width = w; o.Height = h; }
                        i++; break;
                    case "--windowed":
                        o.Windowed = true; break;
                    case "--fullscreen":
                        o.Windowed = false; break;
                }
            }
            if (o.Root.Length == 0) o.Root = DefaultRoot();
            return o;
        }

        /// <summary>
        /// Portable when the exe sits beside an "emulators" folder or a portable.txt (the owner's existing install);
        /// otherwise everything lives in %LOCALAPPDATA%\RiftEmulation.
        /// </summary>
        private static string DefaultRoot()
        {
            string exeDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            try
            {
                if (Directory.Exists(Path.Combine(exeDir, "emulators")) || File.Exists(Path.Combine(exeDir, "portable.txt")))
                    return exeDir;
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiftEmulation");
                Directory.CreateDirectory(local);
                return local;
            }
            catch { return exeDir; }
        }
    }

    public partial class App : Application
    {
        private Mutex? _single;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherError;
            AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
            {
                try
                {
                    MessageBox.Show("RiftEmulation ran into a problem and has to close.\n\n" +
                                    (ev.ExceptionObject as Exception)?.Message,
                                    "RiftEmulation", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch { }
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ev) => ev.SetObserved();

            LaunchOptions opt;
            try { opt = LaunchOptions.Parse(e.Args); }
            catch { opt = LaunchOptions.Parse(Array.Empty<string>()); }

            // One launcher per root: a second start just brings the first one forward.
            string key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(opt.Root.ToLowerInvariant()))).Substring(0, 16);
            _single = new Mutex(true, "RiftEmulation.Instance." + key, out bool isNew);
            if (!isNew)
            {
                Native.ActivateOtherInstance("RiftEmulation");
                Shutdown();
                return;
            }

            try { Directory.CreateDirectory(opt.Root); } catch { }
            BuiltInAssets.ExtractMissing(opt.Root);

            var win = new MainWindow(opt);
            MainWindow = win;
            win.Show();
        }

        private void OnDispatcherError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (MainWindow is MainWindow mw && mw.IsLoaded)
                    mw.ShowError(e.Exception);
                else
                    MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "RiftEmulation",
                                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch { }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { Audio.Sfx.Shutdown(); } catch { }
            try { _single?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
