using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Quick_Sab.Models;
using Quick_Sab.Services;
using WinForms = System.Windows.Forms;

namespace Quick_Sab.Views
{
    public partial class MainWindow : Window
    {
        /// <summary>View model of a pinned panel: the panel plus its resolved ActionItems.</summary>
        public class PanelVm
        {
            public PinPanel Panel { get; set; }
            public string Name => Panel.Name;
            public ObservableCollection<PinVm> Items { get; } = new ObservableCollection<PinVm>();
            public string CountText => Items.Count == 1 ? "1 shortcut" : Items.Count + " shortcuts";
        }

        /// <summary>A pinned shortcut inside a panel.</summary>
        public class PinVm
        {
            public ActionItem Item { get; set; }
            public PanelVm Panel { get; set; }
        }

        private readonly BulkObservableCollection<ActionItem> _suggestions = new BulkObservableCollection<ActionItem>();
        private readonly BulkObservableCollection<PanelVm> _panels = new BulkObservableCollection<PanelVm>();

        private HotkeyManager _hotkey;
        private WinForms.NotifyIcon _tray;
        private bool _exiting;
        private bool _suppressHide;
        private bool _refreshingRepos;

        /// <summary>Filter text the suggestion list was last built for (null = must rebuild).</summary>
        private string _suggestionsFilter;

        // Item index: configured actions + named scripts, built once per configuration version.
        // Before, every key lookup and every keystroke rebuilt this list from scratch, so the
        // panel refresh alone was O(pinned keys × items) and grew quadratically with the config.
        private static List<ActionItem> _allItems;
        private static Dictionary<string, ActionItem> _itemsByKey;

        public MainWindow()
        {
            InitializeComponent();
            SuggestionList.ItemsSource = _suggestions;
            PanelsList.ItemsSource = _panels;

            SourceInitialized += (s, e) =>
            {
                _hotkey = new HotkeyManager(this, ToggleLauncher);
                ApplyHotkey();
            };

            ConfigService.ConfigChanged += OnConfigChanged;
            Deactivated += MainWindow_Deactivated;

            CreateTrayIcon();
            RefreshFromConfig();
        }

        // ------------------------------------------------------------------
        // Show / hide
        // ------------------------------------------------------------------

        public void ShowLauncher()
        {
            // Clearing the text triggers TextChanged -> UpdateSuggestions; when it is already
            // empty the list is still valid and only the selection needs resetting.
            if (!string.IsNullOrEmpty(FilterBox.Text)) FilterBox.Text = "";
            else ResetSelection();

            if (!IsVisible) Show();
            WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            FilterBox.Focus();
            Keyboard.Focus(FilterBox);
        }

        public void HideLauncher()
        {
            Hide();
        }

        private void ToggleLauncher()
        {
            if (IsVisible && IsActive)
                HideLauncher();
            else
                ShowLauncher();
        }

        private void MainWindow_Deactivated(object sender, EventArgs e)
        {
            if (_suppressHide || _exiting) return;
            if (ConfigService.Current.HideOnFocusLost)
                HideLauncher();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_exiting)
            {
                e.Cancel = true;
                HideLauncher();
                return;
            }
            base.OnClosing(e);
        }

        private void ExitApplication()
        {
            _exiting = true;
            _hotkey?.Dispose();
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
            Application.Current.Shutdown();
        }

        /// <summary>Runs a modal dialog without the auto-hide-on-focus-lost kicking in.</summary>
        private T RunDialog<T>(Func<T> dialog)
        {
            _suppressHide = true;
            var wasTopmost = Topmost;
            try
            {
                Topmost = false;
                return dialog();
            }
            finally
            {
                Topmost = wasTopmost;
                _suppressHide = false;
                if (IsVisible)
                {
                    Activate();
                    FilterBox.Focus();
                }
            }
        }

        // ------------------------------------------------------------------
        // Config
        // ------------------------------------------------------------------

        private void OnConfigChanged()
        {
            RefreshFromConfig();
            ApplyHotkey();
        }

