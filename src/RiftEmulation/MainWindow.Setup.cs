using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RiftEmulation.Audio;
using RiftEmulation.Setup;

namespace RiftEmulation
{
    /// <summary>
    /// First-run setup and the Emulators / Games folder / Credits pages. All of it lives in the options sheet,
    /// which first-run centres and widens, so it moves and sounds exactly like the rest of the app.
    /// </summary>
    public partial class MainWindow
    {
        private bool _setupMode, _installing;
        private CancellationTokenSource? _installCts;
        private readonly HashSet<string> _pick = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SetupProgress> _itemState = new(StringComparer.OrdinalIgnoreCase);
        private SetupResult? _lastResult;
        private List<string> _lastBatch = new();
        private string _setupFolder = "";

        private const string IconCheck = "", IconError = "", IconDownload = "", IconFolder = "",
                             IconGame = "", IconHeart = "", IconPlay = "", IconClock = "";

        // =====================================================================
        // Wiring
        // =====================================================================

        private void InitSetup()
        {
            Installer.Init(_opt.Root);
            LibraryService.CatalogLookup = label =>
            {
                var parts = label.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(SysKey).ToList();
                foreach (var c in Installer.Catalog)
                {
                    if (Installer.IsInstalled(c.Id)) continue;
                    var sys = c.Systems.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(SysKey);
                    if (sys.Any(parts.Contains))
                        return (c.Id, c.Name);
                }
                return null;
            };
        }

        /// <summary>"Nintendo Switch 2" = "Switch 2", "PSP" = "PlayStation Portable", case-insensitive.</summary>
        private static string SysKey(string s)
        {
            s = s.Trim().ToLowerInvariant();
            if (s.StartsWith("nintendo ")) s = s.Substring(9);
            return s switch { "psp" => "playstation portable", "genesis" or "mega drive" => "sega genesis", _ => s };
        }

        private bool NeedsFirstRun =>
            !_settings.GameFoldersConfigured || (_scan != null && _scan.Emulators.Count == 0 && !Installer.Catalog.Any(c => Installer.IsInstalled(c.Id)));

