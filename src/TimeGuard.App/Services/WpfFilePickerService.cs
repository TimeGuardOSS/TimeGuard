using System;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>Выбор исполняемого файла через стандартный диалог Windows.</summary>
public sealed class WpfFilePickerService : IFilePickerService
{
    public string? PickExecutableFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выбор приложения",
            Filter = "Исполняемые файлы (*.exe)|*.exe|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        var owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsVisible && window.IsActive);
        var result = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return result == true ? dialog.FileName : null;
    }
}
