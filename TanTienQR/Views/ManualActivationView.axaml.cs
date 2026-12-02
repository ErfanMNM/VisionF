using Avalonia.Controls;
using Avalonia.Input;

namespace TanTienQR.Views;

public partial class ManualActivationView : UserControl
{
    public ManualActivationView() => InitializeComponent();

    // Chỉ nút Thêm mới ghi nhận mã nhập tay. Enter kết thúc nhập liệu;
    // tay quét vẫn xử lý qua sự kiện nhận đủ khung của service.
    private void OnCodeInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        Controls.VirtualKeyboardHost.ViewModel?.Close();
        e.Handled = true;
    }
}
