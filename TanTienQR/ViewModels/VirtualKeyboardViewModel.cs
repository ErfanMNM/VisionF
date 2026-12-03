using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TanTienQR.ViewModels;

/// <summary>Kiểu bàn phím ảo đang hiển thị.</summary>
public enum KeyboardLayout
{
    /// <summary>Bàn phím chữ: QWERTY + hàng phụ phím tổ hợp tiếng Việt.</summary>
    Alpha = 0,

    /// <summary>Bàn phím số thuần (bàn phím dạng máy POS).</summary>
    Numeric = 1,
}

/// <summary>
/// ViewModel cho bàn phím ảo.
///
/// Bàn phím không tự quản lý focus: nó nhận "ô đang nhập" từ
/// <see cref="TanTienQR.Services.KeyboardService"/> rồi ghi ký tự thẳng vào
/// ô đó. Cách này giữ bàn phím hoạt động đúng với mọi kiểu TextBox
/// (có/không PasswordChar, có/không binding) mà không cần converter.
///
/// Ngoài ra bàn phím có một Ô NHẬP MIRROR (ô nhập trên bàn phím) hiển thị
/// nội dung đang nhập — vì bàn phím có thể che mất ô nhập gốc, người dùng
/// cần nhìn thấy mình đang gõ gì. Ô mirror GÕ ĐƯỢC: mọi thay đổi ở ô mirror
/// đều được ghi ngược vào ô gốc, và ngược lại.
///
/// Đồng bộ hai chiều dùng cờ <see cref="_syncing"/> để tránh ping-pong vô hạn.
/// </summary>
public sealed partial class VirtualKeyboardViewModel : ObservableObject
{
    /// <summary>Ký tự mask mặc định khi hiển thị mật khẩu trên ô mirror.</summary>
    private const char DefaultMaskChar = '•';

    /// <summary>Ô đang nhập ký tự (null = bàn phím đang đóng).</summary>
    private TextBox? _target;

    /// <summary>
    /// Ô nhập MIRROR đang hoạt động trên bàn phím.
    ///
    /// Giữ tham chiếu để đọc vị trí con trỏ / vùng chọn chính xác khi
    /// người dùng gõ trực tiếp, và để đặt con trỏ sau khi bấm phím.
    /// </summary>
    private TextBox? _mirrorBox;

    /// <summary>Cửa sổ sở hữu bàn phím hiện tại (để biết cửa sổ nào hiển thị).</summary>
    private TopLevel? _owner;

    /// <summary>
    /// Cờ đồng bộ: true khi đang chủ động ghi giữa ô mirror và ô gốc.
    ///
    /// Dùng để chặn vòng lặp: ghi vào ô mirror -> ghi vào ô gốc -> ô gốc báo
    /// TextChanged -> ghi lại vào ô mirror -> ... (vô hạn).
    /// </summary>
    private bool _syncing;

    // Sau thao tác lặp để thoát Telex, giữ nguyên phần còn lại của từ.
    private bool _telexLiteralWord;

    /// <summary>Vị trí con trỏ trong ô mirror.</summary>
    private int _mirrorCaret;

    /// <summary>Đầu vùng chọn trong ô mirror (-1 = không chọn).</summary>
    private int _mirrorSelectionStart = -1;

    /// <summary>Cuối vùng chọn trong ô mirror (-1 = không chọn).</summary>
    private int _mirrorSelectionEnd = -1;

    /// <summary>Bàn phím có đang hiển thị không.</summary>
    [ObservableProperty]
    private bool _isVisible;

    /// <summary>Kiểu bàn phím đang hiển thị.</summary>
    [ObservableProperty]
    private KeyboardLayout _layout = KeyboardLayout.Alpha;

    /// <summary>Đang bật Shift (chữ in hoa) không.</summary>
    [ObservableProperty]
    private bool _isShiftOn;

    /// <summary>Tiêu đề hiển thị trên thanh bàn phím (gợi ý ô đang nhập).</summary>
    [ObservableProperty]
    private string _targetHint = string.Empty;

    /// <summary>
    /// Nội dung của ô nhập mirror (ô nhập trên bàn phím).
    ///
    /// Bind hai chiều với ô nhập trong XAML. Mọi thay đổi đều được ghi
    /// ngược vào ô gốc (trừ khi đang trong lúc đồng bộ ngược lại).
    /// </summary>
    [ObservableProperty]
    private string _mirrorText = string.Empty;

