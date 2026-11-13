using System.Runtime.InteropServices;

namespace DpiTool.Cli;

/// <summary>
/// Windows servis denetim yöneticisine (SCM) doğrudan advapi32 ile bağlanır; ek paket gerekmez.
/// Gövde bir kez çalışır; dönüş değeri servisin çıkış kodu olur:
///   0            → düzgün durdu (kurtarma eylemi çalışmaz)
///   &gt; 0          → hata koduyla durdu (sc query'de görünür; kurtarma eylemi çalışmaz — yapılandırma/çakışma hataları)
///   <see cref="Crash"/> → süreç durum bildirmeden kapanır; SCM bunu çökme sayar ve kurtarma eylemiyle yeniden başlatır.
/// </summary>
static class WinService
{
    public const int Crash = int.MinValue;

    public sealed class Context
    {
        internal Action? OnRunning;
        /// <summary>Başlatma bitti: SCM'ye "çalışıyor" bildirilir, durdurma isteği kabul edilmeye başlanır.</summary>
        public void ReportRunning() => OnRunning?.Invoke();
    }

    const int SERVICE_WIN32_OWN_PROCESS = 0x10;
    const int STOPPED = 1, START_PENDING = 2, STOP_PENDING = 3, RUNNING = 4;
    const int ACCEPT_STOP = 1, ACCEPT_SHUTDOWN = 4;
    const int CONTROL_STOP = 1, CONTROL_INTERROGATE = 4, CONTROL_SHUTDOWN = 5;
    const int ERROR_SERVICE_SPECIFIC_ERROR = 1066, ERROR_CALL_NOT_IMPLEMENTED = 120;
    const int ERROR_FAILED_SERVICE_CONTROLLER_CONNECT = 1063;

    [StructLayout(LayoutKind.Sequential)]
    struct STATUS { public int Type, State, Accepted, Win32Exit, SpecificExit, CheckPoint, WaitHint; }
    [StructLayout(LayoutKind.Sequential)]
    struct ENTRY { public IntPtr Name; public IntPtr Proc; }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void MainFn(int argc, IntPtr argv);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int HandlerFn(int control, int eventType, IntPtr data, IntPtr ctx);

    [DllImport("advapi32.dll", SetLastError = true)] static extern bool StartServiceCtrlDispatcherW([In] ENTRY[] table);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr RegisterServiceCtrlHandlerExW(string name, HandlerFn fn, IntPtr ctx);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetServiceStatus(IntPtr h, ref STATUS s);

    // Yerel koda verilen temsilciler GC'ye karşı statik alanlarda tutulur.
    static MainFn? _main;
    static HandlerFn? _handler;
    static Func<Context, CancellationToken, Task<int>>? _body;
    static string _name = "";
    static IntPtr _h;
    static STATUS _st;
    static readonly object _gate = new();
    static readonly CancellationTokenSource _cts = new();
    static int _result;

    /// <summary>SCM tarafından başlatıldıysa servisi çalıştırır; servis bitince döner. Konsoldan çağrılırsa hata verir.</summary>
    public static int Run(string name, Func<Context, CancellationToken, Task<int>> body)
    {
        _name = name; _body = body; _main = ServiceMain; _handler = Handler;
        var table = new[]
        {
            new ENTRY { Name = Marshal.StringToHGlobalUni(name), Proc = Marshal.GetFunctionPointerForDelegate(_main) },
            new ENTRY(),
        };
        if (!StartServiceCtrlDispatcherW(table))
        {
            var e = Marshal.GetLastWin32Error();
            Console.Error.WriteLine(e == ERROR_FAILED_SERVICE_CONTROLLER_CONNECT
                ? "service-run yalnızca Windows servisi olarak çalışır. Başlatmak için: yolacdpi service start --yes"
                : $"Servis başlatılamadı (Win32 hata {e}).");
            return 1;
        }
        return _result;
    }

    static void ServiceMain(int argc, IntPtr argv)
    {
        _h = RegisterServiceCtrlHandlerExW(_name, _handler!, IntPtr.Zero);
        if (_h == IntPtr.Zero) return;
        Set(START_PENDING, waitHint: 30_000);
        int code;
        try { code = _body!(new Context { OnRunning = () => Set(RUNNING) }, _cts.Token).GetAwaiter().GetResult(); }
        catch { code = Crash; }
        if (code == Crash) Environment.Exit(1); // SCM: beklenmedik sonlanma → kurtarma eylemi (yeniden başlat)
        _result = code;
        Set(STOPPED, exitCode: code);
    }

    static int Handler(int control, int eventType, IntPtr data, IntPtr ctx)
    {
        switch (control)
        {
            case CONTROL_STOP:
            case CONTROL_SHUTDOWN:
                Set(STOP_PENDING, waitHint: 30_000);
                _cts.Cancel();
                return 0;
            case CONTROL_INTERROGATE:
                return 0;
            default:
                return ERROR_CALL_NOT_IMPLEMENTED;
        }
    }

    static void Set(int state, int waitHint = 0, int exitCode = 0)
    {
        lock (_gate)
        {
            if (_st.State == STOP_PENDING && state == RUNNING) return; // durdurma başladıysa geri "çalışıyor" deme
            _st.Type = SERVICE_WIN32_OWN_PROCESS;
            _st.State = state;
            _st.Accepted = state == RUNNING ? ACCEPT_STOP | ACCEPT_SHUTDOWN : 0;
            _st.Win32Exit = exitCode == 0 ? 0 : ERROR_SERVICE_SPECIFIC_ERROR;
            _st.SpecificExit = exitCode;
            _st.CheckPoint = state is START_PENDING or STOP_PENDING ? _st.CheckPoint + 1 : 0;
            _st.WaitHint = waitHint;
            SetServiceStatus(_h, ref _st);
        }
    }
}