        private string SetupDefaultFolder()
        {
            try
            {
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiftEmulation");
                if (string.Equals(Path.GetFullPath(local).TrimEnd('\\'), Path.GetFullPath(_opt.Root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Games");
            }
            catch { }
            return _settings.GameFolders.FirstOrDefault() ?? LibraryService.DefaultGamesFolder(_opt.Root);
        }

        private void SetSheetLayout(bool setup)
        {
            Sheet.Width = setup ? 860 : 640;
            Sheet.HorizontalAlignment = setup ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            Sheet.Margin = setup ? new Thickness(0, 40, 0, 40) : new Thickness(0, 26, 26, 26);
        }

        private void OpenSetup()
        {
            if (_dialogOpen || _menuOpen || _session != null) return;
            _setupMode = true;
            _setupFolder = SetupDefaultFolder();
            SetSheetLayout(true);
            OpenMenu(WelcomePage());
            Log("setup: first run");
        }

        private void EndSetup()
        {
            _setupMode = false;
            CloseMenu(false);
        }

        // =====================================================================
        // Step 1: welcome
        // =====================================================================

        private Page WelcomePage()
        {
            var p = new Page
            {
                Id = "welcome", Crumb = "WELCOME", Title = "Welcome to RiftEmulation",
                Subtitle = "Let's get your games ready. It only takes a minute.", HintB = "Skip for now",
            };
            p.Back = () => { Play(SfxEvent.Back); EndSetup(); ShowToast("You can finish setting up in Options"); };
            p.Rows.Add(ButtonRow("Get started", () => { Play(SfxEvent.Select); ShowPage(FolderPage(), 1); }));
            p.Rows.Add(InfoRow(IconFolder, "Choose where your games live", "Any folder works. We'll make it if it's new."));
            p.Rows.Add(InfoRow(IconDownload, "Download the emulators", "The free programs that play each console's games."));
            p.Rows.Add(InfoRow(IconPlay, "Play", "Drop games in the folder and they appear on your shelf."));
            return p;
        }

        // =====================================================================
        // Step 2: games folder
        // =====================================================================

        private Page FolderPage(bool fromOptions = false)
        {
            var p = new Page
            {
                Id = "folder", Crumb = fromOptions ? "OPTIONS" : "STEP 1 OF 2", Title = "Where are your games?",
                Subtitle = "Pick the folder you keep them in. We'll make it if it's new.",
            };
            if (fromOptions) _setupFolder = _settings.GameFolders.FirstOrDefault() ?? SetupDefaultFolder();
            p.Back = () => { Play(SfxEvent.Back); if (fromOptions) BackToMain(); else ShowPage(WelcomePage(), -1); };

            // the chosen path, big and plain
            var pathRow = new Row { Height = 104 };
            {
                var g = RowGrid();
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                var ic = T(pathRow, IconFolder, 20, "PrimaryBrush");
                ic.FontFamily = (FontFamily)FindResource("IconFont");
                head.Children.Add(ic);
                var cap = T(pathRow, "", 15, "TextMutedBrush", FontWeights.Bold);
                cap.Margin = new Thickness(10, 0, 0, 0);
                head.Children.Add(cap);
                sp.Children.Add(head);
                var path = T(pathRow, "", 22, "TextBrush", FontWeights.SemiBold);
                path.Margin = new Thickness(0, 6, 0, 0);
                path.TextTrimming = TextTrimming.CharacterEllipsis;
                sp.Children.Add(path);
                g.Children.Add(sp);
                pathRow.Visual = g;
                pathRow.Update = () =>
                {
                    path.Text = MiddleTrim(_setupFolder, 58);
                    path.ToolTip = _setupFolder;
                    cap.Text = Spaced(Directory.Exists(_setupFolder) ? "THIS FOLDER" : "NEW FOLDER");
                };
                pathRow.Accept = () => ChooseFolder();
            }

            p.Rows.Add(ButtonRow(fromOptions ? "Use this folder" : "Use this folder", () => ConfirmFolder(fromOptions)));
            p.Rows.Add(pathRow);
            p.Rows.Add(MenuRow(IconFolder, "Choose a different folder…", null, ChooseFolder));
            return p;
        }

        private void ChooseFolder()
        {
            Play(SfxEvent.Select);
            try
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Where are your games?", Multiselect = false };
                string start = _setupFolder;
                while (!string.IsNullOrEmpty(start) && !Directory.Exists(start)) start = Path.GetDirectoryName(start) ?? "";
                if (start.Length > 0) dlg.InitialDirectory = start;
                if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
                {
                    _setupFolder = dlg.FolderName;
                    Play(SfxEvent.Toggle);
                    RefreshRowStates();
                    if (_page != null) FocusRow(0, true); // straight to "Use this folder"
                }
            }
            catch (Exception ex) { ShowDialog("Couldn't open the folder picker", ex.Message, "", DialogKind.Error); }
        }

        private void ConfirmFolder(bool fromOptions)
        {
            try
            {
                Directory.CreateDirectory(_setupFolder);
                Installer.EnsureGameFolders(_setupFolder);
            }
            catch (Exception ex)
            {
                Play(SfxEvent.Error);
                ShowDialog("Couldn't use that folder", ex.Message, "Pick a different folder.", DialogKind.Error);
                return;
            }
            _settings.GameFolders = new List<string> { _setupFolder };
            _settings.GameFoldersConfigured = true;
            _settings.GameFoldersDirty = true;
            bool saved = LibraryService.SaveUiSettings(_opt.Root, _settings);
            _settings.GameFoldersDirty = false;
            Log($"setup: games folder {_setupFolder} saved={saved}");
            Play(SfxEvent.Select);
            if (fromOptions)
            {
                Refresh(announce: false);
                ShowToast("Games folder updated");
                BackToMain();
                return;
            }
            // preselect recommended emulators that aren't installed yet
            _pick.Clear();
            foreach (var c in Installer.Catalog) if (c.Recommended && !Installer.IsInstalled(c.Id)) _pick.Add(c.Id);
            ShowPage(EmulatorsPage(fromOptions: false), 1);
        }

        // =====================================================================
        // Step 3: emulators (also Options -> Emulators)
        // =====================================================================

        private Page EmulatorsPage(bool fromOptions, string? preselect = null)
        {
            var catalog = Installer.Catalog;
            if (fromOptions)
            {
                _pick.Clear();
                if (preselect != null && !Installer.IsInstalled(preselect)) _pick.Add(preselect);
                // a component that failed last time is worth offering again straight away
                if (_lastResult != null) foreach (var id in _lastResult.Failed.Keys) if (!Installer.IsInstalled(id)) _pick.Add(id);
            }
            int installed = catalog.Count(c => Installer.IsInstalled(c.Id));
            var p = new Page
            {
                Id = "emulators", Crumb = fromOptions ? "OPTIONS" : "STEP 2 OF 2", Title = fromOptions ? "Emulators" : "Get the emulators",
                Subtitle = fromOptions
                    ? (installed == catalog.Count ? "Everything is installed." : $"{installed} of {catalog.Count} installed. Pick any you'd like to add.")
                    : "These play your games. Pick the consoles you need.",
                HintA = "Choose",
                Footnote = "Free, open-source projects by their own authors.",
            };
            if (fromOptions) p.Header = Notes(ControllerNote, NoGamesNote);
            p.Back = () => { Play(SfxEvent.Back); if (fromOptions) BackToMain(); else ShowPage(FolderPage(), -1); };

            Row? go = null;
            go = ButtonRow("", () =>
            {
                var ids = catalog.Where(c => _pick.Contains(c.Id) && !Installer.IsInstalled(c.Id)).Select(c => c.Id).ToList();
                if (ids.Count == 0)
                {
                    if (fromOptions) { Play(SfxEvent.MoveEdge); _hlY.Kick(200); return; }
                    Play(SfxEvent.Select);
                    FinishSetup();
                    return;
                }
                Play(SfxEvent.Launch, 1.1f, 0.7f);
                StartInstall(ids, fromOptions);
            }, () =>
            {
                var sel = catalog.Where(c => _pick.Contains(c.Id) && !Installer.IsInstalled(c.Id)).ToList();
                long bytes = sel.Sum(c => c.ApproxDownloadBytes);
                return sel.Count == 0
                    ? (fromOptions ? ("Pick an emulator above", "", false) : ("Continue without emulators", "You can add them later in Options.", true))
                    : ("Download and set up", $"{sel.Count} emulator{(sel.Count == 1 ? "" : "s")}  ·  about {FormatBytes(bytes)}", true);
            });

            foreach (var c in catalog) p.Rows.Add(ComponentRow(c, () => go.Update?.Invoke()));
            p.Rows.Add(go);
            // first run: land on the button, since the picks are already sensible; Options: land on the first pick
            p.Index = fromOptions ? Math.Max(0, catalog.ToList().FindIndex(c => !Installer.IsInstalled(c.Id))) : p.Rows.Count - 1;
            if (preselect != null) p.Index = Math.Max(0, catalog.ToList().FindIndex(c => c.Id == preselect));
            return p;
        }

        private Row ComponentRow(SetupComponent c, Action changed)
        {
            var r = new Row { Height = 96 };
            var g = new Grid { Margin = new Thickness(22, 0, 26, 0), Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var box = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2), VerticalAlignment = VerticalAlignment.Center };
            var tick = new TextBlock { Text = IconCheck, FontSize = 17, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tick.FontFamily = (FontFamily)FindResource("IconFont");
            tick.SetResourceReference(TextBlock.ForegroundProperty, "OnPrimaryBrush");
            box.Child = tick;
            g.Children.Add(box);

            var labels = Labels(r, c.Name, ShortSystems(c.Systems));
            labels.Margin = new Thickness(20, 0, 0, 0);
            Grid.SetColumn(labels, 1);
            g.Children.Add(labels);

            var size = T(r, "", 17, "TextDimBrush", FontWeights.SemiBold);
            var chip = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 11, 4), VerticalAlignment = VerticalAlignment.Center, Child = size };
            Grid.SetColumn(chip, 2);
            g.Children.Add(chip);

            r.Update = () =>
            {
                bool inst = Installer.IsInstalled(c.Id);
                bool on = inst || _pick.Contains(c.Id);
                box.SetResourceReference(Border.BackgroundProperty, on ? (inst ? "GoodBrush" : "PrimaryGradBrush") : "Bg0Brush");
                box.SetResourceReference(Border.BorderBrushProperty, on ? (inst ? "GoodBrush" : "PrimaryBrush") : "StrokeBrush");
                tick.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                bool failed = !inst && _lastResult != null && _lastResult.Failed.ContainsKey(c.Id);
                size.Text = inst ? "Installed" : failed ? "Didn't finish" : FormatBytes(c.ApproxDownloadBytes);
                size.SetResourceReference(TextBlock.ForegroundProperty, inst ? "GoodBrush" : failed ? "DangerBrush" : "TextDimBrush");
                chip.Background = inst || failed ? null : Brushes.Transparent;
                if (inst) chip.SetResourceReference(Border.BackgroundProperty, "ChipBrush");
                g.Opacity = inst ? 0.75 : 1;
            };
            r.Accept = () =>
            {
                if (Installer.IsInstalled(c.Id)) { Play(SfxEvent.MoveEdge, 1f, 0.6f); _hlY.Kick(120); return; }
                if (!_pick.Remove(c.Id)) _pick.Add(c.Id);
                Play(SfxEvent.Toggle, _pick.Contains(c.Id) ? 1.1f : 0.9f);
                r.Update?.Invoke();
                changed();
            };
            r.Adjust = d =>
            {
                if (Installer.IsInstalled(c.Id) || (d > 0) == _pick.Contains(c.Id)) { Play(SfxEvent.MoveEdge, 1f, 0.55f); return; }
                r.Accept();
            };
            r.Visual = g;
            return r;
        }

