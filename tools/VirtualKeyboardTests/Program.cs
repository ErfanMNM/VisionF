using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TanTienQR.Controls;
using TanTienQR.Services;
using TanTienQR.ViewModels;

// Kiểm thử hành vi bàn phím thật qua VM và control Avalonia, không mở thiết bị/dữ liệu sản xuất.
AppBuilder.Configure<TanTienQR.App>()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .UseSkia().WithInterFont().SetupWithoutStarting();

var passed = 0;
var failed = 0;
void Check(bool ok, string name)
{
    Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] {name}");
    if (ok) passed++; else failed++;
}

var vm = new VirtualKeyboardViewModel();
var plain = new TextBox { PlaceholderText = "Tên tham số" };
var numeric = new NumericUpDown { Value = 12, Minimum = -100, Maximum = 100 };
var pin = new TextBox { PlaceholderText = "Mã số" };
TextInputOptions.SetContentType(pin, TextInputContentType.Digits);
var keyboard = new VirtualKeyboard { DataContext = vm };
var form = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
form.Children.Add(plain);
form.Children.Add(numeric);
form.Children.Add(pin);
var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
layout.Children.Add(form);
Grid.SetRow(keyboard, 1);
layout.Children.Add(keyboard);
var window = new Window { Width = 1280, Height = 800, Content = layout };
var service = new KeyboardService(vm);
service.Attach(window);
window.Show();
void Pump()
{
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
}
Pump();

void Type(string text)
{
    foreach (var ch in text) vm.Input(ch.ToString());
}
void TelexCase(string raw, string expected)
{
    plain.Text = "";
    vm.IsTelexEnabled = true;
    vm.Open(plain, KeyboardLayout.Alpha, owner: window);
    Type(raw);
    Check(plain.Text == expected, $"Telex {raw} -> {expected}; nhận {plain.Text}");
}
TelexCase("tieengs Vieetj", "tiếng Việt");
TelexCase("ddawng nhaapj", "đăng nhập");
TelexCase("dduwowngf", "đường");
TelexCase("quyeefn", "quyền");
TelexCase("hoaf", "hòa");
TelexCase("hoangf", "hoàng");
TelexCase("gias", "giá");
TelexCase("gif", "gì");
TelexCase("aaa", "aa");
TelexCase("ass", "as");
TelexCase("asz", "a");
TelexCase("aaz", "a");
TelexCase("awz", "a");
TelexCase("oww", "ow");
TelexCase("thuwr", "thử");
plain.Text = "";
vm.Open(plain, KeyboardLayout.Alpha, owner: window);
Pump();
var composingMirror = keyboard.FindControl<TextBox>("MirrorPlainBox")!;
composingMirror.Focus();
Pump();
Type("a asss");
Check(plain.Text == "a ass", "Caret cập nhật nội bộ giữ trạng thái thoát Telex trong cùng từ");
composingMirror.CaretIndex = 1;
composingMirror.SelectionStart = 1;
composingMirror.SelectionEnd = 1;
vm.Input("s");
Check(plain.Text == "á ass", "Đổi caret sang từ trước bắt đầu lại Telex, không mang cờ thoát cũ");
// Đổi vùng chọn rồi bỏ chọn vẫn phải bắt đầu lại composition tại vị trí mới.
vm.Clear();
Type("a ass");
composingMirror.SelectionStart = 0;
composingMirror.SelectionEnd = 1;
composingMirror.CaretIndex = 1;
composingMirror.SelectionStart = 1;
composingMirror.SelectionEnd = 1;
vm.Input("s");
Check(plain.Text == "á as", "Đổi selection loại cờ thoát Telex cũ");
vm.AttachMirrorBox(null);
vm.ToggleInputMode();
vm.Clear();
Type("test password");
Check(plain.Text == "test password" && vm.InputModeLabel == "English", "English nhập nguyên bản");
vm.ToggleInputMode();
Check(plain.Text == "test password" && vm.InputModeLabel == "Telex", "Đổi chế độ không thay nội dung cũ");

var password = new TextBox { PasswordChar = '•' };
vm.Open(password, KeyboardLayout.Alpha);
Type("password");
Check(password.Text == "password" && !vm.IsTelexActive && !vm.CanSwitchInputMode,
    "Mật khẩu không bị bộ gõ Telex biến đổi");
plain.Text = "";
plain.MaxLength = 2;
vm.Open(plain, KeyboardLayout.Alpha);
Type("aab");
Check(plain.Text == "âb", "MaxLength tính trên chữ đã biến đổi");
plain.MaxLength = 0;
plain.Text = "cũ abc";
vm.Open(plain, KeyboardLayout.Alpha);
var selectionMirror = new TextBox { Text = plain.Text };
selectionMirror.CaretIndex = 0;
selectionMirror.SelectionStart = 2;
selectionMirror.SelectionEnd = 0;
vm.AttachMirrorBox(selectionMirror);
vm.Input("m");
Check(plain.Text == "m abc", "Gõ thay đúng vùng chọn ngược, không sửa phần còn lại");
selectionMirror.SelectionStart = 1;
selectionMirror.SelectionEnd = 0;
vm.Backspace();
Check(plain.Text == " abc", "Backspace xóa vùng chọn ngược");
vm.AttachMirrorBox(null);

