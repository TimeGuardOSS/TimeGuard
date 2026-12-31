using System.Windows.Controls;

namespace TimeGuard.App.Sections;

/// <summary>Раздел «Приложения»: поиск, сортировка, статусы и системные правила.</summary>
public partial class ApplicationsView : UserControl
{
    public ApplicationsView()
    {
        InitializeComponent();
    }

    // После добавления правила или смены статуса выбранная строка может оказаться
    // за пределами видимой области списка — прокручиваем её к пользователю.
    private void OnApplicationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox listBox && listBox.SelectedItem is not null)
        {
            listBox.ScrollIntoView(listBox.SelectedItem);
        }
    }
}
