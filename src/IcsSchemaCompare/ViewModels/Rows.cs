using System;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Localization;

namespace IcsSchemaCompare.ViewModels;

public sealed class ObjectRowViewModel
{
    private readonly Action<ObjectRowViewModel>? _onCheckedChanged;

    public ObjectRowViewModel(DiffEntry entry, Strings strings, bool isChecked, Action<ObjectRowViewModel>? onCheckedChanged)
    {
        Entry = entry;
        L = strings;
        _isChecked = isChecked;
        _onCheckedChanged = onCheckedChanged;
    }

    public DiffEntry Entry { get; }
    public Strings L { get; }
    public string Key => Entry.Key;
    public string Name => Entry.Name;
    public string Schema => string.IsNullOrEmpty(Entry.Schema) ? "—" : Entry.Schema;
    public string KindText => Entry.KindText;
    public DiffStatus Status => Entry.Status;
    public string StatusKey => Entry.Status.ToString();
    public bool IsSame => Entry.Status == DiffStatus.Same;

    public string StatusText => Entry.Status switch
    {
        DiffStatus.Different => L.IsArabic ? "مختلف" : "Different",
        DiffStatus.OnlyInSource => L.IsArabic ? "المصدر فقط" : "Source only",
        DiffStatus.OnlyInTarget => L.IsArabic ? "الهدف فقط" : "Target only",
        _ => L.IsArabic ? "متطابق" : "Identical"
    };

    public string DetailsText => string.Join(Environment.NewLine, Entry.Details);

    private bool _isChecked;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            _onCheckedChanged?.Invoke(this);
        }
    }

    public void RaiseLanguage() => OnChanged(nameof(StatusText));

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged(string name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}

public sealed class TypeNodeViewModel : System.ComponentModel.INotifyPropertyChanged
{
    public TypeNodeViewModel(ObjectKind? kind, string label, Strings strings)
    {
        Kind = kind;
        _label = label;
        L = strings;
    }

    public ObjectKind? Kind { get; }
    public Strings L { get; }

    private string _label;
    public string Label
    {
        get => _label;
        set { if (_label == value) return; _label = value; Raise(nameof(Label)); }
    }

    private int _count;
    public int Count
    {
        get => _count;
        set
        {
            if (_count == value) return;
            _count = value;
            Raise(nameof(Count));
            Raise(nameof(CountText));
        }
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected == value) return; _isSelected = value; Raise(nameof(IsSelected)); }
    }

    public string CountText => _count.ToString("N0");

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public void Raise(string name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}

public sealed class StatusLegendViewModel : System.ComponentModel.INotifyPropertyChanged
{
    public StatusLegendViewModel(DiffStatus? status, string label, string colorKey, string softKey)
    {
        Status = status;
        _label = label;
        ColorKey = colorKey;
        SoftKey = softKey;
    }

    public DiffStatus? Status { get; }

    private string _label;
    public string Label
    {
        get => _label;
        set { if (_label == value) return; _label = value; Raise(nameof(Label)); }
    }

    public string ColorKey { get; }
    public string SoftKey { get; }

    private int _count;
    public int Count
    {
        get => _count;
        set
        {
            if (_count == value) return;
            _count = value;
            Raise(nameof(Count));
            Raise(nameof(CountText));
        }
    }

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set { if (_isActive == value) return; _isActive = value; Raise(nameof(IsActive)); }
    }

    public string CountText => _count.ToString("N0");

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public void Raise(string name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}

public sealed class ScriptLineViewModel
{
    public int Number { get; init; }
    public string NumberText => Number > 0 ? Number.ToString() : "";
    public string Text { get; init; } = "";
    public string Prefix { get; init; } = "";
    public string Kind { get; init; } = "Context"; // Context | Added | Removed | Separator | Warning
    public bool IsSeparator => Kind == "Separator";
    public string ObjectKey { get; init; } = "";
    public string Title { get; init; } = "";
}

public sealed class ReportRowViewModel
{
    public int Index { get; init; }
    public string ObjectLabel { get; init; } = "";
    public bool Success { get; init; }
    public string StatusText { get; init; } = "";
    public string Message { get; init; } = "";
    public string Statement { get; init; } = "";
    public string DurationText { get; init; } = "";
}
