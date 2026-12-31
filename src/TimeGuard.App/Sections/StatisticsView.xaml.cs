using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TimeGuard.App.Sections;

/// <summary>Раздел «Статистика»: дни, карточки расхода и приложения выбранного дня.</summary>
public partial class StatisticsView : UserControl
{
    public StatisticsView()
    {
        InitializeComponent();
    }

    // Внутренний ScrollViewer списка перехватывает колесо мыши, хотя прокрутка
    // отключена. Пробрасываем событие родителю, чтобы прокручивалась страница.
    private void OnDaysPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ListBox listBox)
        {
            return;
        }

        e.Handled = true;

        var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
            Source = listBox
        };

        if (VisualTreeHelper.GetParent(listBox) is UIElement parent)
        {
            parent.RaiseEvent(forwarded);
        }
    }
}
