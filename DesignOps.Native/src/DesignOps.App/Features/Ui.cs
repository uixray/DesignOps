using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesignOps.App.Features;

internal static class Ui
{
    public static TextBlock Text(string text, double size = 14, bool bold = false) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7)
    };
    public static TextBox Edit(string value = "", bool multiline = false, bool readOnly = false) => new()
    {
        Text = value, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
        VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
        IsReadOnly = readOnly, MinHeight = multiline ? 100 : 36, FontSize = multiline ? 15 : 14
    };
    public static Button Action(string title, Action action, bool primary = false)
    {
        var button = new Button { Content = title, Margin = new Thickness(0, 0, 8, 7) };
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        button.Click += (_, _) => action();
        return button;
    }
    public static StackPanel Stack(params UIElement[] elements)
    {
        var stack = new StackPanel();
        foreach (var element in elements) stack.Children.Add(element);
        return stack;
    }
    public static WrapPanel Row(params UIElement[] elements)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
        foreach (var element in elements) panel.Children.Add(element);
        return panel;
    }
    public static StackPanel Field(string label, UIElement element)
    {
        var stack = Stack(Text(label, 12, true), element);
        stack.Margin = new Thickness(0, 0, 0, 12);
        if (element is FrameworkElement frameworkElement) System.Windows.Automation.AutomationProperties.SetName(frameworkElement, label);
        return stack;
    }
    public static ComboBox Select<T>(IEnumerable<T> values, T? selected = default, string? displayMember = null)
    {
        var result = new ComboBox { ItemsSource = values, DisplayMemberPath = displayMember ?? "" };
        if (selected is not null) result.SelectedItem = selected;
        if (result.SelectedIndex < 0 && result.Items.Count > 0) result.SelectedIndex = 0;
        return result;
    }
    public static Grid Layout(UIElement? top, UIElement middle, UIElement? bottom = null)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (top is not null) { Grid.SetRow(top, 0); grid.Children.Add(top); }
        Grid.SetRow(middle, 1); grid.Children.Add(middle);
        if (bottom is not null) { Grid.SetRow(bottom, 2); grid.Children.Add(bottom); }
        return grid;
    }
    public static Grid Split(UIElement left, UIElement right, double leftWidth = 270)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = leftWidth > 0 ? new GridLength(leftWidth) : new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(left); Grid.SetColumn(right, 2); grid.Children.Add(right);
        return grid;
    }
    public static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 5, 0)
    };
    public static ListBox List(IEnumerable<object> items, string? displayMember = null) => new()
    {
        ItemsSource = items, DisplayMemberPath = displayMember ?? "", MinWidth = 100
    };
}