    /// <summary>Ô gốc có mask mật khẩu không (có khai báo PasswordChar).</summary>
    [ObservableProperty]
    private bool _isTargetPassword;

    /// <summary>Đang hiện rõ mật khẩu (bỏ mask) hay không.</summary>
    [ObservableProperty]
    private bool _isRevealed;

    /// <summary>
    /// Hàng phím tiếng Việt (ă â ê ô đ ơ ư + các dấu) đang hiện hay không.
    ///
    /// Mặc định ẨN để bàn phím gọn hơn; người dùng bấm nút "Tiếng Việt"
    /// trên thanh trên cùng để bật/tắt hàng này.
    /// </summary>
    [ObservableProperty]
    private bool _isVietnameseKeysVisible;

    /// <summary>Chế độ gõ tiếng Việt Telex; ô mật khẩu luôn nhập nguyên bản.</summary>
    [ObservableProperty]
    private bool _isTelexEnabled = true;

    /// <summary>Trường số chỉ được dùng bố cục số.</summary>
    [ObservableProperty]
    private bool _isNumericOnly;

    public bool CanSwitchLayout => !IsNumericOnly;
    public bool CanSwitchInputMode => IsAlphaLayout && !IsTargetPassword;
    public bool IsTelexActive => IsAlphaLayout && IsTelexEnabled && !IsTargetPassword;
    public string InputModeLabel => IsTelexEnabled ? "Telex" : "English";

    /// <summary>Ô đang nhập (readonly cho VM).</summary>
    public TextBox? Target => _target;

    /// <summary>Hiện bàn phím chữ hay bàn phím số.</summary>
    public bool IsAlphaLayout => Layout == KeyboardLayout.Alpha;

    /// <summary>Hiện bàn phím số hay bàn phím chữ.</summary>
    public bool IsNumericLayout => Layout == KeyboardLayout.Numeric;

    /// <summary>True khi bàn phím đang ở chế độ chữ (dùng cho hiển thị phụ).</summary>
    public bool IsShiftActive => IsShiftOn;

    /// <summary>
    /// Cửa sổ đang sở hữu bàn phím (null = chưa mở).
    /// Dùng để quyết định cửa sổ nào được hiển thị bàn phím.
    /// </summary>
    public TopLevel? Owner => _owner;

    /// <summary>
    /// Nội dung hiển thị trên ô nhập mirror.
    ///
    /// Với ô mật khẩu chưa bật "con mắt" -> trả về chuỗi dấu mask, để không
    /// lộ mật khẩu khi đang gõ.
    /// </summary>
    public string MirrorDisplayText =>
        IsTargetPassword && !IsRevealed
            ? new string(DefaultMaskChar, MirrorText.Length)
            : MirrorText;

    /// <summary>True khi ô mirror có nội dung (dùng để ẩn placeholder).</summary>
    public bool HasMirrorText => !string.IsNullOrEmpty(MirrorText);

    /// <summary>
    /// True khi nên hiện nút "con mắt" (ô gốc là ô mật khẩu).
    /// </summary>
    public bool CanReveal => IsTargetPassword;

    /// <summary>
    /// True khi ô mirror hiển thị bản rõ (ô thường, hoặc mật khẩu đã bật
    /// nút "con mắt").
    /// </summary>
    public bool IsMirrorPlainVisible => !IsTargetPassword || IsRevealed;

    /// <summary>
    /// True khi ô mirror hiển thị bản mask (ô mật khẩu, chưa bật "con mắt").
    /// </summary>
    public bool IsMirrorMaskVisible => IsTargetPassword && !IsRevealed;

    /// <summary>
    /// True khi hàng phím tiếng Việt cần hiển thị.
    ///
    /// Hàng này chỉ có ý nghĩa với bàn phím chữ (Alpha) — bàn phím số không
    /// dùng tới các phím này.
    /// </summary>
    public bool IsVietnameseRowVisible => IsAlphaLayout && IsVietnameseKeysVisible;

