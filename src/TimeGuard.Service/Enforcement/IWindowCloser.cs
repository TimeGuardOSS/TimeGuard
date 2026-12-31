namespace TimeGuard.Service.Enforcement;

/// <summary>Отправляет мягкое закрытие окнам процесса, не дожидаясь его завершения.</summary>
public interface IWindowCloser
{
    /// <summary>Отправляет WM_CLOSE всем верхнеуровневым окнам указанного процесса.</summary>
    WindowCloseResult CloseWindows(int processId);
}
