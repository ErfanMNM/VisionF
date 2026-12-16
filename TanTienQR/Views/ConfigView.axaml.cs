using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TanTienQR.ViewModels;

namespace TanTienQR.Views;

/// <summary>
/// Tab Cấu hình: tham số camera, PLC, vùng nhớ D, web Checkee và license.
///
/// Dùng chung DataContext với <see cref="MainWindow"/> (chính là
/// <see cref="MainViewModel"/>), nên không cần gán DataContext riêng.
/// </summary>
public partial class ConfigView : UserControl
{
    private ConfigEditorViewModel? _subscribedEditor;

    public ConfigView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => SubscribeToEditor();
        AttachedToVisualTree += (_, _) => SubscribeToEditor();
        DetachedFromVisualTree += (_, _) => UnsubscribeFromEditor();
    }

    private void SubscribeToEditor()
    {
        var editor = (DataContext as MainViewModel)?.ConfigEditor;
        if (ReferenceEquals(editor, _subscribedEditor)) return;
        UnsubscribeFromEditor();
        _subscribedEditor = editor;
        if (_subscribedEditor is not null)
            _subscribedEditor.ValidationFocusRequested += OnValidationFocusRequested;
    }

    private void UnsubscribeFromEditor()
    {
        if (_subscribedEditor is not null)
            _subscribedEditor.ValidationFocusRequested -= OnValidationFocusRequested;
        _subscribedEditor = null;
    }

    private void OnValidationFocusRequested(ConfigFieldViewModel field)
    {
        // SelectedTab changes first; wait for its data template and layout to be
        // attached before searching the visual tree. Retry briefly for headless
        // and slow desktop layouts, while never focusing a stale/cleared error.
        FocusInvalidField(field, attemptsRemaining: 3);
    }

    private void FocusInvalidField(ConfigFieldViewModel field, int attemptsRemaining)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!field.HasError || VisualRoot is null) return;

            var row = this.GetVisualDescendants().OfType<Grid>()
                .FirstOrDefault(control => ReferenceEquals(control.DataContext, field));
            var editor = row?.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
                control is TextBox or NumericUpDown or ComboBox or ToggleSwitch);
            if (row is not null && editor is not null)
            {
                row.BringIntoView();
                editor.Focus();
                return;
            }

            if (attemptsRemaining > 0)
                FocusInvalidField(field, attemptsRemaining - 1);
        }, DispatcherPriority.Loaded);
    }
}