    /// <summary>
    /// Mở bàn phím cho một ô nhập.
    /// </summary>
    /// <param name="target">Ô TextBox đang nhận focus.</param>
    /// <param name="layout">Kiểu bàn phím cần hiển thị.</param>
    /// <param name="hint">Nhãn gợi ý (ví dụ "Tên đăng nhập").</param>
    /// <param name="owner">Cửa sổ chứa ô nhập (dùng để quyết định cửa sổ nào
    /// hiển thị bàn phím).</param>
    public void Open(
        TextBox target,
        KeyboardLayout layout,
        string? hint = null,
        TopLevel? owner = null,
        bool numericOnly = false)
    {
        ArgumentNullException.ThrowIfNull(target);

        // Đóng ô cũ trước (để gỡ handler TextChanged của ô cũ).
        if (!ReferenceEquals(_target, target))
        {
            DetachTargetHandler();
        }

        AttachMirrorBox(null);
        _target = target;
        _owner = owner;
        OnPropertyChanged(nameof(Owner));
        IsNumericOnly = numericOnly;
        Layout = numericOnly ? KeyboardLayout.Numeric : layout;
        _telexLiteralWord = false;
        IsShiftOn = false;
        TargetHint = hint ?? string.Empty;

        // Đọc trạng thái mask của ô gốc.
        // PasswordChar mặc định là '\0' (không mask) -> khác '\0' nghĩa là ô mật khẩu.
        IsTargetPassword = target.PasswordChar != '\0';

        // Nếu ô gốc đang bật RevealPassword (người dùng bấm con mắt ở ô gốc)
        // -> ô mirror cũng hiện rõ cho nhất quán.
        IsRevealed = target.RevealPassword;

        // Đồng bộ nội dung hiện tại của ô gốc sang ô mirror.
        _syncing = true;
        try
        {
            MirrorText = target.Text ?? string.Empty;
        }
        finally
        {
            _syncing = false;
        }

        // Con trỏ: đặt ở cuối nội dung (giống khi bấm vào ô nhập).
        _mirrorCaret = MirrorText.Length;
        _mirrorSelectionStart = -1;
        _mirrorSelectionEnd = -1;

        AttachTargetHandler();
        IsVisible = true;
    }

    /// <summary>Đóng bàn phím (bỏ focus ô đang nhập).</summary>
    public void Close()
    {
        DetachTargetHandler();
        AttachMirrorBox(null);
        _telexLiteralWord = false;

        _target = null;
        _owner = null;
        OnPropertyChanged(nameof(Owner));
        IsVisible = false;
        IsShiftOn = false;
        IsTargetPassword = false;
        IsRevealed = false;
        TargetHint = string.Empty;

        _syncing = true;
        try
        {
            MirrorText = string.Empty;
        }
        finally
        {
            _syncing = false;
        }
    }
    /// <summary>
    /// Đồng bộ ô mirror từ ô gốc.
    ///
    /// Gọi khi nội dung ô gốc thay đổi (người dùng gõ bằng bàn phím vật lý,
    /// hoặc app tự đặt lại giá trị). Không ghi ngược lại ô gốc trong lúc này.
    /// </summary>
    public void SyncMirrorFromTarget()
    {
        if (_target is null || _syncing)
        {
            return;
        }

        var text = _target.Text ?? string.Empty;

        _syncing = true;
        try
        {
            MirrorText = text;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// Gắn ô nhập mirror đang hoạt động (đọc con trỏ / vùng chọn từ đây).
    ///
    /// Gọi từ code-behind khi ô mirror nhận focus.
    /// </summary>
    /// <param name="box">Ô mirror.</param>
    public void AttachMirrorBox(TextBox? box)
    {
        if (ReferenceEquals(_mirrorBox, box))
        {
            SyncMirrorCaretFromBox();
            return;
        }

        if (_mirrorBox is not null)
        {
            _mirrorBox.PropertyChanged -= OnMirrorBoxPropertyChanged;
        }

        _mirrorBox = box;

        if (_mirrorBox is not null)
        {
            _mirrorBox.PropertyChanged += OnMirrorBoxPropertyChanged;
            SyncMirrorCaretFromBox();
        }
    }

    /// <summary>
    /// Ô mirror đổi vị trí con trỏ / vùng chọn -> cập nhật VM để phím bàn phím
    /// (chèn/xoá) biết chỗ nào cần thao tác.
    /// </summary>
    /// <param name="sender">Ô mirror.</param>
    /// <param name="e">Tham số sự kiện.</param>
    private void OnMirrorBoxPropertyChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.CaretIndexProperty
            || e.Property == TextBox.SelectionStartProperty
            || e.Property == TextBox.SelectionEndProperty)
        {
            // Cờ thoát chỉ thuộc vị trí đang gõ. Khi người dùng quay sang chỗ khác,
            // bắt đầu lại Telex; caret do ApplyToTarget đặt không kết thúc từ đó.
            if (!_syncing) _telexLiteralWord = false;
            SyncMirrorCaretFromBox();
        }
    }