        // =====================================================================
        // Step 4: progress
        // =====================================================================

        private async void StartInstall(List<string> ids, bool fromOptions)
        {
            if (_installing) return;
            _installing = true;
            _lastBatch = ids;
            _itemState.Clear();
            foreach (var id in ids) _itemState[id] = new SetupProgress { ComponentId = id, Stage = SetupStage.Waiting };
            _installCts = new CancellationTokenSource();

            var (page, header) = ProgressPage(ids, fromOptions);
            ShowPage(page, 1);
            Log($"setup: install {string.Join(",", ids)}");

            string lastLogged = "";
            var progress = new Progress<SetupProgress>(sp =>
            {
                if (sp.Message != lastLogged) { lastLogged = sp.Message; Log($"setup: [{sp.ComponentId}] {sp.Stage} {(int)(sp.OverallFraction * 100)}% {sp.Message}"); }
                if (!string.IsNullOrEmpty(sp.ComponentId)) _itemState[sp.ComponentId] = sp;
                header(sp);
                if (_page == page) RefreshRowStates();
                if (sp.Stage == SetupStage.Done) Play(SfxEvent.Toggle, 1.15f, 0.6f);
                else if (sp.Stage == SetupStage.Failed) Play(SfxEvent.Error, 1f, 0.6f);
            });

            SetupResult result;
            string folder = _settings.GameFolders.FirstOrDefault() ?? _setupFolder;
            try { result = await Installer.InstallAsync(ids, folder, progress, _installCts.Token); }
            catch (Exception ex)
            {
                result = new SetupResult();
                foreach (var id in ids) result.Failed[id] = ex.Message;
            }
            _installing = false;
            bool cancelled = _installCts.IsCancellationRequested;
            _installCts.Dispose();
            _installCts = null;
            // a failure reported only through the result still shows on its row
            foreach (var kv in result.Failed)
                _itemState[kv.Key] = new SetupProgress { ComponentId = kv.Key, Stage = cancelled ? SetupStage.Waiting : SetupStage.Failed, Message = kv.Value };
            foreach (var id in result.Installed)
                _itemState[id] = new SetupProgress { ComponentId = id, Stage = SetupStage.Done, ComponentFraction = 1 };

            // merge with an earlier result so retries clear old failures
            _lastResult ??= new SetupResult();
            foreach (var id in result.Installed) { _lastResult.Failed.Remove(id); if (!_lastResult.Installed.Contains(id)) _lastResult.Installed.Add(id); }
            foreach (var kv in result.Failed) _lastResult.Failed[kv.Key] = kv.Value;
            Log($"setup: done installed={string.Join(",", result.Installed)} failed={string.Join(",", result.Failed.Keys)}");

            try { Refresh(announce: false); } catch (Exception ex) { Log("refresh after install failed: " + ex.Message); }
            if (!_menuOpen) return;
            await Task.Delay(450);
            if (!_menuOpen) return;
            Play(result.Failed.Count == 0 ? SfxEvent.Return : SfxEvent.Select);
            ShowPage(DonePage(ids, result, fromOptions, cancelled), 1);
        }

