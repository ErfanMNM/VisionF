using System;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using TanTienQR.Services.Config;

namespace TanTienQR.ViewModels;

/// <summary>
/// Kiểu "vỏ" cho trường cấu hình dạng TextBox.
///
/// Avalonia 12 đã bỏ <c>DataTemplateSelector</c>, nên để chọn đúng template
/// theo loại control, mỗi loại dùng một kiểu riêng. XAML khai báo
/// <c>DataTemplate DataType="vm:TextField"</c> và Avalonia tự chọn theo
/// kiểu thực tế của đối tượng.
///
/// Các lớp này kế thừa <see cref="ConfigFieldViewModel"/> nên binding 2 chiều
/// vẫn hoạt động bình thường.
/// </summary>
public sealed class TextField : ConfigFieldViewModel
{
    public TextField(ConfigFieldSchema schema, object? value)
        : base(schema, value)
    {
    }
}

/// <summary>Trường số dùng ô nhập native và hai nút giảm/tăng cảm ứng.</summary>
public sealed class NumberField : ConfigFieldViewModel
{
    public NumberField(ConfigFieldSchema schema, object? value)
        : base(schema, value)
    {
        IncreaseCommand = new RelayCommand(() => Step(1), () => CanIncrease);
        DecreaseCommand = new RelayCommand(() => Step(-1), () => CanDecrease);
        PropertyChanged += OnFieldPropertyChanged;
    }

    public IRelayCommand IncreaseCommand { get; }
    public IRelayCommand DecreaseCommand { get; }

    public bool CanIncrease => CurrentNumber < UpperBound && Increment > 0;
    public bool CanDecrease => CurrentNumber > LowerBound && Increment > 0;

    private decimal CurrentNumber => decimal.TryParse(TextValue, NumberStyles.Float,
        CultureInfo.InvariantCulture, out var number) ? number : 0;
    private decimal LowerBound => ToDecimal(Minimum);
    private decimal UpperBound => ToDecimal(Maximum);

    private static decimal ToDecimal(double value) => value switch
    {
        >= (double)decimal.MaxValue => decimal.MaxValue,
        <= (double)decimal.MinValue => decimal.MinValue,
        _ => (decimal)value,
    };

    private void Step(int direction)
    {
        var current = Math.Clamp(CurrentNumber, LowerBound, UpperBound);
        var step = ToDecimal(Increment);
        if (step <= 0)
        {
            return;
        }

        decimal next;
        try
        {
            next = Math.Clamp(checked(current + direction * step), LowerBound, UpperBound);
        }
        catch (OverflowException)
        {
            next = direction > 0 ? UpperBound : LowerBound;
        }

        Value = ParseText(next.ToString(CultureInfo.InvariantCulture));
    }

    private void OnFieldPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Value))
        {
            return;
        }

        OnPropertyChanged(nameof(CanIncrease));
        OnPropertyChanged(nameof(CanDecrease));
        IncreaseCommand.NotifyCanExecuteChanged();
        DecreaseCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>Kiểu "vỏ" cho trường cấu hình dạng hộp tick (CheckBox).</summary>
public sealed class BoolField : ConfigFieldViewModel
{
    public BoolField(ConfigFieldSchema schema, object? value)
        : base(schema, value)
    {
    }
}

/// <summary>Kiểu "vỏ" cho trường cấu hình dạng danh sách chọn (ComboBox).</summary>
public sealed class ComboField : ConfigFieldViewModel
{
    public ComboField(ConfigFieldSchema schema, object? value)
        : base(schema, value)
    {
    }
}

/// <summary>Kiểu "vỏ" cho trường cấu hình dạng ô nhập mật khẩu.</summary>
public sealed class PasswordField : ConfigFieldViewModel
{
    public PasswordField(ConfigFieldSchema schema, object? value)
        : base(schema, value)
    {
    }
}
