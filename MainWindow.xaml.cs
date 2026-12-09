using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using PstModManager.Core;
using PstModManager.ViewModel;

namespace PstModManager;

public partial class MainWindow : Window
{
    private readonly AppConfig _cfg;
    private readonly GamePaths _paths;
    private ModStore _store = null!;
    private readonly MainViewModel _vm = new();
    private string _view = "library";
    private string _bgSource = "";   // "" = 默认插画；否则为自定义图片完整路径

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public MainWindow()
    {
        InitializeComponent();

        _paths = new GamePaths(App.ManagerDir);
        _cfg = ConfigStore.Load(_paths.DataDir);

        if (!_paths.Detect(_cfg))
        {
            // 自动识别失败：立刻给手动兜底，并把结果写回配置
            var picked = PickGameFolder("没有自动找到游戏目录。请选择包含 PUKEY_GODDESS_SHOT_TRICK 子目录的游戏根目录：");
            if (picked == null)
            {
                MessageBox.Show("未选择游戏目录，程序将退出。\n下次启动会继续尝试自动识别。",
                    "MOD 管理器", MessageBoxButton.OK, MessageBoxImage.Warning);
                Application.Current.Shutdown();
                return;
            }
            _paths.Bind(picked, "手动选择", _cfg);
            ConfigStore.Save(_paths.DataDir, _cfg);
        }
        else
        {
            _paths.Bind(_paths.GameRoot, _paths.How, _cfg);
            ConfigStore.Save(_paths.DataDir, _cfg);
        }

        _store = new ModStore(_paths, _cfg, Log);
        DataContext = _vm;
        NavList.SelectedIndex = 0;
        RestoreGeometry();
        Loaded += OnLoaded;
        StateChanged += (_, _) => MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        PreviewKeyDown += OnPreviewKeyDown;

        Log($"启动：游戏目录 {_paths.GameRoot}（{_paths.How}）");

        ApplyBackground();     // 背景层：默认插画 或 自定义图片
        PickRandomTallArt();   // 立绘 A/B 随机二选一

        ApplyWin11RoundedCorners(); // Win11 圆角（Win10 自动忽略，无害）
    }