        private (Page, Action<SetupProgress>) ProgressPage(List<string> ids, bool fromOptions)
        {
            var catalog = Installer.Catalog;
            var p = new Page
            {
                Id = "progress", Crumb = fromOptions ? "OPTIONS" : "SETTING UP", Title = "Setting things up",
                Subtitle = "", HintA = "Cancel", HintB = "",
                Footnote = "Downloads come straight from each project.",
            };

            // header: overall bar, percentage, what's happening now
            var head = new Grid();
            head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var msg = new TextBlock { FontSize = 18, Text = "Getting ready…", VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis };
            msg.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            head.Children.Add(msg);
            var pct = new TextBlock { FontSize = 34, Text = "0%", FontWeight = FontWeights.Bold };
            pct.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            pct.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryHiBrush");
            Grid.SetColumn(pct, 1);
            head.Children.Add(pct);
            var track = new Border { Height = 12, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 12, 0, 0) };
            track.SetResourceReference(Border.BackgroundProperty, "Bg0Brush");
            var fill = new Border { CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            fill.SetResourceReference(Border.BackgroundProperty, "PrimaryGradBrush");
            fill.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 0, Opacity = 0.8 };
            ((System.Windows.Media.Effects.DropShadowEffect)fill.Effect).Color = _theme.Glow;
            track.Child = fill;
            Grid.SetRow(track, 1);
            Grid.SetColumnSpan(track, 2);
            head.Children.Add(track);
            p.Header = head;

