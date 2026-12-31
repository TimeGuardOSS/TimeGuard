using System.Runtime.InteropServices;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Раннее подключение процесса службы к SCM через Win32 API без ServiceBase и
/// Microsoft.Extensions.Hosting. На холодной загрузке Windows JIT и загрузка
/// сборок Generic Host могут занять больше 45 секунд, тогда SCM завершает запуск
/// службы ошибкой 1053. Поэтому диспетчер SCM запускается первым, сразу сообщает
/// START_PENDING и продлевает ожидание, пока в фоне собирается и стартует хост.
/// Требует проверки на Windows VM.
/// </summary>
internal static class WindowsServiceBootstrap
{
    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceStopped = 1;
    private const uint ServiceStartPending = 2;
    private const uint ServiceStopPending = 3;
    private const uint ServiceRunning = 4;
    private const uint ServiceAcceptStop = 0x00000001;
    private const uint ServiceAcceptShutdown = 0x00000004;
    private const uint ServiceControlStop = 1;
    private const uint ServiceControlInterrogate = 4;
    private const uint ServiceControlShutdown = 5;
    private const uint ErrorExceptionInService = 1064;
    private const int ErrorFailedServiceControllerConnect = 1063;
    private const uint StartupWaitHintMilliseconds = 30_000;
    private const int StatusUpdateIntervalMilliseconds = 2_000;
    private const int ShutdownWaitTimeoutMilliseconds = 30_000;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ServiceMainProc(int argc, IntPtr argv);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint HandlerExProc(uint control, uint eventType, IntPtr eventData, IntPtr context);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceCtrlDispatcherW(IntPtr serviceStartTable);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr RegisterServiceCtrlHandlerExW(
        string serviceName,
        HandlerExProc handler,
        IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceStatus(IntPtr statusHandle, ref ServiceStatus serviceStatus);

    private static readonly object StatusSync = new();
    private static readonly ServiceMainProc MainCallback = ServiceMain;
    private static readonly HandlerExProc HandlerCallback = ControlHandler;

    private static IntPtr _statusHandle;
    private static uint _state = ServiceStopped;
    private static uint _controlsAccepted;
    private static uint _checkPoint;
    private static uint _waitHint;
    private static uint _win32ExitCode;
    private static ServiceStatus _lastStatus;
    private static ServiceHostBridge? _bridge;
    private static Thread? _hostThread;
    private static int _stopWaiterStarted;
    private static int _serviceExitCode;

    /// <summary>
    /// Пытается запустить процесс как службу SCM. Возвращает <c>null</c>, если
    /// процесс запущен не службой (например, из консоли); иначе — код завершения
    /// после остановки службы.
    /// </summary>
    public static int? TryRunAsService(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        ResetState();
        IntPtr namePointer = IntPtr.Zero;
        IntPtr tablePointer = IntPtr.Zero;
        try
        {
            namePointer = Marshal.StringToHGlobalUni(ServiceMetadata.ServiceName);
            IntPtr mainPointer = Marshal.GetFunctionPointerForDelegate(MainCallback);
            int entrySize = IntPtr.Size * 2;
            tablePointer = Marshal.AllocHGlobal(entrySize * 2);
            Marshal.WriteIntPtr(tablePointer, 0, namePointer);
            Marshal.WriteIntPtr(tablePointer, IntPtr.Size, mainPointer);
            Marshal.WriteIntPtr(tablePointer, entrySize, IntPtr.Zero);
            Marshal.WriteIntPtr(tablePointer, entrySize + IntPtr.Size, IntPtr.Zero);

            if (StartServiceCtrlDispatcherW(tablePointer))
            {
                var hostThread = _hostThread;
                hostThread?.Join(TimeSpan.FromSeconds(10));
                return Volatile.Read(ref _serviceExitCode) == 0 ? 0 : 1;
            }

            int error = Marshal.GetLastWin32Error();
            if (error == ErrorFailedServiceControllerConnect)
            {
                return null;
            }

            return 1;
        }
        finally
        {
            if (tablePointer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(tablePointer);
            }

            if (namePointer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(namePointer);
            }
        }
    }

    private static void ResetState()
    {
        lock (StatusSync)
        {
            _statusHandle = IntPtr.Zero;
            _state = ServiceStopped;
            _controlsAccepted = 0;
            _checkPoint = 0;
            _waitHint = 0;
            _win32ExitCode = 0;
            _lastStatus = default;
            _bridge = null;
            _hostThread = null;
            _stopWaiterStarted = 0;
            _serviceExitCode = 0;
        }
    }

    private static void ServiceMain(int argc, IntPtr argv)
    {
        var handler = RegisterServiceCtrlHandlerExW(
            ServiceMetadata.ServiceName,
            HandlerCallback,
            IntPtr.Zero);
        if (handler == IntPtr.Zero)
        {
            return;
        }

        var bridge = new ServiceHostBridge();
        lock (StatusSync)
        {
            _statusHandle = handler;
            _bridge = bridge;
            _state = ServiceStartPending;
            PublishStatusLocked(ServiceStartPending, 0, 1, StartupWaitHintMilliseconds, 0);
        }

        var hostThread = new Thread(() => HostStarter.Start(Array.Empty<string>(), bridge))
        {
            IsBackground = true,
            Name = "TimeGuard Service Host",
        };
        _hostThread = hostThread;
        hostThread.Start();

        uint checkpoint = 1;
        long lastHint = Environment.TickCount64;
        while (true)
        {
            if (bridge.IsStarted)
            {
                bool becameRunning = false;
                lock (StatusSync)
                {
                    if (_state == ServiceStartPending)
                    {
                        _state = ServiceRunning;
                        PublishStatusLocked(
                            ServiceRunning,
                            ServiceAcceptStop | ServiceAcceptShutdown,
                            0,
                            0,
                            0);
                        becameRunning = true;
                    }
                }

                if (becameRunning)
                {
                    StartHostWatchdog(bridge);
                }

                return;
            }

            if (bridge.IsFailed || bridge.IsHostExited)
            {
                lock (StatusSync)
                {
                    if (_state == ServiceStartPending)
                    {
                        _state = ServiceStopped;
                        Volatile.Write(ref _serviceExitCode, (int)ErrorExceptionInService);
                        PublishStatusLocked(
                            ServiceStopped,
                            0,
                            0,
                            0,
                            ErrorExceptionInService);
                    }
                }

                return;
            }

            long now = Environment.TickCount64;
            if (now - lastHint >= StatusUpdateIntervalMilliseconds)
            {
                checkpoint++;
                lock (StatusSync)
                {
                    if (_state == ServiceStartPending)
                    {
                        PublishStatusLocked(
                            ServiceStartPending,
                            0,
                            checkpoint,
                            StartupWaitHintMilliseconds,
                            0);
                    }
                }

                lastHint = now;
            }

            Thread.Sleep(100);
        }
    }

    private static uint ControlHandler(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        if (control == ServiceControlInterrogate)
        {
            lock (StatusSync)
            {
                if (_statusHandle != IntPtr.Zero)
                {
                    var status = _lastStatus;
                    SetServiceStatus(_statusHandle, ref status);
                }
            }

            return 0;
        }

        if (control != ServiceControlStop && control != ServiceControlShutdown)
        {
            return 0;
        }

        var bridge = _bridge;
        bool startWaiter = false;
        lock (StatusSync)
        {
            if (_statusHandle != IntPtr.Zero
                && (_state == ServiceRunning || _state == ServiceStartPending))
            {
                _state = ServiceStopPending;
                _checkPoint = 1;
                _waitHint = StartupWaitHintMilliseconds;
                PublishStatusLocked(
                    ServiceStopPending,
                    0,
                    1,
                    StartupWaitHintMilliseconds,
                    0);
                startWaiter = Interlocked.Exchange(ref _stopWaiterStarted, 1) == 0;
            }
        }

        bridge?.RequestStop();
        if (startWaiter && bridge is not null)
        {
            StartStopWaiter(bridge);
        }

        return 0;
    }

    private static void StartStopWaiter(ServiceHostBridge bridge)
    {
        var thread = new Thread(() =>
        {
            long deadline = Environment.TickCount64 + ShutdownWaitTimeoutMilliseconds;
            while (!bridge.IsStopped
                   && !bridge.IsHostExited
                   && Environment.TickCount64 < deadline)
            {
                Thread.Sleep(50);
            }

            lock (StatusSync)
            {
                if (_statusHandle != IntPtr.Zero
                    && (_state == ServiceStopPending || _state == ServiceStartPending))
                {
                    _state = ServiceStopped;
                    PublishStatusLocked(ServiceStopped, 0, 0, 0, 0);
                }
            }
        })
        {
            IsBackground = true,
            Name = "TimeGuard Stop Waiter",
        };
        thread.Start();
    }

    private static void StartHostWatchdog(ServiceHostBridge bridge)
    {
        var thread = new Thread(() =>
        {
            while (!bridge.IsHostExited)
            {
                Thread.Sleep(200);
            }

            lock (StatusSync)
            {
                if (_statusHandle != IntPtr.Zero && _state == ServiceRunning)
                {
                    _state = ServiceStopped;
                    uint exitCode = bridge.ExitCode == 0
                        ? ErrorExceptionInService
                        : unchecked((uint)bridge.ExitCode);
                    Volatile.Write(ref _serviceExitCode, (int)exitCode);
                    PublishStatusLocked(ServiceStopped, 0, 0, 0, exitCode);
                }
            }
        })
        {
            IsBackground = true,
            Name = "TimeGuard Host Watchdog",
        };
        thread.Start();
    }

    private static void PublishStatusLocked(
        uint state,
        uint controlsAccepted,
        uint checkpoint,
        uint waitHint,
        uint win32ExitCode)
    {
        _state = state;
        _controlsAccepted = controlsAccepted;
        _checkPoint = checkpoint;
        _waitHint = waitHint;
        _win32ExitCode = win32ExitCode;
        _lastStatus = new ServiceStatus
        {
            ServiceType = ServiceWin32OwnProcess,
            CurrentState = state,
            ControlsAccepted = controlsAccepted,
            Win32ExitCode = win32ExitCode,
            ServiceSpecificExitCode = 0,
            CheckPoint = checkpoint,
            WaitHint = waitHint,
        };
        if (_statusHandle != IntPtr.Zero)
        {
            SetServiceStatus(_statusHandle, ref _lastStatus);
        }
    }
}