    /// <summary>
    /// Win11：让系统给无边框窗口套原生圆角；Win10 没有 DWMWA_WINDOW_CORNER_PREFERENCE，
    /// 调用返回错误码，静默忽略即可（Win10 保持直角）。
    /// </summary>
    private void ApplyWin11RoundedCorners()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            // DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2
            int pref = 2;
            DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
        }
        catch { /* 老系统/老 DWM：忽略 */ }
    }

    // ------------------------------------------------------------------ 自定义背景
    /// <summary>用户图片文件夹（固定位置，放图即生效，无需改代码）。</summary>
    private string CustomBgDir => Path.Combine(_paths.ManagerDir, "MyBg");

    /// <summary>把用户文件夹里第一张图设为背景；没有就回落到默认插画。</summary>
    private void ApplyBackground()
    {
        try
        {
            _bgSource = "";
            if (Directory.Exists(CustomBgDir))
            {
                var img = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp" }
                    .SelectMany(p => Directory.EnumerateFiles(CustomBgDir, p))
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                _bgSource = img ?? "";
            }

            if (_bgSource.Length > 0)
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(_bgSource, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                ListBg.Source = bmp;
                BgFolderHint.Text = $"自定义背景：{Path.GetFileName(_bgSource)}（文件夹 {CustomBgDir}）";
            }
            else
            {
                ListBg.Source = (ImageSource)FindResource("Img.BgDefault");
                BgFolderHint.Text = $"默认插画 · 想换自己的图？把 png/jpg 放进 {CustomBgDir} 后点「刷新」";
            }
        }
        catch (Exception ex)
        {
            ListBg.Source = (ImageSource)FindResource("Img.BgDefault");
            BgFolderHint.Text = "自定义背景加载失败，已回落默认插画：" + ex.Message;
            Log("[bg] " + ex.Message);
        }
    }

    /// <summary>启动时从立绘 A / B 里随机挑一张显示（两者同构图不同配色，只露一张）。</summary>
    private void PickRandomTallArt()
    {
        bool showA = Random.Shared.Next(2) == 0;
        TallArtA.Visibility = showA ? Visibility.Visible : Visibility.Collapsed;
        TallArtB.Visibility = showA ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PickCustomBg_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择背景图片",
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            Directory.CreateDirectory(CustomBgDir);
            // 复制进固定文件夹再引用，之后用户删掉原位置也不影响
            var dest = Path.Combine(CustomBgDir, Path.GetFileName(dlg.FileName));
            File.Copy(dlg.FileName, dest, overwrite: true);
            ApplyBackground();
            Toast("背景已更换（文件已复制到 MyBg 文件夹）");
        }
        catch (Exception ex)
        {
            Toast("换背景失败：" + ex.Message, true);
        }
    }

    private void ResetBg_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Directory.Exists(CustomBgDir))
                Directory.Delete(CustomBgDir, recursive: true);
            ApplyBackground();
            Toast("已恢复默认插画背景");
        }
        catch (Exception ex)
        {
            Toast("恢复默认失败：" + ex.Message, true);
        }
    }

    /// <summary>窗口尺寸/DPI 兜底：算出来的尺寸在物理像素上超出屏幕时直接最大化，避免底部被裁。</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            // PrimaryScreen* 在不同 DPI 语境下可能是物理像素也可能是 DIP；两种口径下
            // “窗口物理尺寸 > 屏幕尺寸” 都成立才最大化，避免误判。
            var winW = ActualWidth * dpi.DpiScaleX;
            var winH = ActualHeight * dpi.DpiScaleY;
            var scrW = SystemParameters.PrimaryScreenWidth;
            var scrH = SystemParameters.PrimaryScreenHeight;
            if (winW > scrW + 1 || winH > scrH + 1)
                WindowState = WindowState.Maximized;
        }
        catch { /* 取不到 DPI 就算了，按用户配置走 */ }
        Reload(selectKey: null);
        SearchBox.Focus();
    }

    // ------------------------------------------------------------------ 基础
    private void Log(string msg) => ConfigStore.Log(_paths.DataDir, msg);

    private void RestoreGeometry()
    {
        var wa = SystemParameters.WorkArea;
        // 屏幕小于配置尺寸时按工作区收缩，避免窗口超出屏幕导致底部被裁掉
        var maxW = Math.Max(MinWidth, wa.Width * 0.94);
        var maxH = Math.Max(MinHeight, wa.Height * 0.94);
        Width = Math.Min(Math.Max(MinWidth, _cfg.win_width), maxW);
        Height = Math.Min(Math.Max(MinHeight, _cfg.win_height), maxH);

        if (_cfg.win_posX >= 0 && _cfg.win_posX + Width <= wa.Right) Left = _cfg.win_posX;
        else Left = wa.Left + (wa.Width - Width) / 2;
        if (_cfg.win_posY >= 0 && _cfg.win_posY + Height <= wa.Bottom) Top = _cfg.win_posY;
        else Top = wa.Top + Math.Max(0, (wa.Height - Height) / 3);
        if (_cfg.borderlessMaximized == 1) WindowState = WindowState.Maximized;
    }

    private void SaveGeometry()
    {
        _cfg.win_width = (int)Math.Max(MinWidth, ActualWidth);
        _cfg.win_height = (int)Math.Max(MinHeight, ActualHeight);
        if (WindowState == WindowState.Normal)
        {
            _cfg.win_posX = (int)Left;
            _cfg.win_posY = (int)Top;
        }
        _cfg.borderlessMaximized = WindowState == WindowState.Maximized ? 1 : 0;
        ConfigStore.Save(_paths.DataDir, _cfg);
    }

    private static string? PickGameFolder(string title)
    {
        // WPF 没有内置的文件夹选择器（net8 有 OpenFolderDialog）
        var dlg = new OpenFolderDialog { Title = title, Multiselect = false };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    private void Reload(string? selectKey = null)
    {
        var mods = _store.Scan();
        _vm.ReplaceAll(mods, selectKey == null ? null : mods.FirstOrDefault(m => m.Key == selectKey));
        _vm.DetectText = $"已识别：{_paths.How}";
        _vm.PathText = _paths.GameRoot;
        _vm.StatusText = $"~mods：{Directory.EnumerateFileSystemEntries(_paths.DeployDir).Count()} 个文件";
        ModList.ItemsSource = _vm.View;
        SelectInList(_vm.Selected);
    }

    private void SelectInList(ModItem? mod)
    {
        if (mod == null) return;
        ModList.SelectedItem = mod;
        ModList.ScrollIntoView(mod);
    }

    // ------------------------------------------------------------------ 列表 / 搜索
    private void ModList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ModList.SelectedItem is ModItem m) _vm.Selected = m;
    }

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _vm.Search = SearchBox.Text;
        ModList.ItemsSource = _vm.View;
        if (ModList.SelectedItem is ModItem m) _vm.Selected = m;
    }

    private void ModList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ModList.SelectedItem is ModItem m && m.Deployed) SetEnabled(m, !m.Enabled);
    }

    // ------------------------------------------------------------------ 操作
    private ModItem? Current => ModList.SelectedItem as ModItem ?? _vm.Selected;

    private ModItem? RequireCurrent()
    {
        var m = Current;
        if (m == null) Toast("先在列表里选一个模组", true);
        return m;
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择 mod 压缩包（可多选）",
            Filter = "mod 压缩包 (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar|所有文件 (*.*)|*.*",
            Multiselect = true,
        };
        var files = dlg.ShowDialog() == true ? dlg.FileNames : Array.Empty<string>();
        if (files.Length == 0)
        {
            var folder = PickGameFolder("或者选择一个 mod 文件夹（里面放着 modinfo.ini / 容器文件）");
            if (folder == null) return;
            files = new[] { folder };
        }

        int ok = 0, fail = 0;
        foreach (var f in files)
        {
            try
            {
                ImportOne(f);
                ok++;
            }
            catch (Exception ex)
            {
                fail++;
                Log($"[install] {f} 失败：{ex.Message}");
                Toast($"导入失败：{Path.GetFileName(f)} — {ex.Message}", true);
            }
        }
        Reload();
        if (ok > 0) Toast($"已导入 {ok} 个模组" + (fail > 0 ? $"，{fail} 个失败" : ""));
    }

    private void ImportOne(string source) => _store.ImportSource(source);

    private void Deploy_Click(object sender, RoutedEventArgs e)
    {
        var m = RequireCurrent(); if (m == null) return;
        try
        {
            _store.Deploy(m);
            Toast($"已部署：{m.Name}");
            Reload(m.Key);
        }
        catch (Exception ex)
        {
            Log($"[deploy] {m.Key} 失败：{ex}");
            Toast($"部署失败：{ex.Message}", true);
        }
    }

    private void Enable_Click(object sender, RoutedEventArgs e) => Toggle(true);
    private void Disable_Click(object sender, RoutedEventArgs e) => Toggle(false);

    private void Toggle(bool on)
    {
        var m = RequireCurrent(); if (m == null) return;
        SetEnabled(m, on);
    }

    private void SetEnabled(ModItem m, bool on)
    {
        if (!m.Deployed)
        {
            Toast("这个模组还没部署，先点「部署」", true);
            return;
        }
        _store.SetEnabled(m, on);
        _vm.RefreshRow(m);
        Toast(on ? $"已启用：{m.Name}" : $"已停用：{m.Name}");
        Reload(m.Key);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-5);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(5);

    private void Move(int delta)
    {
        var m = RequireCurrent(); if (m == null) return;
        _store.SetOrder(m, m.Order + delta);
        _vm.RefreshRow(m);
        Toast($"{m.Name} 顺序 → {m.Order:000}（数值越大装载越靠后，覆盖优先级越高）");
        Reload(m.Key);
    }

    private void Undeploy_Click(object sender, RoutedEventArgs e)
    {
        var m = RequireCurrent(); if (m == null) return;
        if (_cfg.ModUninstallPrompts == 1)
        {
            var r = MessageBox.Show($"卸载「{m.Name}」？\n有备份的文件会被还原。", "确认卸载",
                MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;
        }
        _store.Undeploy(m);
        _vm.RefreshRow(m);
        Toast($"已卸载：{m.Name}");
        Reload();
    }

    private void Conflicts_Click(object sender, RoutedEventArgs e)
    {
        var hits = _store.Conflicts(_vm.Mods);
        ConflictTitle.Text = hits.Count == 0 ? "冲突检测 · 无冲突" : $"冲突检测 · 发现 {hits.Count} 处";
        if (hits.Count == 0)
        {
            ConflictBody.Text = "没有发现冲突。\n\n检测依据：对每个已部署容器读内容键（utoc 读 chunk id，pak 读内部文件路径），"
                              + "同一内容键被两个模组同时覆盖时计为冲突。\n\n当前模组数：" + _vm.Mods.Count(m => m.Deployed) + " 个已部署。";
        }
        else
        {
            var sb = new System.Text.StringBuilder();
            var groups = hits.GroupBy(h => h.a + "  ×  " + h.b);
            foreach (var g in groups)
            {
                sb.AppendLine($"● {g.Key}    共 {g.Count()} 处重叠");
                foreach (var h in g.Take(8)) sb.AppendLine("    " + h.key);
                if (g.Count() > 8) sb.AppendLine($"    …另有 {g.Count() - 8} 处");
                sb.AppendLine();
            }
            ConflictBody.Text = sb.ToString().TrimEnd();
            foreach (var h in hits.Take(50)) Log($"[conflict] {h.key} <= {h.a} vs {h.b}");
        }
        ConflictPanel.Visibility = Visibility.Visible;
    }

    private void ConflictClose_Click(object sender, RoutedEventArgs e) =>
        ConflictPanel.Visibility = Visibility.Collapsed;

    private void OpenModFolder_Click(object sender, RoutedEventArgs e)
    {
        var m = Current;
        var target = m != null && Directory.Exists(m.SourcePath) ? m.SourcePath : _paths.ModLibDir;
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _store.LaunchGame();
            Toast("正在通过 Steam 启动游戏");
        }
        catch (Exception ex)
        {
            Toast($"启动失败：{ex.Message}", true);
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Reload(Current?.Key);

    // ------------------------------------------------------------------ 导航
    private void Nav_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not System.Windows.Controls.ListBoxItem item) return;
        var tag = item.Tag as string ?? "library";
        if (tag == _view) return;
        _view = tag;
        switch (tag)
        {
            case "conflicts":
                Conflicts_Click(this, new RoutedEventArgs());
                break;
            case "backups":
                ShowBackups();
                break;
            case "settings":
                ShowSettings();
                break;
        }
        // 看完对话框后回到列表（导航只有一个真实页面，其余是惰性对话框）
        if (tag != "library") Dispatcher.BeginInvoke(new Action(() => NavList.SelectedIndex = 0));
    }

    private void ShowBackups()
    {
        var list = _store.Backups();
        if (list.Count == 0)
        {
            Toast("还没有备份（首次覆盖文件时才会生成）");
            return;
        }
        var win = new Window
        {
            Title = "备份还原",
            Width = 560,
            Height = 420,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("B.Surface"),
        };
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
        var title = new System.Windows.Controls.TextBlock
        {
            Text = "每次覆盖游戏文件前都会自动备份，可整包还原：",
            Foreground = (Brush)FindResource("B.Text2"),
            Margin = new Thickness(0, 0, 0, 12),
        };
        panel.Children.Add(title);
        var lb = new System.Windows.Controls.ListBox
        {
            Height = 250,
            Background = (Brush)FindResource("B.BgDeep"),
            Foreground = (Brush)FindResource("B.Text"),
            BorderBrush = (Brush)FindResource("B.Border"),
        };
        foreach (var b in list) lb.Items.Add($"{b.time}    {b.count} 个文件");
        panel.Children.Add(lb);
        var btn = new System.Windows.Controls.Button
        {
            Content = "还原选中备份",
            Style = (Style)FindResource("BtnPrimary"),
            Margin = new Thickness(0, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 140,
        };
        btn.Click += (_, _) =>
        {
            if (lb.SelectedIndex < 0) return;
            var n = _store.RestoreBackup(list[lb.SelectedIndex].path);
            Toast($"已还原 {n} 个文件");
            win.Close();
            Reload();
        };
        panel.Children.Add(btn);
        win.Content = panel;
        win.ShowDialog();
    }

    private void ShowSettings()
    {
        var text = $"""
            游戏根目录     : {_paths.GameRoot}
            项目目录       : {Path.Combine(_paths.GameRoot, GamePaths.Project)}
            部署目录       : {_paths.DeployDir}
            管理器目录     : {_paths.ManagerDir}
            mod 库         : {_paths.ModLibDir}
            备份目录       : {_paths.BackupDir}
            配置/日志      : {_paths.DataDir}
            识别方式       : {_paths.How}

            判定顺序：配置相对路径 → 配置绝对路径 → 管理器目录向上查找 Shipping.exe
                      → Steam 库 / appmanifest → 常见盘符穷举 → 手动选择
            """;
        var win = new Window
        {
            Title = "路径设置",
            Width = 720,
            Height = 430,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("B.Surface"),
        };
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Foreground = (Brush)FindResource("B.Text"),
            LineHeight = 20,
        });
        var bar = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(0, 16, 0, 0),
        };
        var reDetect = new System.Windows.Controls.Button
        {
            Content = "重新自动识别", Style = (Style)FindResource("BtnPrimary"),
            MinWidth = 130, Margin = new Thickness(0, 0, 8, 0),
        };
        reDetect.Click += (_, _) =>
        {
            _cfg.game_root = "";
            _cfg.game_root_rel = "";
            if (_paths.Detect(_cfg))
            {
                _paths.Bind(_paths.GameRoot, _paths.How, _cfg);
                ConfigStore.Save(_paths.DataDir, _cfg);
                Toast($"识别成功：{_paths.GameRoot}");
                win.Close();
                Reload();
            }
            else
            {
                Toast("自动识别仍失败，请手动选择目录", true);
            }
        };
        var manual = new System.Windows.Controls.Button
        {
            Content = "手动选择…", Style = (Style)FindResource("BtnGhost"), MinWidth = 120,
        };
        manual.Click += (_, _) =>
        {
            var folder = PickGameFolder("选择游戏根目录");
            if (folder == null) return;
            if (!GamePaths.LooksLikeGameRoot(folder))
            {
                var r = MessageBox.Show("该目录不像游戏根目录（缺 Shipping.exe 或 Content\\Paks\\*.utoc）。继续使用？",
                    "确认", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (r != MessageBoxResult.OK) return;
            }
            _paths.Bind(folder, "手动选择", _cfg);
            ConfigStore.Save(_paths.DataDir, _cfg);
            Toast($"已保存：{folder}");
            win.Close();
            Reload();
        };
        bar.Children.Add(reDetect);
        bar.Children.Add(manual);
        panel.Children.Add(bar);
        win.Content = panel;
        win.ShowDialog();
    }

    // ------------------------------------------------------------------ 窗口控制
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        SaveGeometry();
        base.OnClosing(e);
    }

    // ------------------------------------------------------------------ Toast
    private void Toast(string text, bool isError = false)
    {
        ToastText.Text = text;
        var border = (Border)ToastHost;
        border.BorderBrush = (Brush)FindResource(isError ? "B.Accent" : "B.Gold");
        var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160));
        ToastHost.BeginAnimation(OpacityProperty, anim);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(isError ? 4200 : 2400) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
            ToastHost.BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }

    // ------------------------------------------------------------------ 快捷键
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F5:
                Reload(Current?.Key); e.Handled = true; break;
            case Key.F11:
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                e.Handled = true; break;
            case Key.Delete:
                Undeploy_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.Enter:
                if (Current is { Deployed: true } m) SetEnabled(m, !m.Enabled);
                e.Handled = true; break;
            case Key.O when Keyboard.Modifiers == ModifierKeys.Control:
                Install_Click(this, new RoutedEventArgs()); e.Handled = true; break;
        }
    }
}