            double overall = 0;
            var fillSpring = new Spring(0, v => fill.Width = Math.Max(0, v * Math.Max(0, track.ActualWidth)), 120, 22, 0.0005);
            track.SizeChanged += (_, _) => fill.Width = Math.Max(0, overall * track.ActualWidth);
            void Header(SetupProgress sp)
            {
                overall = Math.Clamp(sp.OverallFraction, overall, 1); // never runs backwards
                fillSpring.To(overall);
                pct.Text = $"{(int)Math.Round(overall * 100)}%";
                if (!string.IsNullOrWhiteSpace(sp.Message) && sp.Stage != SetupStage.Failed)
                    msg.Text = sp.Message.Contains("Visual C++") ? sp.Message + ". Windows may ask for permission." : sp.Message;
            }

            foreach (var id in ids)
            {
                var c = catalog.FirstOrDefault(x => x.Id == id);
                if (c != null) p.Rows.Add(StatusRow(c));
            }
            var cancel = MenuRow("", "Cancel", null, () =>
            {
                if (_installCts == null || _installCts.IsCancellationRequested) return;
                Play(SfxEvent.Back);
                msg.Text = "Stopping…";
                _installCts.Cancel();
            });
            p.Rows.Add(cancel);
            p.Index = p.Rows.Count - 1;
            p.Back = () => cancel.Accept!();
            return (p, Header);
        }