    /// <summary>Đọc con trỏ / vùng chọn hiện tại của ô mirror.</summary>
    private void SyncMirrorCaretFromBox()
    {
        if (_mirrorBox is null)
        {
            return;
        }

        _mirrorCaret = _mirrorBox.CaretIndex;
        _mirrorSelectionStart = _mirrorBox.SelectionStart;
        _mirrorSelectionEnd = _mirrorBox.SelectionEnd;
    }

    /// <summary>
    /// Nhận một ký tự từ bàn phím và chèn vào ô đang nhập.
    /// </summary>
    /// <param name="text">Ký tự cần nhập (có thể nhiều ký tự).</param>
    public void Input(string text)
    {
        if (_target is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        // Shift đang bật -> viết hoa ký tự Latin (không đổi ký tự có dấu
        // tiếng Việt vì chúng đã là dạng hoa/thường riêng biệt).
        if (IsShiftOn)
        {
            text = ToUpper(text);
        }

        var current = MirrorText ?? string.Empty;

        // Lấy con trỏ / vùng chọn mới nhất từ ô mirror (nếu có).
        SyncMirrorCaretFromBox();

        var caret = Math.Clamp(_mirrorCaret, 0, current.Length);

        var start = caret;
        var end = caret;

        // Vùng chọn có thể kéo xuôi hoặc ngược; luôn thay đúng đoạn đã chọn.
        if (_mirrorSelectionStart >= 0 && _mirrorSelectionEnd >= 0
            && _mirrorSelectionEnd != _mirrorSelectionStart)
        {
            start = Math.Clamp(Math.Min(_mirrorSelectionStart, _mirrorSelectionEnd), 0, current.Length);
            end = Math.Clamp(Math.Max(_mirrorSelectionStart, _mirrorSelectionEnd), 0, current.Length);
        }

        var before = current[..start];
        var updatedPrefix = before + text;
        if (IsTelexActive && text.Length == 1 && start == end)
        {
            var wordStart = before.Length;
            while (wordStart > 0 && char.IsLetter(before[wordStart - 1]))
                wordStart--;

            if (!char.IsLetter(text[0]))
                _telexLiteralWord = false;
            else if (!_telexLiteralWord)
            {
                var word = before[wordStart..];
                updatedPrefix = before[..wordStart]
                    + TelexComposer.Append(word, text[0], out _telexLiteralWord);
            }
        }
        else
        {
            _telexLiteralWord = false;
        }
        var updated = updatedPrefix + current[end..];

        // Chặn vượt quá MaxLength (giống hành vi khi gõ bằng bàn phím thật).
        var maxLength = _target.MaxLength;
        if (maxLength > 0 && updated.Length > maxLength)
        {
            updated = updated[..maxLength];
        }

        var newCaret = Math.Min(updatedPrefix.Length, updated.Length);
        ApplyToTarget(updated, newCaret);

        // Tự tắt Shift sau 1 ký tự (giống bàn phím di động).
        if (IsShiftOn && text.Length == 1)
        {
            IsShiftOn = false;
        }
    }

    /// <summary>Viết hoa ký tự Latin, giữ nguyên ký tự đã có dấu tiếng Việt.</summary>
    private static string ToUpper(string text)
    {
        var buffer = text.ToCharArray();
        for (var i = 0; i < buffer.Length; i++)
        {
            var c = buffer[i];

            // Ký tự có dấu tiếng Việt (dạng hoa/thường riêng) -> giữ nguyên.
            if (c is >= 'à' and <= 'ỹ' or >= 'À' and <= 'Ỹ')
            {
                continue;
            }

            buffer[i] = char.ToUpperInvariant(c);
        }

        return new string(buffer);
    }

    /// <summary>Xoá 1 ký tự trước con trỏ (phím Backspace).</summary>
    public void Backspace()
    {
        if (_target is null)
        {
            return;
        }

        _telexLiteralWord = false;
        var current = MirrorText ?? string.Empty;
        if (current.Length == 0)
        {
            return;
        }

        // Lấy con trỏ / vùng chọn mới nhất từ ô mirror (nếu có).
        SyncMirrorCaretFromBox();

        var caret = Math.Clamp(_mirrorCaret, 0, current.Length);

        // Xoá vùng chọn bất kể hướng người dùng kéo chọn.
        if (_mirrorSelectionStart >= 0 && _mirrorSelectionEnd >= 0
            && _mirrorSelectionEnd != _mirrorSelectionStart)
        {
            var s = Math.Clamp(Math.Min(_mirrorSelectionStart, _mirrorSelectionEnd), 0, current.Length);
            var e = Math.Clamp(Math.Max(_mirrorSelectionStart, _mirrorSelectionEnd), 0, current.Length);
            ApplyToTarget(current[..s] + current[e..], s);
            return;
        }

        if (caret <= 0)
        {
            return;
        }

        ApplyToTarget(current[..(caret - 1)] + current[caret..], caret - 1);
    }

    /// <summary>Chèn khoảng trắng (phím Space).</summary>
    public void Space() => Input(" ");

    /// <summary>Xoá toàn bộ nội dung ô đang nhập.</summary>
    [RelayCommand]
    public void Clear()
    {
        if (_target is null)
        {
            return;
        }

        _telexLiteralWord = false;
        ApplyToTarget(string.Empty, 0);
    }

    /// <summary>Bật/tắt hàng phím tiếng Việt (ă â ê ô đ ơ ư + các dấu).</summary>
    [RelayCommand]
    public void ToggleVietnameseKeys() => IsVietnameseKeysVisible = !IsVietnameseKeysVisible;

    /// <summary>Chuyển Telex / English mà không đổi nội dung đã nhập.</summary>
    public void ToggleInputMode()
    {
        IsTelexEnabled = !IsTelexEnabled;
        _telexLiteralWord = false;
    }

    /// <summary>Bật/tắt Shift.</summary>
    public void ToggleShift() => IsShiftOn = !IsShiftOn;

    /// <summary>Chuyển qua lại giữa bàn phím chữ và bàn phím số.</summary>
    public void ToggleLayout()
    {
        if (IsNumericOnly) return;
        Layout = Layout == KeyboardLayout.Alpha ? KeyboardLayout.Numeric : KeyboardLayout.Alpha;
        _telexLiteralWord = false;
    }

    /// <summary>
    /// Bật/tắt hiện rõ mật khẩu (nút "con mắt" trên ô nhập mirror).
    /// </summary>
    [RelayCommand]
    public void ToggleReveal()
    {
        IsRevealed = !IsRevealed;

        // Đồng bộ với ô gốc (nếu ô gốc có hỗ trợ RevealPassword).
        if (_target is not null)
        {
            _target.RevealPassword = IsRevealed;
        }
    }

    /// <summary>
    /// Gửi giá trị hiện tại của ô đang nhập (phím Enter).
    ///
    /// Handler Enter của ô nhập được ưu tiên; nếu không có hành động khả dụng,
    /// bàn phím đóng để người dùng tiếp tục thao tác trên màn hình.
    /// </summary>
    public void Submit()
    {
        if (_target is null)
        {
            return;
        }

        // Ô gốc dùng binding nên cần đẩy giá trị hiện tại về nguồn trước
        // khi submit (gán Text đã tự cập nhật binding trong lúc gõ).
        var top = _owner ?? TopLevel.GetTopLevel(_target);

        // Ưu tiên handler Enter cục bộ (tìm kiếm, xác nhận tại ô nhập).
        // Focus ô gốc trước để binding LostFocus của ô mirror kịp hoàn tất.
        var target = _target;
        target.Focus();
        if (RaiseEnterKey(target)) return;

        // Chỉ chọn nút mặc định đang hiển thị và thật sự có thể chạy.
        var defaultButton = top?.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsDefault && b.IsEffectivelyVisible && b.IsEffectivelyEnabled
                && (b.Command is null || b.Command.CanExecute(b.CommandParameter)));
        if (defaultButton is not null)
        {
            if (defaultButton.Command is { } command)
                command.Execute(defaultButton.CommandParameter);
            else
                defaultButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }

        // Không có hành động Enter: hoàn thành nhập và nhường lại màn hình.
        Close();
    }