        private void RefreshFromConfig()
        {
            var cfg = ConfigService.Current;
            HotkeyLabel.Text = cfg.Hotkey?.ToString() ?? "";

            InvalidateItemIndex();
            var byKey = ItemsByKey();

            var panels = new List<PanelVm>(cfg.Panels.Count);
            foreach (var panel in cfg.Panels)
            {
                var vm = new PanelVm { Panel = panel };
                foreach (var key in panel.Keys)
                {
                    if (key != null && byKey.TryGetValue(key, out var item))
                        vm.Items.Add(new PinVm { Item = item, Panel = vm });
                }
                panels.Add(vm);
            }
            _panels.ReplaceAll(panels);

            _refreshingRepos = true;
            try
            {
                GitRepoCombo.ItemsSource = cfg.GitRepos;
                GitRepoCombo.SelectedItem = string.IsNullOrWhiteSpace(cfg.CurrentGitRepo)
                    ? null
                    : cfg.GitRepos.FirstOrDefault(
                          r => string.Equals(r.Path, cfg.CurrentGitRepo, StringComparison.OrdinalIgnoreCase))
                      ?? cfg.GitRepos.FirstOrDefault( // legacy configs stored the name
                          r => string.Equals(r.Name, cfg.CurrentGitRepo, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _refreshingRepos = false;
            }
            CurrentGitRepo = GitRepoCombo.SelectedItem as GitRepo;

            UpdateSuggestions(force: true);
        }

        private void ApplyHotkey()
        {
            if (_hotkey == null) return;
            var error = _hotkey.Register(ConfigService.Current.Hotkey);
            if (error != null)
            {
                HotkeyLabel.Text = "⚠ " + error;
                _tray?.ShowBalloonTip(4000, "Quick_Sab", error, WinForms.ToolTipIcon.Warning);
            }
        }

        /// <summary>Drops the cached item index; it is rebuilt on the next AllItems / ItemsByKey call.</summary>
        private static void InvalidateItemIndex()
        {
            _allItems = null;
            _itemsByKey = null;
        }

        /// <summary>Configured actions plus the named scripts wrapped as Script-typed actions (cached).</summary>
        private static List<ActionItem> AllItems()
        {
            if (_allItems != null) return _allItems;

            var cfg = ConfigService.Current;
            var list = new List<ActionItem>(cfg.Items.Count + cfg.Scripts.Count);
            list.AddRange(cfg.Items);
            foreach (var s in cfg.Scripts)
            {
                if (string.IsNullOrWhiteSpace(s.Name)) continue;
                list.Add(new ActionItem
                {
                    Key = s.Name,
                    Value = s.Content,
                    Type = ActionType.Script,
                    Description = s.Description,
                    WorkingDirectory = s.WorkingDirectory,
                    KeepWindowOpen = s.KeepWindowOpen,
                    ScriptShell = s.Shell
                });
            }
            _allItems = list;
            return list;
        }

        /// <summary>Case-insensitive key -> item index (first occurrence wins, like the old FirstOrDefault).</summary>
        private static Dictionary<string, ActionItem> ItemsByKey()
        {
            if (_itemsByKey != null) return _itemsByKey;

            var dict = new Dictionary<string, ActionItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in AllItems())
            {
                if (i.Key == null) continue;
                if (!dict.ContainsKey(i.Key)) dict.Add(i.Key, i);
            }
            _itemsByKey = dict;
            return dict;
        }

        private static ActionItem FindByKey(string key)
        {
            return key != null && ItemsByKey().TryGetValue(key, out var item) ? item : null;
        }

        private void Config_Click(object sender, RoutedEventArgs e)
        {
            OpenConfig();
        }

        private void OpenConfig()
        {
            RunDialog(() =>
            {
                var win = new ConfigWindow();
                if (IsVisible) win.Owner = this;
                return win.ShowDialog();
            });
        }

        private void Crypto_Click(object sender, RoutedEventArgs e)
        {
            RunDialog(() =>
            {
                var win = new CryptoWindow();
                if (IsVisible) win.Owner = this;
                return win.ShowDialog();
            });
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            OpenAbout();
        }

        private void OpenAbout()
        {
            RunDialog(() =>
            {
                var win = new AboutWindow();
                if (IsVisible) win.Owner = this;
                return win.ShowDialog();
            });
        }

        // ------------------------------------------------------------------
        // Filter / autocomplete
        // ------------------------------------------------------------------

        private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            Placeholder.Visibility = string.IsNullOrEmpty(FilterBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            UpdateSuggestions();
        }

        private void UpdateSuggestions(bool force = false)
        {
            var text = (FilterBox.Text ?? "").Trim();
            if (!force && text == _suggestionsFilter)
            {
                ResetSelection();
                return;
            }
            _suggestionsFilter = text;

            var items = AllItems();

            IEnumerable<ActionItem> result;
            if (string.IsNullOrEmpty(text))
            {
                result = items;
            }
            else
            {
                // Priority: key starts with (0) > key contains (1) > description / value contains (2).
                // Single pass over the items, then a stable sort by rank (keeps config order within a rank).
                const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
                var ranked = new List<KeyValuePair<int, ActionItem>>();
                foreach (var i in items)
                {
                    var key = i.Key ?? "";
                    int rank;
                    if (key.StartsWith(text, cmp)) rank = 0;
                    else if (key.IndexOf(text, cmp) >= 0) rank = 1;
                    else if ((i.Description ?? "").IndexOf(text, cmp) >= 0 || (i.Value ?? "").IndexOf(text, cmp) >= 0) rank = 2;
                    else continue;
                    ranked.Add(new KeyValuePair<int, ActionItem>(rank, i));
                }
                result = ranked.OrderBy(p => p.Key).Select(p => p.Value); // OrderBy is stable
            }

            _suggestions.ReplaceAll(result);
            ResetSelection();
        }

        private void ResetSelection()
        {
            if (_suggestions.Count > 0)
            {
                SuggestionList.SelectedIndex = 0;
                SuggestionList.ScrollIntoView(_suggestions[0]);
            }
        }

        private ActionItem SelectedOrFirst()
        {
            return SuggestionList.SelectedItem as ActionItem ?? _suggestions.FirstOrDefault();
        }

        private void FilterBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    if (!string.IsNullOrEmpty(FilterBox.Text)) FilterBox.Text = "";
                    else HideLauncher();
                    e.Handled = true;
                    break;

                case Key.Enter:
                    ExecuteItem(SelectedOrFirst());
                    e.Handled = true;
                    break;

                case Key.Tab:
                    var sel = SelectedOrFirst();
                    if (sel != null)
                    {
                        FilterBox.Text = sel.Key;
                        FilterBox.CaretIndex = FilterBox.Text.Length;
                    }
                    e.Handled = true;
                    break;

                case Key.Down:
                    MoveSelection(1);
                    e.Handled = true;
                    break;

                case Key.Up:
                    MoveSelection(-1);
                    e.Handled = true;
                    break;

                case Key.P:
                    if (Keyboard.Modifiers == ModifierKeys.Control)
                    {
                        // Ctrl+P: quick toggle in the first panel
                        var item = SelectedOrFirst();
                        if (item != null) TogglePin(item, FirstOrCreatePanel());
                        e.Handled = true;
                    }
                    break;
            }
        }

        private void MoveSelection(int delta)
        {
            if (_suggestions.Count == 0) return;
            var idx = SuggestionList.SelectedIndex + delta;
            if (idx < 0) idx = _suggestions.Count - 1;
            if (idx >= _suggestions.Count) idx = 0;
            SuggestionList.SelectedIndex = idx;
            SuggestionList.ScrollIntoView(SuggestionList.SelectedItem);
        }

        private void Suggestion_Click(object sender, MouseButtonEventArgs e)
        {
            // Clicks on the 📌 button inside the row must not execute the action.
            if (FindAncestor<Button>(e.OriginalSource as DependencyObject) != null) return;

            if (sender is ListBoxItem lbi && lbi.DataContext is ActionItem item)
            {
                ExecuteItem(item);
                e.Handled = true;
            }
        }

        private static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Execution
        // ------------------------------------------------------------------

        private void ExecuteItem(ActionItem item)
        {
            if (item == null) return;

            try
            {
                ActionExecutor.Execute(item);
            }
            catch (Exception ex)
            {
                RunDialog(() => MessageBox.Show(this, "Action \"" + item.Key + "\" failed:\n" + ex.Message,
                    "Quick_Sab", MessageBoxButton.OK, MessageBoxImage.Error));
                return;
            }

            FilterBox.Text = "";
            if (ConfigService.Current.HideAfterAction)
                HideLauncher();
        }

        // ------------------------------------------------------------------
        // Git repositories
        // ------------------------------------------------------------------

        /// <summary>Git repository currently selected in the combo box below the panels (null if none).
        /// Also available as {{CurrentGitRepo}} in action values.</summary>
        public GitRepo CurrentGitRepo
        {
            get => VariableResolver.CurrentGitRepo;
            private set => VariableResolver.CurrentGitRepo = value;
        }

        private void GitRepoCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            CurrentGitRepo = GitRepoCombo.SelectedItem as GitRepo;
            if (_refreshingRepos) return;

            // Persist the selection (repository path) so it is restored on the next start.
            var cfg = ConfigService.Current;
            var path = CurrentGitRepo?.Path ?? "";
            if (!string.Equals(cfg.CurrentGitRepo ?? "", path, StringComparison.OrdinalIgnoreCase))
            {
                cfg.CurrentGitRepo = path;
                ConfigService.Save(cfg);
            }
        }

        private void GitRepoCombo_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(GitRepoCombo.SelectedItem is GitRepo repo) || string.IsNullOrWhiteSpace(repo.Path)) return;

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = repo.Path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                RunDialog(() => MessageBox.Show(this, "Cannot open \"" + repo.Path + "\":\n" + ex.Message,
                    "Quick_Sab", MessageBoxButton.OK, MessageBoxImage.Error));
                return;
            }

            if (ConfigService.Current.HideAfterAction)
                HideLauncher();
        }

        // ------------------------------------------------------------------
        // Pinning
        // ------------------------------------------------------------------

        private static bool IsPinned(ActionItem item, PinPanel panel)
        {
            return panel.Keys.Any(k => string.Equals(k, item.Key, StringComparison.OrdinalIgnoreCase));
        }

        private static void TogglePin(ActionItem item, PinPanel panel)
        {
            if (item == null || panel == null || string.IsNullOrWhiteSpace(item.Key)) return;

            var existing = panel.Keys.FirstOrDefault(k => string.Equals(k, item.Key, StringComparison.OrdinalIgnoreCase));
            if (existing != null) panel.Keys.Remove(existing);
            else panel.Keys.Add(item.Key);

            ConfigService.Save(ConfigService.Current);
        }

        private PinPanel FirstOrCreatePanel()
        {
            var cfg = ConfigService.Current;
            if (cfg.Panels.Count == 0)
                cfg.Panels.Add(new PinPanel { Name = ConfigService.DefaultPanelName });
            return cfg.Panels[0];
        }

        /// <summary>📌 button on a suggestion row: menu listing the panels (checked = already pinned there).</summary>
        private void PinMenu_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button button) || !(button.DataContext is ActionItem item)) return;

            var cfg = ConfigService.Current;
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

            foreach (var panel in cfg.Panels)
            {
                var p = panel;
                var mi = new MenuItem
                {
                    Header = panel.Name,
                    IsCheckable = true,
                    IsChecked = IsPinned(item, panel),
                    StaysOpenOnClick = false
                };
                mi.Click += (s, a) => TogglePin(item, p);
                menu.Items.Add(mi);
            }

            if (cfg.Panels.Count > 0) menu.Items.Add(new Separator());

            var newPanel = new MenuItem { Header = "Pin to a new panel..." };
            newPanel.Click += (s, a) =>
            {
                var panel = CreatePanelInteractive();
                if (panel != null) TogglePin(item, panel);
            };
            menu.Items.Add(newPanel);

            menu.IsOpen = true;
            e.Handled = true;
        }

        private void Pinned_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.DataContext is PinVm pin)
                ExecuteItem(pin.Item);
        }

        private void Unpin_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.DataContext is PinVm pin)
                TogglePin(pin.Item, pin.Panel.Panel);
        }

        // ------------------------------------------------------------------
        // Panels
        // ------------------------------------------------------------------

        private PinPanel CreatePanelInteractive()
        {
            var name = RunDialog(() => InputDialog.Show(this, "New panel", "Panel name:", "New panel"));
            if (name == null) return null;

            var cfg = ConfigService.Current;
            var panel = new PinPanel { Name = name };
            cfg.Panels.Add(panel);
            ConfigService.Save(cfg);
            return panel;
        }

        private void NewPanel_Click(object sender, RoutedEventArgs e)
        {
            CreatePanelInteractive();
        }

        private static PanelVm PanelFrom(object sender)
        {
            return (sender as FrameworkElement)?.DataContext as PanelVm;
        }

        private void RenamePanel_Click(object sender, RoutedEventArgs e)
        {
            var vm = PanelFrom(sender);
            if (vm == null) return;

            var name = RunDialog(() => InputDialog.Show(this, "Rename panel", "Panel name:", vm.Panel.Name));
            if (name == null || name == vm.Panel.Name) return;

            vm.Panel.Name = name;
            ConfigService.Save(ConfigService.Current);
        }

        private void DeletePanel_Click(object sender, RoutedEventArgs e)
        {
            var vm = PanelFrom(sender);
            if (vm == null) return;

            if (vm.Panel.Keys.Count > 0)
            {
                var answer = RunDialog(() => MessageBox.Show(this,
                    "Delete panel \"" + vm.Panel.Name + "\" and its " + vm.Panel.Keys.Count + " shortcut(s)?",
                    "Quick_Sab", MessageBoxButton.YesNo, MessageBoxImage.Question));
                if (answer != MessageBoxResult.Yes) return;
            }

            var cfg = ConfigService.Current;
            cfg.Panels.Remove(vm.Panel);
            ConfigService.Save(cfg);
        }

        private void MovePanelUp_Click(object sender, RoutedEventArgs e) => MovePanel(PanelFrom(sender), -1);
        private void MovePanelDown_Click(object sender, RoutedEventArgs e) => MovePanel(PanelFrom(sender), 1);

        private static void MovePanel(PanelVm vm, int delta)
        {
            if (vm == null) return;
            var cfg = ConfigService.Current;
            var idx = cfg.Panels.IndexOf(vm.Panel);
            var target = idx + delta;
            if (idx < 0 || target < 0 || target >= cfg.Panels.Count) return;
            cfg.Panels.Move(idx, target);
            ConfigService.Save(cfg);
        }

        // ------------------------------------------------------------------
        // Drag & drop: reorder chips inside a panel (or move them to another
        // panel) and reorder the panels themselves by dragging their header.
        // ------------------------------------------------------------------

        private const string PinFormat = "Quick_Sab.PinVm";
        private const string PanelFormat = "Quick_Sab.PanelVm";

        private Point _dragStart;
        private object _dragCandidate;   // PinVm or PanelVm pressed but not yet dragged

        private static int IndexOfKey(IList<string> keys, string key)
        {
            for (var i = 0; i < keys.Count; i++)
                if (string.Equals(keys[i], key, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Insert position in <paramref name="dst"/>.Panel.Keys for a drop on <paramref name="target"/>
        /// (before it, or after it when the pointer is on its right half). -1 = append.</summary>
        private static int DropIndex(PanelVm dst, PinVm target, DragEventArgs e, FrameworkElement chip)
        {
            if (target == null) return -1;
            var idx = IndexOfKey(dst.Panel.Keys, target.Item.Key);
            if (idx < 0) return -1;
            var after = e.GetPosition(chip).X > chip.ActualWidth / 2;
            return after ? idx + 1 : idx;
        }

        private static void MovePin(PinVm source, PanelVm dstVm, int keyIndex)
        {
            if (source == null || dstVm == null) return;
            var src = source.Panel.Panel;
            var dst = dstVm.Panel;
            var key = source.Item.Key;

            var srcIdx = IndexOfKey(src.Keys, key);
            if (srcIdx < 0) return;

            if (ReferenceEquals(src, dst))
            {
                var target = keyIndex < 0 ? dst.Keys.Count - 1 : keyIndex;
                if (target > srcIdx) target--; // the removal shifts everything after the source
                target = Math.Max(0, Math.Min(dst.Keys.Count - 1, target));
                if (target == srcIdx) return;
                src.Keys.Move(srcIdx, target);
            }
            else
            {
                src.Keys.RemoveAt(srcIdx);
                if (IndexOfKey(dst.Keys, key) < 0)
                {
                    var target = keyIndex < 0 || keyIndex > dst.Keys.Count ? dst.Keys.Count : keyIndex;
                    dst.Keys.Insert(target, key);
                }
            }

            ConfigService.Save(ConfigService.Current);
        }

        private static void MovePanelTo(PanelVm source, PanelVm target)
        {
            if (source == null || target == null || ReferenceEquals(source, target)) return;
            var cfg = ConfigService.Current;
            var from = cfg.Panels.IndexOf(source.Panel);
            var to = cfg.Panels.IndexOf(target.Panel);
            if (from < 0 || to < 0 || from == to) return;
            cfg.Panels.Move(from, to);
            ConfigService.Save(cfg);
        }

        private void Drag_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStart = e.GetPosition(null);
            _dragCandidate = (sender as FrameworkElement)?.DataContext;
        }

        private void Drag_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragCandidate == null || e.LeftButton != MouseButtonState.Pressed) return;
            if (!(sender is FrameworkElement fe) || !ReferenceEquals(fe.DataContext, _dragCandidate)) return;

            var delta = e.GetPosition(null) - _dragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            var payload = _dragCandidate;
            _dragCandidate = null;

            var data = new DataObject();
            if (payload is PinVm) data.SetData(PinFormat, payload);
            else if (payload is PanelVm) data.SetData(PanelFormat, payload);
            else return;

            // Starting a drag releases the mouse capture held by the chip button, so a drag
            // never fires the button's Click (the action is not executed by accident).
            _suppressHide = true;
            fe.Opacity = 0.45;
            try { DragDrop.DoDragDrop(fe, data, DragDropEffects.Move); }
            finally
            {
                fe.Opacity = 1;
                _suppressHide = false;
            }
        }

        private static void ShowDropIndicator(Border chip, DragEventArgs e)
        {
            var after = e.GetPosition(chip).X > chip.ActualWidth / 2;
            chip.BorderBrush = Brushes.White;
            chip.BorderThickness = after ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0);
        }

        private static void HideDropIndicator(Border chip)
        {
            chip.BorderThickness = new Thickness(0);
        }

        private void Chip_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            if (e.Data.GetDataPresent(PinFormat) && sender is Border chip)
            {
                e.Effects = DragDropEffects.Move;
                ShowDropIndicator(chip, e);
            }
            e.Handled = true;
        }

        private void Chip_DragLeave(object sender, DragEventArgs e)
        {
            if (sender is Border chip) HideDropIndicator(chip);
        }

        private void Chip_Drop(object sender, DragEventArgs e)
        {
            if (!(sender is Border chip)) return;
            HideDropIndicator(chip);
            e.Handled = true;

            if (!(e.Data.GetData(PinFormat) is PinVm source) || !(chip.DataContext is PinVm target)) return;
            MovePin(source, target.Panel, DropIndex(target.Panel, target, e, chip));
        }

        /// <summary>Drop on the empty area of a panel (or on its header): append to that panel.</summary>
        private void Panel_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(PinFormat) || e.Data.GetDataPresent(PanelFormat)
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void Panel_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            var target = PanelFrom(sender);
            if (target == null) return;

            if (e.Data.GetData(PinFormat) is PinVm pin) MovePin(pin, target, -1);
            else if (e.Data.GetData(PanelFormat) is PanelVm panel) MovePanelTo(panel, target);
        }

        // ------------------------------------------------------------------
        // Top bar / tray
        // ------------------------------------------------------------------

        private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { /* ignore */ }
            }
        }

        private void Hide_Click(object sender, RoutedEventArgs e)
        {
            HideLauncher();
        }

        private void CreateTrayIcon()
        {
            _tray = new WinForms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Text = "Quick_Sab",
                Visible = true
            };

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Show", null, (s, e) => ShowLauncher());
            menu.Items.Add("Settings...", null, (s, e) => { ShowLauncher(); OpenConfig(); });
            menu.Items.Add("Open config.json", null, (s, e) =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = ConfigService.ConfigPath,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Quick_Sab"); }
            });
            menu.Items.Add("About...", null, (s, e) => { ShowLauncher(); OpenAbout(); });
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitApplication());
            _tray.ContextMenuStrip = menu;

            _tray.MouseClick += (s, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left) ToggleLauncher();
            };
        }
    }
}
