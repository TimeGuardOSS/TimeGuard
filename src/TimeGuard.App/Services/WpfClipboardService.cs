using System;
using System.Windows;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>
/// Копирует текст в системный буфер обмена Windows через WPF Clipboard.
/// Вызывается из UI-потока; ошибки буфера обрабатывает ViewModel.
/// Требует проверки на Windows VM.
/// </summary>
public sealed class WpfClipboardService : IClipboardService
{
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Clipboard.SetText(text);
    }
}
