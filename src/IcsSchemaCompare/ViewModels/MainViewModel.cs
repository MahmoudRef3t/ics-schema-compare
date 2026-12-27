using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Localization;
using IcsSchemaCompare.Services;

namespace IcsSchemaCompare.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private const int MaxScriptLines = 20000;

    private readonly SchemaReader _reader = new();
    private readonly SchemaComparer _comparer = new();
    private readonly ScriptBuilder _scriptBuilder = new();
    private readonly ScriptExecutor _executor = new();
    private readonly AppSettingsDto _settings;

    private SchemaSnapshot? _source;
    private SchemaSnapshot? _target;
    private ComparisonResult? _result;
    private ScriptPlan _plan = new();
    private bool _busy;
    private string _statusText = "";
    private string _lastCompareText = "";
    private bool _showIdentical;
    private string _searchText = "";
    private int _activeTab;
    private DiffStatus? _statusFilter;
    private ObjectRowViewModel? _selectedRow;
    private bool _suppressRebuild;
    private bool _isDark;

    public MainViewModel()
    {
        _settings = ConnectionStore.Load();
        Strings = new Strings();
        Strings.SetArabic(_settings.Arabic);
        _showIdentical = _settings.ShowIdentical;

        TypeNodes = new ObservableCollection<TypeNodeViewModel>
        {
            new(ObjectKind.StoredProcedure, "Stored Procedures", Strings),
            new(ObjectKind.Table, "Tables", Strings),
            new(ObjectKind.View, "Views", Strings),
            new(ObjectKind.Trigger, "Triggers", Strings),
            new(ObjectKind.Function, "Functions", Strings),
            new(ObjectKind.Synonym, "Synonyms", Strings),
            new(ObjectKind.Schema, "Schemas", Strings)
        };

        Legend = new ObservableCollection<StatusLegendViewModel>
        {
            new(DiffStatus.Different, Strings.DifferentText, "OrangeBrush", "OrangeSoft"),
            new(DiffStatus.OnlyInSource, Strings.OnlyInSourceText, "RedBrush", "RedSoft"),
            new(DiffStatus.OnlyInTarget, Strings.OnlyInTargetText, "PurpleBrush", "PurpleSoft"),
            new(DiffStatus.Same, Strings.SameText, "TextMuted", "GreySoft")
        };

        Rows = new ObservableCollection<ObjectRowViewModel>();
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = FilterRow;

        CompareCommand = new AsyncCommand(CompareAsync);
        RefreshCommand = new AsyncCommand(RefreshAsync);
        RunCommand = new AsyncCommand(RunAsync);
        PickSourceCommand = new RelayCommand(() => ConnectionRequested?.Invoke(true));
        PickTargetCommand = new RelayCommand(() => ConnectionRequested?.Invoke(false));
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        SetLightCommand = new RelayCommand(() => ApplyTheme(false));
        SetDarkCommand = new RelayCommand(() => ApplyTheme(true));
        SetArabicCommand = new RelayCommand(() => SetLanguage(true));
        SetEnglishCommand = new RelayCommand(() => SetLanguage(false));
        SelectAllCommand = new RelayCommand(() => SetAllChecked(true));
        ClearAllCommand = new RelayCommand(() => SetAllChecked(false));
        CopyScriptCommand = new RelayCommand(CopyScript);
        SaveScriptCommand = new RelayCommand(SaveScript);
        ShowUndoCommand = new RelayCommand(() => ActiveTab = 1);
        SelectTypeCommand = new RelayCommand(p =>
        {
            if (p is TypeNodeViewModel node) SelectedType = node;
        });
        SelectLegendCommand = new RelayCommand(p =>
        {
            if (p is not StatusLegendViewModel legend) return;
            _statusFilter = _statusFilter == legend.Status ? null : legend.Status;
            foreach (var l in Legend) l.IsActive = l.Status == _statusFilter;
            if (legend.Status == DiffStatus.Same && _statusFilter != null) ShowIdentical = true;
            RowsView.Refresh();
            UpdateTypeTitle();
        });

        StatusText = Strings.IdleText;
        _isDark = _settings.DarkMode;

        if (_settings.LastSource != null) SetConnection(true, ConnectionStore.FromDto(_settings.LastSource), null);
        if (_settings.LastTarget != null) SetConnection(false, ConnectionStore.FromDto(_settings.LastTarget), null);
    }

    // ---------- events / hooks ----------

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<bool>? ConnectionRequested;
    public event Action<string>? ScrollToObjectRequested;

    public Func<string, string, bool>? ConfirmHandler { get; set; }
    public Action<string, string>? MessageHandler { get; set; }

    public Strings Strings { get; }

    // ---------- collections ----------

    public ObservableCollection<TypeNodeViewModel> TypeNodes { get; }
    public ObservableCollection<StatusLegendViewModel> Legend { get; }
    public ObservableCollection<ObjectRowViewModel> Rows { get; }
    public ICollectionView RowsView { get; }
    public ObservableCollection<ReportRowViewModel> ReportRows { get; } = new();

    private IReadOnlyList<ScriptLineViewModel> _scriptLines = Array.Empty<ScriptLineViewModel>();
    public IReadOnlyList<ScriptLineViewModel> ScriptLines
    {
        get => _scriptLines;
        private set { _scriptLines = value; Raise(nameof(ScriptLines)); }
    }

    private IReadOnlyList<ScriptLineViewModel> _undoLines = Array.Empty<ScriptLineViewModel>();
    public IReadOnlyList<ScriptLineViewModel> UndoLines
    {
        get => _undoLines;
        private set { _undoLines = value; Raise(nameof(UndoLines)); }
    }

    // ---------- commands ----------

    public AsyncCommand CompareCommand { get; }
    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand RunCommand { get; }
    public RelayCommand PickSourceCommand { get; }
    public RelayCommand PickTargetCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand SetLightCommand { get; }
    public RelayCommand SetDarkCommand { get; }
    public RelayCommand SetArabicCommand { get; }
    public RelayCommand SetEnglishCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearAllCommand { get; }
    public RelayCommand CopyScriptCommand { get; }
    public RelayCommand SaveScriptCommand { get; }
    public RelayCommand ShowUndoCommand { get; }
    public RelayCommand SelectTypeCommand { get; }
    public RelayCommand SelectLegendCommand { get; }

    // ---------- simple state ----------

    public ConnectionSettings SourceSettings { get; private set; } = new();
    public ConnectionSettings TargetSettings { get; private set; } = new();

    public bool HasSource => !SourceSettings.IsEmpty;
    public bool HasTarget => !TargetSettings.IsEmpty;

    public string SourceTitle => HasSource ? SourceSettings.Database : Strings.NotConnectedText;
    public string SourceSubtitle => HasSource
        ? SourceSettings.Server + " · " + (_source != null ? Strings.N(_source.Objects.Count) + " " + Strings.ObjectsWordText(_source.Objects.Count)
                                          : Busy ? Strings.ReadingText : Strings.PickConnectionText)
        : Strings.PickConnectionText;
    public string TargetTitle => HasTarget ? TargetSettings.Database : Strings.NotConnectedText;
    public string TargetSubtitle => HasTarget
        ? TargetSettings.Server + " · " + (_target != null ? Strings.N(_target.Objects.Count) + " " + Strings.ObjectsWordText(_target.Objects.Count)
                                          : Busy ? Strings.ReadingText : Strings.PickConnectionText)
        : Strings.PickConnectionText;
    /// <summary>Arabic lays the whole window out right to left; English stays left to right.</summary>
    public System.Windows.FlowDirection LayoutFlow =>
        Strings.IsArabic ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;

    public string FooterCountText => Strings.N(ChangedCount) + " / " + Strings.N(TotalObjects) + " " + Strings.ObjectsWordText(TotalObjects);

    public string EngineBadge => !string.IsNullOrEmpty(TargetBadge) ? TargetBadge : SourceBadge;

    public string SourceBadge => _source == null ? "" : SqlVersionName(_source);
    public string TargetBadge => _target == null ? "" : SqlVersionName(_target);

    private static string SqlVersionName(SchemaSnapshot s)
    {
        var v = s.ProductVersion ?? "";
        if (s.CompatibilityLevel == 100 || v.StartsWith("10.")) return "SQL Server 2008";
        if (v.StartsWith("11.")) return "SQL Server 2012";
        if (v.StartsWith("12.")) return "SQL Server 2014";
        if (v.StartsWith("13.")) return "SQL Server 2016";
        if (v.StartsWith("14.")) return "SQL Server 2017";
        if (v.StartsWith("15.")) return "SQL Server 2019";
        if (v.StartsWith("16.")) return "SQL Server 2022";
        return v.Length > 0 ? "SQL Server " + v : "SQL Server";
    }

    public bool Busy
    {
        get => _busy;
        private set
        {
            if (_busy == value) return;
            _busy = value;
            Raise(nameof(Busy));
            Raise(nameof(IsIdle));
            RefreshCommands();
        }
    }

    public bool IsIdle => !_busy;

    public string StatusText
    {
        get => _statusText;
        private set { _statusText = value; Raise(nameof(StatusText)); Raise(nameof(ReportHeaderText)); }
    }

    /// <summary>The report tab says so honestly before anything has run.</summary>
    public string ReportHeaderText => ReportRows.Count == 0
        ? (Strings.IsArabic ? "لم يتم التنفيذ بعد" : "Not run yet")
        : StatusText;

    public string LastCompareText
    {
        get => _lastCompareText;
        private set { _lastCompareText = value; Raise(nameof(LastCompareText)); }
    }

    public bool ShowIdentical
    {
        get => _showIdentical;
        set
        {
            if (_showIdentical == value) return;
            _showIdentical = value;
            Raise(nameof(ShowIdentical));
            RowsView.Refresh();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value) return;
            _searchText = value;
            Raise(nameof(SearchText));
            RowsView.Refresh();
        }
    }

    public int ActiveTab
    {
        get => _activeTab;
        set
        {
            if (_activeTab == value) return;
            _activeTab = value;
            Raise(nameof(ActiveTab));
        }
    }

    public bool IsDark
    {
        get => _isDark;
        set { if (_isDark == value) return; _isDark = value; Raise(nameof(IsDark)); }
    }

    public TypeNodeViewModel? SelectedType
    {
        get => _selectedType;
        set
        {
            if (value == null || ReferenceEquals(value, _selectedType)) return;
            _selectedType = value;
            foreach (var n in TypeNodes) n.IsSelected = ReferenceEquals(n, value);
            Raise(nameof(SelectedType));
            RowsView.Refresh();
            UpdateTypeTitle();
        }
    }

    private TypeNodeViewModel? _selectedType;

    public string SelectedTypeTitle
    {
        get
        {
            var kind = _selectedType?.Kind;
            if (kind == null)
                return Strings.AllTypesText;
            var count = _result == null ? 0 : _result.Entries.Count(e => e.Kind == kind && e.Status != DiffStatus.Same);
            return ObjectKindText.Plural(kind.Value) + " · " + count.ToString("N0");
        }
    }

    public ObjectRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            _selectedRow = value;
            Raise(nameof(SelectedRow));
            Raise(nameof(SelectedObjectTitle));
            Raise(nameof(SelectedObjectChangedText));
            if (value != null) ScrollToObjectRequested?.Invoke(value.Key);
        }
    }

    public string SelectedObjectTitle => _selectedRow == null ? "" : _selectedRow.KindText + " " + _selectedRow.Schema + "." + _selectedRow.Name;

    public string SelectedObjectChangedText
    {
        get
        {
            if (_selectedRow == null) return "";
            int changed = 0;
            foreach (var st in _plan.Statements)
            {
                if (st.IsSeparator || st.IsWarning) continue;
                if (!string.Equals(st.ObjectKey, _selectedRow.Key, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(st.OldText)) continue;
                foreach (var d in LineDiffer.Diff(st.OldText, st.Text))
                    if (d.Kind != DiffLineKind.Context) changed++;
            }
            return Strings.N(changed) + " " + Strings.LinesChangedWordText(changed);
        }
    }

    public int ChangedCount => _result?.ChangedCount ?? 0;
    public int TotalObjects => _result?.Entries.Count ?? 0;
    public string DiffSummary => Strings.IsArabic
            ? "من " + Strings.N(TotalObjects) + " " + Strings.ObjectsWordText(TotalObjects)
            : "of " + Strings.N(TotalObjects) + " " + Strings.ObjectsWordText(TotalObjects);
    public double ChangedPercent => TotalObjects == 0 ? 0 : Math.Round(ChangedCount * 100.0 / TotalObjects, 0);
    public string ProgressText => ChangedPercent.ToString("0") + "%";

    public int ScriptLineCount => _plan.Statements.Count(s => !s.IsSeparator && !s.IsWarning);
    public string ScriptLineCountText => Strings.N(ScriptLineCount) + " " + Strings.LinesWordText;
    public int ScriptObjectCount => _plan.ObjectCount;
    public string ScriptObjectCountText => Strings.N(ScriptObjectCount) + " " + Strings.ObjectsWordText(ScriptObjectCount);

    public bool HasResult => _result != null;
    public bool CanRun => _plan.Statements.Any(s => !s.IsSeparator && !s.IsWarning) && HasTarget;
    public string TargetReadyText => HasTarget ? TargetSettings.Database : Strings.NotConnectedText;

    private readonly Dictionary<string, int> _objectChangedCounts = new(StringComparer.OrdinalIgnoreCase);

    // ---------- connection ----------

    public void SetConnection(bool isSource, ConnectionSettings settings, SchemaSnapshot? snapshot)
    {
        if (isSource)
        {
            SourceSettings = settings;
            _source = snapshot;
            Raise(nameof(SourceSettings));
            Raise(nameof(HasSource));
            Raise(nameof(SourceTitle));
            Raise(nameof(SourceSubtitle));
            Raise(nameof(SourceBadge));
        }
        else
        {
            TargetSettings = settings;
            _target = snapshot;
            Raise(nameof(TargetSettings));
            Raise(nameof(HasTarget));
            Raise(nameof(TargetTitle));
            Raise(nameof(TargetSubtitle));
            Raise(nameof(TargetBadge));
            Raise(nameof(TargetReadyText));
        }
        Raise(nameof(CanRun));
        RefreshCommands();
        SaveSettings();
    }

    public void SetSnapshot(bool isSource, SchemaSnapshot snapshot)
    {
        if (isSource) _source = snapshot; else _target = snapshot;
        Raise(nameof(SourceSubtitle));
        Raise(nameof(TargetSubtitle));
        Raise(nameof(SourceBadge));
        Raise(nameof(TargetBadge));
    }

    private void SaveSettings()
    {
        _settings.ShowIdentical = _showIdentical;
        _settings.DarkMode = _isDark;
        _settings.Arabic = Strings.IsArabic;
        if (!SourceSettings.IsEmpty) _settings.LastSource = ConnectionStore.ToDto(SourceSettings);
        if (!TargetSettings.IsEmpty) _settings.LastTarget = ConnectionStore.ToDto(TargetSettings);
        ConnectionStore.Save(_settings);
    }

    // ---------- compare ----------

    private async Task CompareAsync()
    {
        if (!HasSource || !HasTarget)
        {
            MessageHandler?.Invoke(Strings.ErrorText, Strings.NoConnectionTitle);
            return;
        }
        Busy = true;
        StatusText = Strings.ReadingText;
        try
        {
            var progress = new Progress<string>(m => StatusText = m);
            var source = await Task.Run(() => _reader.ReadAsync(SourceSettings, progress, CancellationToken.None));
            var target = await Task.Run(() => _reader.ReadAsync(TargetSettings, progress, CancellationToken.None));
            _source = source;
            _target = target;
            StatusText = Strings.ComparingText;
            var result = await Task.Run(() => _comparer.Compare(source, target));
            ApplyResult(result);
        }
        catch (Exception ex)
        {
            AppLog.Error("Compare failed", ex);
            StatusText = Strings.ErrorText + ": " + SqlErrorText.Describe(ex, Strings.IsArabic).Split('\n')[0];
            MessageHandler?.Invoke(Strings.ErrorText, SqlErrorText.Describe(ex, Strings.IsArabic));
        }
        finally
        {
            Busy = false;
            Raise(nameof(SourceSubtitle));
            Raise(nameof(TargetSubtitle));
            Raise(nameof(SourceBadge));
            Raise(nameof(TargetBadge));
        }
    }

    private async Task RefreshAsync()
    {
        if (!HasTarget)
        {
            await CompareAsync();
            return;
        }
        Busy = true;
        StatusText = Strings.ReadingText;
        try
        {
            var progress = new Progress<string>(m => StatusText = m);
            var target = await Task.Run(() => _reader.ReadAsync(TargetSettings, progress, CancellationToken.None));
            _target = target;
            Raise(nameof(TargetSubtitle));
            Raise(nameof(TargetBadge));
            if (_source != null)
            {
                var result = await Task.Run(() => _comparer.Compare(_source, target));
                ApplyResult(result);
            }
            else
            {
                StatusText = Strings.IdleText;
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Refresh failed", ex);
            StatusText = Strings.ErrorText + ": " + SqlErrorText.Describe(ex, Strings.IsArabic).Split('\n')[0];
            MessageHandler?.Invoke(Strings.ErrorText, SqlErrorText.Describe(ex, Strings.IsArabic));
        }
        finally
        {
            Busy = false;
        }
    }

    public void ApplyResult(ComparisonResult result)
    {
        _result = result;
        _objectChangedCounts.Clear();
        Rows.Clear();
        foreach (var e in result.Entries)
        {
            var row = new ObjectRowViewModel(e, Strings, e.Status != DiffStatus.Same, OnRowChecked);
            Rows.Add(row);
        }

        foreach (var node in TypeNodes)
            node.Count = node.Kind == null ? result.ChangedCount : result.CountByKind(node.Kind.Value);

        foreach (var legend in Legend)
            legend.Count = legend.Status == null ? result.Entries.Count : result.CountByStatus(legend.Status.Value);

        var firstWithDiffs = TypeNodes.OrderByDescending(t => t.Count).FirstOrDefault(t => t.Count > 0) ?? TypeNodes[0];
        _selectedType = firstWithDiffs;
        foreach (var n in TypeNodes) n.IsSelected = ReferenceEquals(n, firstWithDiffs);

        _statusFilter = null;
        LastCompareText = DateTime.Now.ToString("HH:mm");
        RowsView.Refresh();
        Raise(nameof(ChangedCount));
        Raise(nameof(TotalObjects));
        Raise(nameof(DiffSummary));
        Raise(nameof(ChangedPercent));
        Raise(nameof(ProgressText));
        Raise(nameof(HasResult));
        Raise(nameof(SelectedType));
        UpdateTypeTitle();
        RefreshLegend();
        RebuildScript();
        StatusText = ChangedCount == 0
            ? Strings.NoDifferencesText
            : Strings.DoneText + " · \u200E" + ChangedCount.ToString("N0") + " / " + TotalObjects.ToString("N0") + "\u200E";
        SelectedRow = Rows.FirstOrDefault(r => !r.IsSame);
    }

    private void RefreshLegend()
    {
        foreach (var l in Legend) l.Raise(nameof(StatusLegendViewModel.CountText));
        Raise(nameof(Legend));
    }

    private void UpdateTypeTitle() => Raise(nameof(SelectedTypeTitle));

    private void OnRowChecked(ObjectRowViewModel row)
    {
        if (_suppressRebuild) return;
        RebuildScript();
    }

    private void SetAllChecked(bool value)
    {
        _suppressRebuild = true;
        foreach (var row in RowsView.Cast<ObjectRowViewModel>())
            if (!row.IsSame) row.IsChecked = value;
        _suppressRebuild = false;
        RebuildScript();
    }

    private bool FilterRow(object item)
    {
        if (item is not ObjectRowViewModel row) return false;
        if (!ShowIdentical && row.IsSame) return false;
        if (_selectedType?.Kind != null && row.Entry.Kind != _selectedType.Kind.Value) return false;
        if (_statusFilter != null && row.Entry.Status != _statusFilter.Value) return false;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var q = SearchText.Trim();
            var hit = row.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                      || row.Schema.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
            if (!hit) return false;
        }
        return true;
    }

    // ---------- script ----------

    private void RebuildScript()
    {
        if (_result == null)
        {
            _plan = new ScriptPlan();
            ScriptLines = Array.Empty<ScriptLineViewModel>();
            UndoLines = Array.Empty<ScriptLineViewModel>();
            Raise(nameof(ScriptLineCount));
            Raise(nameof(ScriptLineCountText));
            Raise(nameof(ScriptObjectCount));
            Raise(nameof(ScriptObjectCountText));
            Raise(nameof(FooterCountText));
            Raise(nameof(CanRun));
            return;
        }

        var keys = new HashSet<string>(Rows.Where(r => r.IsChecked && !r.IsSame).Select(r => r.Key), StringComparer.OrdinalIgnoreCase);
        _plan = _scriptBuilder.Build(_result, keys);
        ScriptLines = BuildLines(_plan.Statements, false);
        UndoLines = BuildLines(_plan.UndoStatements(), true);
        RecomputeObjectChangeCounts();
        Raise(nameof(ScriptLineCount));
        Raise(nameof(ScriptLineCountText));
        Raise(nameof(ScriptObjectCount));
        Raise(nameof(ScriptObjectCountText));
        Raise(nameof(CanRun));
        Raise(nameof(SelectedObjectChangedText));
        RefreshCommands();
    }

    private void RecomputeObjectChangeCounts()
    {
        _objectChangedCounts.Clear();
        foreach (var st in _plan.Statements)
        {
            if (st.IsSeparator || st.IsWarning) continue;
            int changed = 0;
            if (!string.IsNullOrEmpty(st.OldText))
            {
                foreach (var d in LineDiffer.Diff(st.OldText, st.Text))
                {
                    if (d.Kind == DiffLineKind.Added || d.Kind == DiffLineKind.Removed) changed++;
                }
            }
            _objectChangedCounts.TryGetValue(st.ObjectKey, out var existing);
            _objectChangedCounts[st.ObjectKey] = existing + changed;
        }
    }

    private List<ScriptLineViewModel> BuildLines(IReadOnlyList<ScriptStatement> statements, bool isUndo)
    {
        var lines = new List<ScriptLineViewModel>();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int number = 0;
        int blockAdded = 0;
        int blockRemoved = 0;
        string currentKey = "";

        void FlushBlock()
        {
            if (!string.IsNullOrEmpty(currentKey))
            {
                counts.TryGetValue(currentKey, out var existing);
                counts[currentKey] = existing + blockAdded + blockRemoved;
            }
            blockAdded = 0;
            blockRemoved = 0;
        }

        foreach (var st in statements)
        {
            if (lines.Count >= MaxScriptLines) break;
            if (st.IsSeparator)
            {
                FlushBlock();
                number = 0;
                currentKey = "";
                lines.Add(new ScriptLineViewModel { Kind = "Separator", Title = st.SeparatorTitle });
                continue;
            }
            if (st.IsWarning)
            {
                lines.Add(new ScriptLineViewModel { Kind = "Warning", Text = st.Text, Prefix = "--" });
                continue;
            }
            currentKey = st.ObjectKey;
            List<DiffLine>? diff = null;
            if (!string.IsNullOrEmpty(st.OldText)) diff = LineDiffer.Diff(st.OldText, st.Text);
            if (diff != null)
            {
                foreach (var d in diff)
                {
                    if (lines.Count >= MaxScriptLines) break;
                    number++;
                    if (d.Kind == DiffLineKind.Added) blockAdded++;
                    if (d.Kind == DiffLineKind.Removed) blockRemoved++;
                    lines.Add(new ScriptLineViewModel
                    {
                        Number = number,
                        Text = d.Text,
                        Prefix = d.Kind == DiffLineKind.Added ? "+" : d.Kind == DiffLineKind.Removed ? "-" : "",
                        Kind = d.Kind == DiffLineKind.Added ? "Added" : d.Kind == DiffLineKind.Removed ? "Removed" : "Context",
                        ObjectKey = st.ObjectKey
                    });
                }
            }
            else
            {
                foreach (var line in st.Text.Replace("\r\n", "\n").Split('\n'))
                {
                    if (lines.Count >= MaxScriptLines) break;
                    number++;
                    lines.Add(new ScriptLineViewModel
                    {
                        Number = number,
                        Text = line,
                        Kind = "Context",
                        ObjectKey = st.ObjectKey
                    });
                }
            }
        }
        FlushBlock();

        if (!isUndo)
        {
            _objectChangedCounts.Clear();
            foreach (var kv in counts) _objectChangedCounts[kv.Key] = kv.Value;
        }
        if (lines.Count >= MaxScriptLines)
            lines.Add(new ScriptLineViewModel { Kind = "Warning", Text = "-- السكربت أطول من " + MaxScriptLines.ToString("N0") + " سطر — الحفظ بينزّل السكربت كامل", Prefix = "" });
        return lines;
    }

    private string CurrentScriptText() => _plan.BuildText(true);

    private void CopyScript()
    {
        try
        {
            var text = ActiveTab == 1 ? BuildUndoText() : CurrentScriptText();
            System.Windows.Clipboard.SetText(text);
            StatusText = Strings.CopiedText;
        }
        catch (Exception ex)
        {
            AppLog.Error("Copy failed", ex);
            StatusText = SqlErrorText.Describe(ex, Strings.IsArabic).Split('\n')[0];
        }
    }

    private string BuildUndoText()
    {
        var undoPlan = new ScriptPlan { Statements = _plan.UndoStatements() };
        return undoPlan.BuildText(true);
    }

    private void SaveScript()
    {
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = (ActiveTab == 1 ? "undo-script" : "sync-script") + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".sql",
                Filter = "SQL script (*.sql)|*.sql|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            var text = ActiveTab == 1 ? BuildUndoText() : CurrentScriptText();
            System.IO.File.WriteAllText(dlg.FileName, text, System.Text.Encoding.UTF8);
            StatusText = Strings.SavedText + " · " + dlg.FileName;
            AppLog.Info("Script saved: " + dlg.FileName);
        }
        catch (Exception ex)
        {
            AppLog.Error("Saving script failed", ex);
            MessageHandler?.Invoke(Strings.ErrorText, SqlErrorText.Describe(ex, Strings.IsArabic));
        }
    }

    // ---------- execution ----------

    private async Task RunAsync()
    {
        if (_result == null || !HasTarget) return;
        var statements = _plan.Statements.Where(s => !s.IsSeparator && !s.IsWarning).ToList();
        if (statements.Count == 0) return;

        string undoPath;
        try
        {
            undoPath = ScriptExecutor.WriteUndoScript(_plan);
        }
        catch (Exception ex)
        {
            AppLog.Error("Writing undo script failed", ex);
            MessageHandler?.Invoke(Strings.ErrorText, SqlErrorText.Describe(ex, Strings.IsArabic));
            return;
        }

        var message = Strings.ExecuteText + Environment.NewLine + Environment.NewLine +
                      "الهدف: " + TargetSettings.Caption + Environment.NewLine +
                      statements.Count.ToString("N0") + " statement · " + _plan.ObjectCount.ToString("N0") + " object" + Environment.NewLine +
                      "Undo Script: " + undoPath;
        if (ConfirmHandler != null && !ConfirmHandler(Strings.ExecuteText, message))
        {
            StatusText = Strings.IdleText;
            return;
        }

        Busy = true;
        ActiveTab = 2;
        ReportRows.Clear();
        StatusText = Strings.ExecutingText;
        try
        {
            var progress = new Progress<StatementResult>(r =>
            {
                ReportRows.Add(new ReportRowViewModel
                {
                    Index = r.Index,
                    ObjectLabel = r.ObjectLabel,
                    Success = r.Success,
                    StatusText = r.Success ? Strings.OkText : Strings.FailedText,
                    Message = r.Success ? r.FirstLine : r.Error,
                    Statement = r.StatementText,
                    DurationText = r.DurationMs + " ms"
                });
                StatusText = Strings.ExecutingText + " " + ReportRows.Count + " / " + statements.Count;
            });

            var results = await _executor.ExecuteAsync(TargetSettings, statements, progress, CancellationToken.None);
            var failed = results.FindAll(r => !r.Success).Count;
            StatusText = (failed == 0 ? Strings.DoneText : Strings.DoneText + " — " + failed + " " + Strings.FailedText)
                         + " · " + (results.Count - failed) + "/" + results.Count;
        }
        catch (Exception ex)
        {
            AppLog.Error("Execution failed", ex);
            StatusText = Strings.ErrorText + ": " + SqlErrorText.Describe(ex, Strings.IsArabic).Split('\n')[0];
            MessageHandler?.Invoke(Strings.ErrorText, SqlErrorText.Describe(ex, Strings.IsArabic));
        }
        finally
        {
            Busy = false;
        }
    }

    // ---------- theme / language ----------

    private void ToggleTheme() => ApplyTheme(!IsDark);

    private void ApplyTheme(bool dark)
    {
        IsDark = dark;
        ThemeService.Apply(dark);
        SaveSettings();
    }

    public void ApplyLanguage(bool arabic) => SetLanguage(arabic);

    private void SetLanguage(bool arabic)
    {
        if (Strings.IsArabic == arabic) return;
        Strings.SetArabic(arabic);
        foreach (var row in Rows) row.RaiseLanguage();
        foreach (var node in TypeNodes) node.Raise(nameof(TypeNodeViewModel.CountText));
        Raise(nameof(LayoutFlow));
        Legend[0].Label = Strings.DifferentText;
        Legend[1].Label = Strings.OnlyInSourceText;
        Legend[2].Label = Strings.OnlyInTargetText;
        Legend[3].Label = Strings.SameText;
        Raise(string.Empty);
        Raise(nameof(SelectedTypeTitle));
        SaveSettings();
    }

    private void RefreshCommands()
    {
        CompareCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        RunCommand.RaiseCanExecuteChanged();
        Raise(nameof(CanRun));
    }

    public void ApplyBusyState(string message)
    {
        Busy = true;
        StatusText = message;
    }

    public void LoadDemoReport(bool withFailure)
    {
        ReportRows.Clear();
        Raise(nameof(ReportHeaderText));
        var rows = new (string obj, bool ok, string msg)[]
        {
            ("Schema 102", true, "CREATE SCHEMA [102]"),
            ("Table dbo.ACC_T00", true, "ALTER TABLE [dbo].[ACC_T00] ADD [BRANCH_ID] int NULL"),
            ("Stored Procedure dbo.SP_GL_POST", true, "ALTER PROCEDURE [dbo].[SP_GL_POST]"),
            ("Stored Procedure dbo.SP_ACC_SAVE", true, "ALTER PROCEDURE [dbo].[SP_ACC_SAVE]"),
            ("View dbo.VW_ACC_01", false, "ALTER VIEW [dbo].[VW_ACC_01] — Cannot alter 'dbo.VW_ACC_01' because it is being referenced by object 'SP_REP_TRIAL_BALANCE'."),
            ("Stored Procedure dbo.SP_ACC_STATEMENT", true, "ALTER PROCEDURE [dbo].[SP_ACC_STATEMENT]"),
            ("Trigger dbo.TR_ACC_01", true, "ALTER TRIGGER [dbo].[TR_ACC_01]")
        };
        int i = 0;
        foreach (var row in rows)
        {
            i++;
            ReportRows.Add(new ReportRowViewModel
            {
                Index = i,
                ObjectLabel = row.obj,
                Success = row.ok || !withFailure,
                StatusText = row.ok || !withFailure ? Strings.OkText : Strings.FailedText,
                Message = row.msg,
                DurationText = (row.ok ? 34 : 41) + " ms"
            });
        }
        ActiveTab = 2;
        StatusText = withFailure
            ? Strings.DoneText + " — 1 " + Strings.FailedText + " · 6/7"
            : Strings.DoneText + " · 7/7";
    }

    // ---------- demo data for screenshots / smoke ----------

    /// <summary>Connections filled in, comparison under way, nothing on screen yet.</summary>
    public void LoadDemoInProgress()
    {
        SourceSettings = new ConnectionSettings { Server = "SRV-SQL01\\ICS", Database = "ACCOUNT" };
        TargetSettings = new ConnectionSettings { Server = "SRV-SQL02\\ICS", Database = "ACCOUNT_CITYLAND" };
        Busy = true;
        StatusText = Strings.ReadingText;
        ActiveTab = 0;
    }

    public void LoadDemo()
    {
        var source = DemoData.BuildSource();
        var target = DemoData.BuildTarget();
        _source = source;
        _target = target;
        SourceSettings = new ConnectionSettings { Server = "SRV-SQL01\\ICS", Database = "ACCOUNT" };
        TargetSettings = new ConnectionSettings { Server = "SRV-SQL02\\ICS", Database = "ACCOUNT_CITYLAND" };
        Raise(nameof(SourceSettings));
        Raise(nameof(TargetSettings));
        Raise(nameof(HasSource));
        Raise(nameof(HasTarget));
        Raise(nameof(SourceTitle));
        Raise(nameof(SourceSubtitle));
        Raise(nameof(TargetTitle));
        Raise(nameof(TargetSubtitle));
        Raise(nameof(SourceBadge));
        Raise(nameof(TargetBadge));
        Raise(nameof(TargetReadyText));
        ApplyResult(_comparer.Compare(source, target));
        ActiveTab = 0;
        SelectedRow = Rows.FirstOrDefault(r => r.Name == "SP_GL_POST") ?? Rows.FirstOrDefault();
    }

    // ---------- helpers ----------

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

}
