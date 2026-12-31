using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FluentTaskScheduler.Controls;

/// <summary>
/// Has a box for numbers take over what was typed as soon as Enter goes down:
/// <c>controls:TypedNumber.CountsOnEnter="True"</c>. By itself the box does so when the key comes up
/// again or the focus leaves it. A dialog presses its default button before that, and would save
/// the number the box had until then.
/// </summary>
public static class TypedNumber
{
    public static readonly DependencyProperty CountsOnEnterProperty = DependencyProperty.RegisterAttached(
        "CountsOnEnter", typeof(bool), typeof(TypedNumber), new PropertyMetadata(false, CountsOnEnterChanged));

    public static bool GetCountsOnEnter(NumberBox box) => (bool)box.GetValue(CountsOnEnterProperty);

    public static void SetCountsOnEnter(NumberBox box, bool value) => box.SetValue(CountsOnEnterProperty, value);

    private static void CountsOnEnterChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var box = (NumberBox)sender;
        if ((bool)e.NewValue) box.KeyDown += TakeOver;
        else box.KeyDown -= TakeOver;
    }

    // The key goes down in the text box inside, and comes by here on its way up to the dialog. The
    // box reads its text the moment that is set, and the new value is where it is bound to at once.
    private static void TakeOver(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && e.OriginalSource is TextBox typed) ((NumberBox)sender).Text = typed.Text;
    }
}
