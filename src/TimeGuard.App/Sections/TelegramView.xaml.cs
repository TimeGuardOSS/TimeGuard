using System.Windows.Controls;

namespace TimeGuard.App.Sections;

/// <summary>
/// Раздел «Telegram»: токен и статус бота, состояние long polling с тестовым
/// сообщением, привязка родительского чата, уведомления, команды и права одобрения.
/// </summary>
public partial class TelegramView : UserControl
{
    public TelegramView()
    {
        InitializeComponent();
    }
}
