namespace NetLens.UI;

using System.ComponentModel;
using System.Runtime.CompilerServices;

/// <summary>手写 MVVM 通知基类（ADR-0001：不引 CommunityToolkit.Mvvm 源生成器）：属性变化经 <see cref="INotifyPropertyChanged"/> 通知视图。</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>赋值并在值变化时触发 <see cref="PropertyChanged"/>；返回是否实际发生变化。</summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>触发属性变化通知（派生属性刷新用）。</summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