    /// <summary>Gửi Enter tới ô nhập; trả về true nếu handler đã xử lý.</summary>
    private static bool RaiseEnterKey(Control target)
    {
        var keyEvent = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.Enter,
            KeySymbol = "Enter",
            Source = target,
        };
        target.RaiseEvent(keyEvent);
        return keyEvent.Handled;
    }

    // ---------- Đồng bộ hai chiều ----------

    /// <summary>
    /// Ghi nội dung (và vị trí con trỏ) xuống ô gốc.
    ///
    /// Đây là ĐIỂM DUY NHẤT dùng để ghi vào ô gốc — cả phím bàn phím lẫn
    /// việc gõ trực tiếp vào ô mirror đều đi qua đây, nên không bao giờ lệch
    /// dữ liệu giữa 2 ô.
    /// </summary>
    /// <param name="text">Nội dung mới.</param>
    /// <param name="caret">Vị trí con trỏ sau khi cập nhật.</param>
    private void ApplyToTarget(string text, int caret)
    {
        if (_target is null)
        {
            return;
        }

        _syncing = true;
        try
        {
            // Ô gốc có binding -> gán Text đẩy ngược vào ViewModel gốc.
            _target.Text = text;

            var position = Math.Min(caret, text.Length);
            _target.CaretIndex = position;
            _target.SelectionStart = position;
            _target.SelectionEnd = position;

            // Cập nhật ô mirror để UI hiển thị đúng.
            MirrorText = text;

            _mirrorCaret = position;
            _mirrorSelectionStart = position;
            _mirrorSelectionEnd = position;

            // Đặt con trỏ của ô mirror về đúng chỗ.
            if (_mirrorBox is not null)
            {
                _mirrorBox.CaretIndex = position;
                _mirrorBox.SelectionStart = position;
                _mirrorBox.SelectionEnd = position;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// Người dùng gõ trực tiếp vào ô mirror -> ghi ngược vào ô gốc.
    ///
    /// Được gọi từ code-behind (event <c>TextChanged</c> của ô mirror) thay vì
    /// dùng binding TwoWay, vì binding TwoWay gây race condition: giá trị cũ
    /// từ VM có thể ghi đè lên ký tự vừa gõ (mất ký tự đầu tiên khi mở
    /// bàn phím).
    /// </summary>
    /// <param name="value">Nội dung mới người dùng nhập vào ô mirror.</param>
    public void SetMirrorTextFromUser(string? value)
    {
        _telexLiteralWord = false;
        var text = value ?? string.Empty;

        _syncing = true;
        try
        {
            // Cập nhật giá trị hiển thị (binding OneWay sẽ đẩy xuống ô).
            MirrorText = text;
        }
        finally
        {
            _syncing = false;
        }

        if (_target is null)
        {
            return;
        }

        // Chặn vượt quá MaxLength của ô gốc.
        var maxLength = _target.MaxLength;
        if (maxLength > 0 && text.Length > maxLength)
        {
            text = text[..maxLength];

            _syncing = true;
            try
            {
                MirrorText = text;
            }
            finally
            {
                _syncing = false;
            }
        }

        // Con trỏ: lấy từ ô mirror nếu có, nếu không thì giữ vị trí hiện tại.
        if (_mirrorBox is not null)
        {
            _mirrorCaret = _mirrorBox.CaretIndex;
            _mirrorSelectionStart = _mirrorBox.SelectionStart;
            _mirrorSelectionEnd = _mirrorBox.SelectionEnd;
        }

        var caret = Math.Clamp(_mirrorCaret, 0, text.Length);
        _mirrorCaret = caret;

        _syncing = true;
        try
        {
            // Ô gốc có binding -> gán Text đẩy ngược vào ViewModel gốc.
            _target.Text = text;

            var position = Math.Min(caret, text.Length);
            _target.CaretIndex = position;
            _target.SelectionStart = position;
            _target.SelectionEnd = position;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// Ô mirror bị người dùng gõ/sửa trực tiếp -> cập nhật hiển thị.
    ///
    /// Việc ghi ngược vào ô gốc do <see cref="SetMirrorTextFromUser"/> xử lý.
    /// </summary>
    partial void OnMirrorTextChanged(string value)
    {
        // Nội dung hiển thị cũng đổi theo (mask hay không).
        OnPropertyChanged(nameof(MirrorDisplayText));
        OnPropertyChanged(nameof(HasMirrorText));
    }

    /// <summary>Ô mirror đổi trạng thái mask -> cập nhật nút con mắt + bản hiển thị.</summary>
    partial void OnIsTargetPasswordChanged(bool value)
    {
        OnPropertyChanged(nameof(CanReveal));
        OnPropertyChanged(nameof(IsMirrorPlainVisible));
        OnPropertyChanged(nameof(IsMirrorMaskVisible));
        OnPropertyChanged(nameof(CanSwitchInputMode));
        OnPropertyChanged(nameof(IsTelexActive));
    }

    /// <summary>Bật/tắt hiện rõ -> cập nhật nội dung hiển thị + bản hiển thị.</summary>
    partial void OnIsRevealedChanged(bool value)
    {
        OnPropertyChanged(nameof(MirrorDisplayText));
        OnPropertyChanged(nameof(IsMirrorPlainVisible));
        OnPropertyChanged(nameof(IsMirrorMaskVisible));
    }

    partial void OnLayoutChanged(KeyboardLayout value)
    {
        OnPropertyChanged(nameof(IsAlphaLayout));
        OnPropertyChanged(nameof(IsNumericLayout));
        OnPropertyChanged(nameof(CanSwitchInputMode));
        OnPropertyChanged(nameof(IsTelexActive));
        OnPropertyChanged(nameof(IsVietnameseRowVisible));
    }

    partial void OnIsNumericOnlyChanged(bool value) => OnPropertyChanged(nameof(CanSwitchLayout));

    partial void OnIsTelexEnabledChanged(bool value)
    {
        _telexLiteralWord = false;
        OnPropertyChanged(nameof(IsTelexActive));
        OnPropertyChanged(nameof(InputModeLabel));
    }

    /// <summary>Bật/tắt hàng phím tiếng Việt -> cập nhật trạng thái hiển thị hàng.</summary>
    partial void OnIsVietnameseKeysVisibleChanged(bool value) =>
        OnPropertyChanged(nameof(IsVietnameseRowVisible));

    partial void OnIsShiftOnChanged(bool value) => OnPropertyChanged(nameof(IsShiftActive));

    // ---------- Handler của ô gốc ----------

    /// <summary>Gắn handler theo dõi thay đổi nội dung của ô gốc.</summary>
    private void AttachTargetHandler()
    {
        if (_target is null)
        {
            return;
        }

        _target.TextChanged -= OnTargetTextChanged;
        _target.TextChanged += OnTargetTextChanged;
    }

    /// <summary>Gỡ handler theo dõi thay đổi nội dung của ô gốc.</summary>
    private void DetachTargetHandler()
    {
        if (_target is null)
        {
            return;
        }

        _target.TextChanged -= OnTargetTextChanged;
    }

    /// <summary>
    /// Ô gốc đổi nội dung (do app tự đặt, hoặc do bàn phím vật lý gõ vào).
    /// Đồng bộ sang ô mirror.
    /// </summary>
    private void OnTargetTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        SyncMirrorFromTarget();
    }
}

/// <summary>Biến đổi một từ đang gõ; không đụng các từ trước con trỏ hoặc dữ liệu dán.</summary>
internal static class TelexComposer
{
    // Thứ tự dấu: ngang, huyền, sắc, hỏi, ngã, nặng.
    private static readonly string[] Vowels =
    [
        "aàáảãạ", "ăằắẳẵặ", "âầấẩẫậ", "eèéẻẽẹ", "êềếểễệ", "iìíỉĩị",
        "oòóỏõọ", "ôồốổỗộ", "ơờớởỡợ", "uùúủũụ", "ưừứửữự", "yỳýỷỹỵ",
    ];

    public static string Append(string word, char key, out bool literalWord)
    {
        literalWord = false;
        var lower = char.ToLowerInvariant(key);
        var letters = word.ToCharArray();
        if (letters.Length == 0) return key.ToString();

        if (lower == 'd' && char.ToLowerInvariant(letters[^1]) is 'd' or 'đ')
        {
            var undo = char.ToLowerInvariant(letters[^1]) == 'đ';
            letters[^1] = MatchCase(letters[^1], undo ? 'd' : 'đ');
            literalWord = undo;
            return new string(letters) + (undo ? key.ToString() : "");
        }

        var tone = lower switch { 'f' => 1, 's' => 2, 'r' => 3, 'x' => 4, 'j' => 5, _ => -1 };
        var indices = VowelIndices(letters);
        if (indices.Count == 0) return word + key;

        if (tone >= 0)
        {
            var oldTone = ExistingTone(letters);
            RemoveTones(letters);
            if (oldTone == tone)
            {
                literalWord = true;
                return new string(letters) + key;
            }
            var target = TonePosition(letters, indices);
            letters[target] = WithTone(letters[target], tone);
            return new string(letters);
        }

        if (lower == 'z')
        {
            var changed = false;
            for (var i = 0; i < letters.Length; i++)
            {
                var plain = PlainLetter(letters[i]);
                changed |= plain != letters[i];
                letters[i] = plain;
            }
            if (changed) return new string(letters);
        }

        if (lower is 'a' or 'e' or 'o' or 'w')
        {
            var last = indices[^1];
            var root = Root(letters[last]);
            var next = lower switch
            {
                'a' when root == 'a' => 'â', 'a' when root == 'â' => 'a',
                'e' when root == 'e' => 'ê', 'e' when root == 'ê' => 'e',
                'o' when root == 'o' => 'ô', 'o' when root == 'ô' => 'o',
                'w' when root == 'a' => 'ă', 'w' when root == 'ă' => 'a',
                'w' when root == 'o' => 'ơ', 'w' when root == 'ơ' => 'o',
                'w' when root == 'u' => 'ư', 'w' when root == 'ư' => 'u',
                _ => '\0',
            };
            if (next != '\0')
            {
                var oldTone = ExistingTone(letters);
                var undo = next is 'a' or 'e' or 'o' or 'u';
                RemoveTones(letters);
                letters[last] = MatchCase(letters[last], next);
                // uow/uwow -> ươ; chữ u trong qu không thuộc cụm nguyên âm.
                if (lower == 'w' && last > 0 && Root(letters[last - 1]) is 'u' or 'ư'
                    && (last < 2 || char.ToLowerInvariant(letters[last - 2]) != 'q'))
                    letters[last - 1] = MatchCase(letters[last - 1], undo ? 'u' : 'ư');
                if (oldTone > 0)
                {
                    var target = TonePosition(letters, VowelIndices(letters));
                    letters[target] = WithTone(letters[target], oldTone);
                }
                literalWord = undo;
                return new string(letters) + (undo ? key.ToString() : "");
            }
        }

        // Khi gõ tiếp nguyên âm/phụ âm, đặt lại vị trí dấu của cụm đã có.
        var result = (word + key).ToCharArray();
        var priorTone = ExistingTone(result);
        if (priorTone > 0)
        {
            RemoveTones(result);
            var target = TonePosition(result, VowelIndices(result));
            result[target] = WithTone(result[target], priorTone);
        }
        return new string(result);
    }

    private static List<int> VowelIndices(char[] letters)
    {
        var indices = new List<int>();
        for (var i = 0; i < letters.Length; i++)
            if (VowelGroup(letters[i]) >= 0) indices.Add(i);
        if (indices.Count > 1 && indices[0] == 1
            && ((char.ToLowerInvariant(letters[0]) == 'q' && Root(letters[1]) == 'u')
                || (char.ToLowerInvariant(letters[0]) == 'g' && Root(letters[1]) == 'i')))
            indices.RemoveAt(0);
        return indices;
    }

    private static int TonePosition(char[] letters, List<int> indices)
    {
        // ê/ơ nhận dấu ưu tiên; trong ươ, dấu nằm ở ơ.
        for (var i = indices.Count - 1; i >= 0; i--)
            if (Root(letters[indices[i]]) is 'ê' or 'ơ') return indices[i];
        if (indices.Count == 1) return indices[0];
        if (indices.Count >= 3) return indices[^2];
        // Hai nguyên âm: âm tiết đóng đặt ở nguyên âm cuối, âm tiết mở ở đầu.
        return indices[^1] < letters.Length - 1 ? indices[^1] : indices[0];
    }

    private static int VowelGroup(char value)
    {
        var lower = char.ToLowerInvariant(value);
        for (var i = 0; i < Vowels.Length; i++)
            if (Vowels[i].Contains(lower)) return i;
        return -1;
    }

    private static char Root(char value)
    {
        var group = VowelGroup(value);
        return group >= 0 ? Vowels[group][0] : char.ToLowerInvariant(value);
    }

    private static int ExistingTone(char[] letters)
    {
        foreach (var letter in letters)
        {
            var group = VowelGroup(letter);
            if (group >= 0)
            {
                var tone = Vowels[group].IndexOf(char.ToLowerInvariant(letter));
                if (tone > 0) return tone;
            }
        }
        return 0;
    }

    private static void RemoveTones(char[] letters)
    {
        for (var i = 0; i < letters.Length; i++)
            letters[i] = MatchCase(letters[i], Root(letters[i]));
    }

    private static char WithTone(char value, int tone) =>
        MatchCase(value, Vowels[VowelGroup(value)][tone]);

    private static char PlainLetter(char value) => MatchCase(value, Root(value) switch
    {
        'ă' or 'â' => 'a', 'ê' => 'e', 'ô' or 'ơ' => 'o', 'ư' => 'u', 'đ' => 'd',
        var root => root,
    });

    private static char MatchCase(char original, char value) =>
        char.IsUpper(original) ? char.ToUpperInvariant(value) : value;
}
