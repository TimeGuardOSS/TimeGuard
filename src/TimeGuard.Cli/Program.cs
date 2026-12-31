using System.Text;

namespace TimeGuard.Cli;

/// <summary>
/// Точка входа консольной утилиты TimeGuardCli: только собирает зависимости
/// и передаёт управление <see cref="CliApplication"/>.
/// </summary>
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // Нет консольного потока вывода (например, запуск без консоли) — работаем как есть.
        }
        catch (PlatformNotSupportedException)
        {
            // Платформа не поддерживает смену кодировки консоли.
        }

        var application = new CliApplication(
            new Ipc.PipeIpcClient(),
            Console.Out,
            Console.Error);
        return await application.RunAsync(args).ConfigureAwait(false);
    }
}