        private Row StatusRow(SetupComponent c)
        {
            var r = new Row { Height = 60 };
            var g = new Grid { Margin = new Thickness(22, 0, 26, 0), Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var ic = T(r, IconClock, 20, "TextMutedBrush");
            ic.FontFamily = (FontFamily)FindResource("IconFont");
            ic.Width = 30;
            g.Children.Add(ic);
            var name = T(r, c.Name, 21, "TextBrush", FontWeights.SemiBold);
            name.Margin = new Thickness(14, 0, 0, 2);
            Grid.SetColumn(name, 1);
            g.Children.Add(name);
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            var state = T(r, "Waiting", 16, "TextMutedBrush", FontWeights.SemiBold);
            state.HorizontalAlignment = HorizontalAlignment.Right;
            state.MaxWidth = 380;
            right.Children.Add(state);
            var mini = new Border { Width = 150, Height = 5, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 7, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            mini.SetResourceReference(Border.BackgroundProperty, "Bg0Brush");
            var miniFill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            miniFill.SetResourceReference(Border.BackgroundProperty, "PrimaryBrush");
            mini.Child = miniFill;
            right.Children.Add(mini);
            Grid.SetColumn(right, 2);
            g.Children.Add(right);
            r.Visual = g;
            r.Update = () =>
            {
                _itemState.TryGetValue(c.Id, out var sp);
                var st = sp?.Stage ?? SetupStage.Waiting;
                (string icon, string key, string text) = st switch
                {
                    SetupStage.Downloading => (IconDownload, "PrimaryBrush", sp!.BytesTotal > 0 ? $"Downloading  {FormatBytes(sp.BytesDone)} of {FormatBytes(sp.BytesTotal)}" : sp.Message.Contains("Visual C++") ? "Waiting for Windows" : "Getting ready"),
                    SetupStage.Extracting => (IconDownload, "PrimaryBrush", "Unpacking"),
                    SetupStage.Configuring => (IconDownload, "PrimaryBrush", "Setting up"),
                    SetupStage.Done => (IconCheck, "GoodBrush", "Ready"),
                    SetupStage.Failed => (IconError, "DangerBrush", "Didn't finish"),
                    SetupStage.Skipped => (IconCheck, "GoodBrush", "Already installed"),
                    _ => (IconClock, "TextMutedBrush", "Waiting"),
                };
                ic.Text = icon;
                ic.SetResourceReference(TextBlock.ForegroundProperty, key);
                state.Text = text;
                state.SetResourceReference(TextBlock.ForegroundProperty, st == SetupStage.Waiting ? "TextMutedBrush" : key);
                bool active = st is SetupStage.Downloading or SetupStage.Extracting or SetupStage.Configuring;
                mini.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                miniFill.Width = 150 * Math.Clamp(sp?.ComponentFraction ?? 0, 0, 1);
                g.Opacity = st == SetupStage.Waiting ? 0.6 : 1;
            };
            r.Accept = () => Play(SfxEvent.MoveEdge, 1f, 0.5f);
            return r;
        }

        // =====================================================================
        // Step 5: done (or what didn't work)
        // =====================================================================

        private Page DonePage(List<string> ids, SetupResult result, bool fromOptions, bool cancelled)
        {
            var catalog = Installer.Catalog;
            bool allFailed = result.Installed.Count == 0 && result.Failed.Count > 0;
            var failed = ids.Where(id => result.Failed.ContainsKey(id) && !cancelled).ToList();
            var p = new Page
            {
                Id = "done", Crumb = fromOptions ? "OPTIONS" : result.Failed.Count > 0 ? "SETUP" : "ALL DONE",
                Title = cancelled ? "Stopped" : allFailed ? "Couldn't download" : failed.Count > 0 ? "Almost there" : "You're all set",
                Subtitle = cancelled ? "Nothing else will be downloaded. You can pick up again any time in Options → Emulators."
                    : allFailed ? "Check your internet connection, then try again. You can also carry on without them."
                    : failed.Count > 0 ? $"{failed.Count} didn't finish. Try again, or carry on and add {(failed.Count == 1 ? "it" : "them")} later."
                    : _scan != null && _scan.Games.Count > 0 ? $"{_scan.Games.Count(g => g.IsReady)} games are ready on your shelf."
                    : "Put games in your folder and they'll appear on your shelf.",
                HintB = fromOptions ? "Back" : "",
            };
            if (!cancelled && !allFailed)
                p.Header = Notes(result.Installed.Contains("lichii") ? ControllerNote : AutoMapNote, NoGamesNote);
            Action finish = fromOptions ? () => { Play(SfxEvent.Back); BackToMain(); } : FinishSetup;
            p.Back = fromOptions ? finish : null;
            if (!fromOptions) p.Back = () => Play(SfxEvent.MoveEdge, 1f, 0.5f);

            var retryIds = ids.Where(id => result.Failed.ContainsKey(id)).ToList();
            if (retryIds.Count > 0)
                p.Rows.Add(ButtonRow(allFailed || cancelled ? "Try again" : $"Retry {(retryIds.Count == 1 ? NameOf(retryIds[0]) : $"{retryIds.Count} emulators")}",
                    () => { Play(SfxEvent.Launch, 1.1f, 0.7f); StartInstall(retryIds, fromOptions); }));
            p.Rows.Add(retryIds.Count > 0
                ? MenuRow(IconPlay, fromOptions ? "Back to Options" : "Continue without " + (retryIds.Count == 1 ? "it" : "them"), null, finish)
                : ButtonRow(fromOptions ? "Back to Options" : "Start playing", finish));

            foreach (var id in ids)
            {
                var c = catalog.FirstOrDefault(x => x.Id == id);
                if (c == null) continue;
                bool ok = result.Installed.Contains(id);
                string why = result.Failed.TryGetValue(id, out var w) ? w : "";
                var r = InfoRow(ok ? IconCheck : IconError, c.Name, ok ? $"Ready for {ShortSystems(c.Systems)}" : why, ok ? "GoodBrush" : "DangerBrush");
                if (!ok) r.Accept = () => { Play(SfxEvent.Launch, 1.1f, 0.7f); StartInstall(new List<string> { id }, fromOptions); };
                p.Rows.Add(r);
            }
            return p;
        }

        private void FinishSetup()
        {
            Log("setup: finished");
            Play(SfxEvent.Return);
            EndSetup();
            if (_cards.Count > 0 && _focus != 0) SetFocus(0); // start at the front of the freshly filled shelf
            if (_scan != null && _scan.Games.Count == 0)
                ShowToast("Put games in your games folder, then choose Refresh");
        }

        private const string ControllerNote = "Switch 2: choose your controller once in Lichii's Controls settings. The others are set up for an Xbox controller.";
        private const string AutoMapNote = "Every emulator is set up for an Xbox controller.";
        private const string NoGamesNote = "Nothing here includes games. Yours go in the games folder.";

        private static string ShortSystems(string s)
        {
            int n = s.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
            return n > 4 ? $"{n} classic systems" : s;
        }

        private FrameworkElement Notes(params string[] lines)
        {
            var sp = new StackPanel();
            foreach (var l in lines)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var dot = new TextBlock { Text = "•", FontSize = 16, Margin = new Thickness(0, 0, 10, 0) };
                dot.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryBrush");
                var t = new TextBlock { Text = l, FontSize = 15.5, TextWrapping = TextWrapping.Wrap };
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
                Grid.SetColumn(t, 1);
                row.Children.Add(dot);
                row.Children.Add(t);
                sp.Children.Add(row);
            }
            return sp;
        }

        private static string NameOf(string id) => Installer.Catalog.FirstOrDefault(c => c.Id == id)?.Name ?? id;

        // =====================================================================
        // Options -> Games folder, Credits
        // =====================================================================

        private Page GamesFolderOptionsPage() => FolderPage(fromOptions: true);

        private Page CreditsPage()
        {
            var p = new Page
            {
                Id = "credits", Title = "Credits", HintA = "Open website",
                Subtitle = "RiftEmulation only starts these programs. It includes no games, keys or firmware. All the credit goes to their authors.",
            };
            p.Back = () => { Play(SfxEvent.Back); BackToMain(); };
            var sevenZip = new SetupComponent { Id = "7zip", Name = "7-Zip (7zr)", Systems = "Unpacks the downloads", License = "LGPL-2.1", Homepage = "https://www.7-zip.org" };
            foreach (var c in Installer.Catalog.Append(sevenZip))
            {
                var r = new Row { Height = 104 };
                var g = RowGrid();
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(T(r, c.Name, 22, "TextBrush", FontWeights.SemiBold));
                var lic = T(r, $"{ShortSystems(c.Systems)}  ·  {c.License}", 15, "TextDimBrush");
                lic.Margin = new Thickness(0, 4, 0, 0);
                sp.Children.Add(lic);
                var web = T(r, c.Homepage.Replace("https://", "").Replace("http://", "").TrimEnd('/'), 15, "PrimaryHiBrush");
                web.Margin = new Thickness(0, 3, 0, 0);
                sp.Children.Add(web);
                g.Children.Add(sp);
                r.Visual = g;
                r.Accept = () => OpenHomepage(c);
                p.Rows.Add(r);
                if (c.Id == "retroarch")
                    p.Rows.Add(InfoRow(IconError, "Some RetroArch cores are non-commercial", "Snes9x, FinalBurn Neo, Genesis Plus GX and PicoDrive are free for non-commercial use only.", "WarnBrush"));
            }
            p.Rows.Add(InfoRow(IconHeart, "RiftEmulation", "Made to make playing your own games simple."));
            return p;
        }

        private void OpenHomepage(SetupComponent c)
        {
            if (!c.Homepage.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !c.Homepage.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            { Play(SfxEvent.Error); return; }
            Play(SfxEvent.Select);
            Log("credits: open " + c.Homepage);
            if (_opt.Script != null) return; // tests never open a browser
            try { Process.Start(new ProcessStartInfo(c.Homepage) { UseShellExecute = true })?.Dispose(); ShowToast("Opened in your browser"); }
            catch (Exception ex) { ShowDialog("Couldn't open the website", ex.Message, c.Homepage, DialogKind.Error); }
        }

        // =====================================================================
        // Row builders
        // =====================================================================

        /// <summary>The one obvious action on a step: a gold pill that is always lit.</summary>
        private Row ButtonRow(string label, Action accept, Func<(string Label, string Sub, bool On)>? dynamic = null)
        {
            var r = new Row { Height = 100, Accept = accept };
            var pill = new Border { Height = 70, Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            pill.SetResourceReference(Border.BackgroundProperty, "PrimaryGradBrush");
            pill.SetResourceReference(Border.CornerRadiusProperty, "RowCorner");
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var lb = new TextBlock { Text = label, FontSize = 24, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
            lb.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            lb.SetResourceReference(TextBlock.ForegroundProperty, "OnPrimaryBrush");
            var sub = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.75, Visibility = Visibility.Collapsed };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "OnPrimaryBrush");
            sp.Children.Add(lb);
            sp.Children.Add(sub);
            pill.Child = sp;
            r.Visual = pill;
            if (dynamic != null)
                r.Update = () =>
                {
                    var (l, s, on) = dynamic();
                    pill.Opacity = on ? 1 : 0.4;
                    lb.Text = l;
                    sub.Text = s;
                    sub.Visibility = s.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                };
            return r;
        }

        private Row InfoRow(string icon, string title, string sub, string iconKey = "PrimaryBrush")
        {
            var r = new Row { Height = 88 };
            var g = new Grid { Margin = new Thickness(22, 0, 26, 0), Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var ic = T(r, icon, 22, iconKey);
            ic.FontFamily = (FontFamily)FindResource("IconFont");
            ic.Width = 34;
            g.Children.Add(ic);
            var labels = Labels(r, title, sub);
            labels.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(labels, 1);
            g.Children.Add(labels);
            r.Visual = g;
            r.Accept = () => Play(SfxEvent.MoveEdge, 1f, 0.5f);
            return r;
        }

        private static string MiddleTrim(string path, int max)
        {
            if (path.Length <= max) return path;
            var parts = path.Split('\\');
            string tail = parts[^1];
            for (int i = parts.Length - 2; i > 0 && tail.Length + parts[i].Length + parts[0].Length + 6 <= max; i--) tail = parts[i] + "\\" + tail;
            return parts[0] + "\\…\\" + tail;
        }

        private static string FormatBytes(long b) =>
            b >= 1_000_000_000 ? $"{b / 1_000_000_000.0:0.0} GB" : b >= 1_000_000 ? $"{Math.Max(1, (int)Math.Round(b / 1_000_000.0))} MB" : $"{Math.Max(1, (int)Math.Round(b / 1000.0))} KB";
    }
}
