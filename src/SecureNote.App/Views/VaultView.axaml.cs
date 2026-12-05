using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using AvaloniaEdit.Search;
using SecureNote.App.ViewModels;
using SecureNote.Core.Text;

namespace SecureNote.App.Views;

public partial class VaultView : UserControl
{
    private readonly TextDocument _emptyDocument = new();
    private readonly SearchPanel _searchPanel;
    private VaultViewModel? _vm;

    public VaultView()
    {
        InitializeComponent();
        // macOS: the Cmd key answers like Ctrl (shortcuts, menu hints, tooltips).
        SecureNote.App.Services.PlatformShortcuts.Apply(this);
        // In-note search / replace (Ctrl+F / Ctrl+H): case, whole word and regular expression options.
        _searchPanel = SearchPanel.Install(Editor);
        InitializeFormatting();

        Editor.TextArea.Caret.PositionChanged += (_, _) => RefreshStatus();
        Editor.TextChanged += (_, _) =>
        {
            RefreshStatus();
            OnDocumentTextChanged();
        };
        Editor.TextArea.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name == nameof(Editor.TextArea.OverstrikeMode)) RefreshStatus();
        };
        // Remember that vault text may be in the clipboard, so that locking can clear it.
        Editor.TextArea.TextCopied += (_, _) => { if (_vm is not null) _vm.ClipboardMayHoldVaultData = true; };
        DataContextChanged += (_, _) => Attach(DataContext as VaultViewModel);

        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        // A right-click selects the item under the pointer first, so the context menu acts on it.
        Tree.AddHandler(PointerPressedEvent, OnTreePointerPressed, RoutingStrategies.Tunnel);

        // Files dropped anywhere on the vault page become attachments of the open note.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void Attach(VaultViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.NavigateRequested -= OnNavigateRequested;
            _vm.InsertTextRequested -= OnInsertTextRequested;
            _vm.FormatRequested -= OnFormatRequested;
        }
        _vm = vm;
        if (vm is null)
        {
            Editor.Document = _emptyDocument;
            return;
        }
        vm.PropertyChanged += OnVmPropertyChanged;
        vm.NavigateRequested += OnNavigateRequested;
        vm.InsertTextRequested += OnInsertTextRequested;
        vm.FormatRequested += OnFormatRequested;
        Editor.FontFamily = new FontFamily(vm.EditorFontFamily);
        BuildEncodingMenus(vm);
        ApplyEditorOptions();
        ShowSelectedTab();
    }

    /// <summary>Fills "Interpréter comme" and "Convertir vers" with the main encodings plus every system code page.</summary>
    private void BuildEncodingMenus(VaultViewModel vm)
    {
        InterpretMenu.ItemsSource = Build(vm.InterpretAsCommand);
        ConvertMenu.ItemsSource = Build(vm.ConvertToCommand);

        static List<object> Build(System.Windows.Input.ICommand command)
        {
            var items = new List<object>();
            foreach (var e in VaultViewModel.MainEncodings) items.Add(Item(e, command));
            items.Add(new Separator());
            var others = new MenuItem { Header = "Autres pages de codes" };
            others.ItemsSource = VaultViewModel.OtherEncodings.Select(e => Item(e, command)).ToList();
            items.Add(others);
            return items;
        }

        static MenuItem Item(TextEncodingInfo e, System.Windows.Input.ICommand command) =>
            new() { Header = e.DisplayName.Replace("_", "__", StringComparison.Ordinal), Command = command, CommandParameter = e.Id };
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(VaultViewModel.SelectedTab):
                ShowSelectedTab();
                break;
            case nameof(VaultViewModel.IsRichNote):
            case nameof(VaultViewModel.ShowPreview):
            case nameof(VaultViewModel.RichDisplay):
                UpdateFormattingMode();
                break;
            case nameof(VaultViewModel.EditorFontSize):
                RenderPreview();
                break;
            case nameof(VaultViewModel.ShowInvisibles):
            case nameof(VaultViewModel.ConvertTabsToSpaces):
            case nameof(VaultViewModel.TabWidth):
                ApplyEditorOptions();
                break;
        }
    }

    private void ApplyEditorOptions()
    {
        if (_vm is null) return;
        var o = Editor.Options;
        o.ShowSpaces = _vm.ShowInvisibles;
        o.ShowTabs = _vm.ShowInvisibles;
        o.ShowEndOfLine = _vm.ShowInvisibles;
        o.ConvertTabsToSpaces = _vm.ConvertTabsToSpaces;
        o.IndentationSize = Math.Clamp(_vm.TabWidth, 1, 16);
    }

    private void ShowSelectedTab()
    {
        Editor.Document = _vm?.SelectedTab?.Document ?? _emptyDocument;
        UpdateFormattingMode();
        RefreshStatus();
        if (_vm?.SelectedTab is not null) Editor.Focus();
    }

    private void OnNavigateRequested(int offset, int length)
    {
        var doc = Editor.Document;
        offset = Math.Clamp(offset, 0, doc.TextLength);
        length = Math.Clamp(length, 0, doc.TextLength - offset);
        Editor.Select(offset, length);
        Editor.TextArea.Caret.Offset = offset + length;
        var location = doc.GetLocation(offset);
        Editor.ScrollTo(location.Line, location.Column);
        Editor.Focus();
    }

    private void OnInsertTextRequested(string text)
    {
        if (_vm?.SelectedTab is null) return;
        Editor.Document.Insert(Editor.TextArea.Caret.Offset, text);
        Editor.Focus();
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) && _vm?.SelectedTab is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_vm is null) return;
        var files = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p is not null && File.Exists(p)).Select(p => p!).ToList();
        if (files is { Count: > 0 }) await _vm.AddFilesAsync(files);
    }

    private void RefreshStatus()
    {
        var caret = Editor.TextArea.Caret;
        _vm?.UpdateCaret(caret.Line, caret.Column, Editor.TextArea.OverstrikeMode);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        // On macOS the same shortcuts answer to Cmd (Meta) as well as Ctrl.
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.None;
        if (e.Key == Key.F && (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)
                               || (command != KeyModifiers.None && e.KeyModifiers == (command | KeyModifiers.Shift))))
        {
            OnFocusVaultSearch(sender, e);
            e.Handled = true;
        }
        else if (command != KeyModifiers.None && e.KeyModifiers == command && e.Key is Key.F or Key.H)
        {
            if (e.Key == Key.F) OnFind(sender, e); else OnReplace(sender, e);
            e.Handled = true;
        }
    }

    // ── Édition menu: act on the editor ──
    private void OnUndo(object? sender, RoutedEventArgs e) => Editor.Undo();
    private void OnRedo(object? sender, RoutedEventArgs e) => Editor.Redo();
    private void OnCut(object? sender, RoutedEventArgs e) => Editor.Cut();
    private void OnCopy(object? sender, RoutedEventArgs e) => Editor.Copy();
    private void OnPaste(object? sender, RoutedEventArgs e) => Editor.Paste();
    private void OnSelectAll(object? sender, RoutedEventArgs e) => Editor.SelectAll();

    private void OnFind(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SelectedTab is null) return;
        _searchPanel.IsReplaceMode = false;
        _searchPanel.Open();
    }

    private void OnReplace(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SelectedTab is null) return;
        _searchPanel.IsReplaceMode = true;
        _searchPanel.Open();
    }

    private void OnFocusVaultSearch(object? sender, RoutedEventArgs e)
    {
        VaultSearchBox.Focus();
        VaultSearchBox.SelectAll();
    }

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is null || !e.GetCurrentPoint(Tree).Properties.IsRightButtonPressed) return;
        var item = (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>();
        if (item?.DataContext is TreeNodeViewModel node) _vm.SelectedNode = node;
    }

    private void OnTreeDoubleTapped(object? sender, TappedEventArgs e) => _vm?.OpenSelected();

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm?.OpenSelected();
            e.Handled = true;
        }
    }
}