// Bố cục số và khóa nút đổi sang chữ phải theo kiểu trường, không theo giá trị hiện tại.
Pump();
var numberBox = numeric.GetVisualDescendants().OfType<TextBox>().First();
numberBox.Focus();
Pump();
Check(vm.Layout == KeyboardLayout.Numeric && vm.IsNumericOnly && !vm.CanSwitchLayout,
    "TextBox trong NumericUpDown mở và khóa bàn phím số");
vm.ToggleLayout();
Check(vm.IsNumericLayout, "Trường chỉ nhập số không đổi được sang chữ");
pin.Focus();
Pump();
Check(vm.IsNumericLayout && vm.IsNumericOnly, "ContentType Digits mở bàn phím số");
plain.Focus();
Pump();
Check(vm.IsAlphaLayout && vm.CanSwitchLayout, "Trường văn bản trở lại bố cục chữ");
vm.ToggleLayout();
Pump();
Check(vm.IsNumericLayout, "Nút chuyển bố cục cập nhật cả bảng số");
vm.ToggleLayout();

// NumericUpDown xử lý Enter native để commit giá trị, không được gửi lần hai hoặc làm hỏng giá trị.
numberBox.Focus();
Pump();
numberBox.Text = "37";
vm.SyncMirrorFromTarget();
var nativeEnterCount = 0;
numberBox.AddHandler(InputElement.KeyDownEvent, (_, e) =>
{
    if (e.Key == Key.Enter) nativeEnterCount++;
}, Avalonia.Interactivity.RoutingStrategies.Bubble | Avalonia.Interactivity.RoutingStrategies.Direct, handledEventsToo: true);
vm.Submit();
Pump();
Check(numeric.Value == 37 && numberBox.Text == "37" && nativeEnterCount == 1,
    "Submit tại NumericUpDown giữ Enter native, commit số đúng và không gửi lặp");

// Enter không có handler hoặc command phải đóng; có handler thì giữ hành vi form.
service.Detach(window);
plain.Text = "123";
vm.Open(plain, KeyboardLayout.Alpha, owner: window);
vm.Submit();
Check(!vm.IsVisible && plain.Text == "123", "Enter không có lệnh đóng và giữ dữ liệu đã nhập");
var enterCount = 0;
void OnEnter(object? sender, KeyEventArgs args)
{
    if (args.Key != Key.Enter) return;
    enterCount++;
    args.Handled = true;
}
plain.KeyDown += OnEnter;
vm.Open(plain, KeyboardLayout.Alpha, owner: window);
vm.Submit();
Check(enterCount == 1 && vm.IsVisible, "Handler Enter tại ô nhập được thực thi một lần");
plain.KeyDown -= OnEnter;
var commandCount = 0;
var submit = new Button { IsDefault = true, Content = "Lưu", Command = new TestCommand(() => commandCount++) };
form.Children.Add(submit);
Pump();
vm.Open(plain, KeyboardLayout.Alpha, owner: window);
vm.Submit();
Check(commandCount == 1, "Enter chạy command mặc định đúng một lần");
submit.IsVisible = false;
Pump();
vm.Open(plain, KeyboardLayout.Alpha, owner: window);
vm.Submit();
Check(commandCount == 1 && !vm.IsVisible, "Nút mặc định ẩn không bị kích hoạt");
submit.IsVisible = true;
submit.Command = new TestCommand(() => commandCount++, false);
Pump();
vm.Open(plain, KeyboardLayout.Alpha, owner: window);
vm.Submit();
Check(commandCount == 1 && !vm.IsVisible, "Command không khả dụng đóng keyboard, không thực thi");
form.Children.Remove(submit);

// Vùng chạm Enter và ảnh off-screen của hai bố cục tại hai độ rộng.
var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/virtual-keyboard"));
Directory.CreateDirectory(artifacts);
foreach (var width in new[] { 1280, 1024 })
{
    window.Width = width;
    vm.Open(plain, KeyboardLayout.Alpha, owner: window);
    Pump();
    var enter = keyboard.FindControl<Button>("AlphaEnterButton")!;
    var letter = keyboard.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Tag, "a") && b.IsEffectivelyVisible);
    Check(enter.Bounds.Width >= letter.Bounds.Width * 1.5 && enter.Bounds.Height >= 52,
        $"Enter chữ rộng và dễ chạm tại {width}px");
    using (var bitmap = window.CaptureRenderedFrame())
        bitmap?.Save(Path.Combine(artifacts, $"alpha-{width}.png"), new PngBitmapEncoderOptions());
    vm.Open(pin, KeyboardLayout.Numeric, owner: window, numericOnly: true);
    Pump();
    enter = keyboard.FindControl<Button>("NumericEnterButton")!;
    Check(enter.Bounds.Width >= 150 && enter.Bounds.Height >= 180,
        $"Enter số có vùng chạm lớn tại {width}px");
    Check(keyboard.Bounds.Bottom <= window.Bounds.Height + 1, $"Bàn phím nằm trong cửa sổ {width}px");
    using (var bitmap = window.CaptureRenderedFrame())
        bitmap?.Save(Path.Combine(artifacts, $"numeric-{width}.png"), new PngBitmapEncoderOptions());
}
vm.Close();
window.Close();
Pump();
Console.WriteLine($"KẾT QUẢ: {passed} đạt / {failed} lỗi. Ảnh: {artifacts}");
return failed == 0 ? 0 : 1;

sealed class TestCommand(Action execute, bool enabled = true) : ICommand
{
    public bool CanExecute(object? parameter) => enabled;
    public void Execute(object? parameter) => execute();
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}
