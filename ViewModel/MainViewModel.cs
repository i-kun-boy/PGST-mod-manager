using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using PstModManager.Core;

namespace PstModManager.ViewModel;

/// <summary>主视图模型：把 core 的数据摊平成 XAML 能直接绑定的属性。</summary>
public class MainViewModel : INotifyPropertyChanged
{
    private ModItem? _selected;
    private string _search = "";
    private string _countText = "0 个";
    private string _subTitleText = "";
    private string _detectText = "";
    private string _pathText = "";
    private string _statusText = "就绪";
    private bool _isEmpty = true;

    public ObservableCollection<ModItem> Mods { get; } = new();
    public ObservableCollection<ModItem> View { get; } = new();

    public string GameName => "PUKEY GODDESS SHOT TRICK";
    public string VersionText => "v1.0.1 · WPF 版";

    public ModItem? Selected
    {
        get => _selected;
        set { _selected = value; Raise(); }
    }

    public string CountText { get => _countText; set { _countText = value; Raise(); } }
    public string SubTitleText { get => _subTitleText; set { _subTitleText = value; Raise(); } }
    public string DetectText { get => _detectText; set { _detectText = value; Raise(); } }
    public string PathText { get => _pathText; set { _pathText = value; Raise(); } }
    public string StatusText { get => _statusText; set { _statusText = value; Raise(); } }
    public bool IsEmpty { get => _isEmpty; set { _isEmpty = value; Raise(); } }

    public string Search
    {
        get => _search;
        set { _search = value ?? ""; Raise(); ApplyFilter(); }
    }

    public void ApplyFilter()
    {
        var q = _search.Trim();
        var list = string.IsNullOrEmpty(q)
            ? Mods.ToList()
            : Mods.Where(m => m.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || m.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || m.StateText.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || m.Key.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        View.Clear();
        foreach (var m in list) View.Add(m);

        CountText = $"{Mods.Count} 个";
        IsEmpty = View.Count == 0;
        var deployed = Mods.Count(m => m.Deployed);
        SubTitleText = $"已部署 {deployed} 个 · 启用 {Mods.Count(m => m.Deployed && m.Enabled)} 个";
    }

    public void ReplaceAll(IEnumerable<ModItem> items, ModItem? keepSelectedKey = null)
    {
        var key = keepSelectedKey?.Key ?? _selected?.Key;
        Mods.Clear();
        foreach (var m in items.OrderBy(m => m.Order).ThenBy(m => m.Name))
        {
            m.LoadPreview();
            Mods.Add(m);
        }
        ApplyFilter();
        Selected = Mods.FirstOrDefault(m => m.Key == key) ?? Mods.FirstOrDefault();
    }

    public void RefreshRow(ModItem mod)
    {
        mod.RefreshAll();
        ApplyFilter();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}