using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Minecraft4OSU.Core.Graphics;

namespace Minecraft4OSU.Core.Jni;

public unsafe class JvmHost : IDisposable
{
    private static readonly object _syncLock = new();
    private static JvmHost? _instance;

    public static volatile bool IsHostExiting;

    private static bool _isLoggingRedirected;
    private volatile bool _exitNotified;
    private bool _isInitialized;
    private IntPtr _javaVmPtr = IntPtr.Zero;

    private IntPtr _jvmDllHandle = IntPtr.Zero;
    private JniEnv? _mainEnv;
    private Thread? _minecraftThread;

    static JvmHost()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => IsHostExiting = true;
    }

    private JvmHost()
    {
    }

    public static JvmHost Instance
    {
        get
        {
            lock (_syncLock)
            {
                _instance ??= new JvmHost();
                return _instance;
            }
        }
    }

    public bool IsRunning => _minecraftThread != null && _minecraftThread.IsAlive;

    public string? CurrentInstanceName { get; set; }

    public IntPtr JavaVmPtr => _javaVmPtr;

    public static string LogFilePath { get; private set; } = string.Empty;

    public void Dispose()
    {
        DestroyJvm();
    }

    public event Action? OnMinecraftExited;

    public static void TerminateOnHostExit()
    {
        IsHostExiting = true;
        Environment.Exit(0);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool SetDllDirectory(string lpPathName);

    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr __acrt_iob_func(uint index);

    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern IntPtr freopen(string path, string mode, IntPtr stream);

    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int setvbuf(IntPtr stream, IntPtr buffer, int mode, nuint size);

    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int fflush(IntPtr stream);

    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern int fputs(string str, IntPtr stream);

    public static void SetupLogging(string dotMinecraftPath, string logFileName = "minecraft4osu_jvm.log")
    {
        try
        {
            var logDir = Path.Combine(dotMinecraftPath, "logs");
            Directory.CreateDirectory(logDir);
            LogFilePath = Path.Combine(logDir, logFileName);

            var pOut = __acrt_iob_func(1);
            var pErr = __acrt_iob_func(2);
            if (pOut != IntPtr.Zero)
            {
                freopen(LogFilePath, "a", pOut);
                setvbuf(pOut, IntPtr.Zero, 0x0004 /* _IONBF */, 0);
            }

            if (pErr != IntPtr.Zero)
            {
                freopen(LogFilePath, "a", pErr);
                setvbuf(pErr, IntPtr.Zero, 0x0004 /* _IONBF */, 0);
            }

            _isLoggingRedirected = true;

            AppendLog(
                $"\n==================== Minecraft4OSU Session [{DateTime.Now:yyyy-MM-dd HH:mm:ss}] ====================\n" +
                $"Process: {Environment.ProcessPath} (PID: {Environment.ProcessId})\n" +
                $"BaseDirectory: {AppDomain.CurrentDomain.BaseDirectory}\n" +
                $"OS: {Environment.OSVersion}");
        }
        catch
        {
        }
    }

    public static void AppendLog(string message)
    {
        try
        {
            if (_isLoggingRedirected)
            {
                var pOut = __acrt_iob_func(1);
                if (pOut != IntPtr.Zero)
                {
                    fputs(message + "\n", pOut);
                    fflush(pOut);
                    return;
                }
            }

            if (!string.IsNullOrEmpty(LogFilePath))
            {
                using var fs = new FileStream(LogFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var sw = new StreamWriter(fs, Encoding.UTF8);
                sw.WriteLine(message);
                sw.Flush();
            }
        }
        catch
        {
        }
    }

    private void NotifyMinecraftExited()
    {
        if (_exitNotified)
            return;
        _exitNotified = true;

        CurrentInstanceName = null;
        NativeHooks.Reset();
        SdlEventRouter.ResetMinecraftState();

        try
        {
            OnMinecraftExited?.Invoke();
        }
        catch
        {
        }
    }

    /// <summary>
    ///     自动查找本地可用的 jvm.dll
    /// </summary>
    public static string? FindDefaultJvmDll()
    {
        var searchPaths = new List<string>
        {
            @"D:\Program Files\Zulu\zulu-25\bin\server\jvm.dll",
            @"C:\Program Files\Zulu\zulu-25\bin\server\jvm.dll",
            @"C:\Program Files\Java\jdk-21\bin\server\jvm.dll",
            @"C:\Program Files\Eclipse Adoptium\jdk-21.0.0-hotspot\bin\server\jvm.dll",
            @"C:\Program Files\Eclipse Adoptium\jdk-17.0.0-hotspot\bin\server\jvm.dll"
        };

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(javaHome)) searchPaths.Insert(0, Path.Combine(javaHome, "bin", "server", "jvm.dll"));

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
            foreach (var segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                try
                {
                    var candidate = Path.Combine(segment, "server", "jvm.dll");
                    if (File.Exists(candidate))
                        searchPaths.Add(candidate);
                    var candidate2 = Path.Combine(segment, "..", "bin", "server", "jvm.dll");
                    if (File.Exists(candidate2))
                        searchPaths.Add(Path.GetFullPath(candidate2));
                }
                catch
                {
                }

        foreach (var path in searchPaths)
            if (File.Exists(path))
                return path;

        return null;
    }

    /// <summary>
    ///     在独立子进程内加载 jvm.dll 并初始化唯一的 JVM 实例
    /// </summary>
    public void Initialize(string jvmDllPath, IEnumerable<string> options)
    {
        lock (_syncLock)
        {
            if (_isInitialized)
                return;

            if (!File.Exists(jvmDllPath))
                throw new FileNotFoundException($"Cannot find jvm.dll at {jvmDllPath}");

            var binDir = Path.GetDirectoryName(Path.GetDirectoryName(jvmDllPath));
            if (!string.IsNullOrEmpty(binDir)) SetDllDirectory(binDir);

            AppendLog($"[{DateTime.Now:HH:mm:ss}] [C#] Loading jvm.dll: {jvmDllPath}");
            _jvmDllHandle = NativeLibrary.Load(jvmDllPath);
            if (_jvmDllHandle == IntPtr.Zero)
                throw new InvalidOperationException($"Failed to load native library: {jvmDllPath}");
            AppendLog($"[{DateTime.Now:HH:mm:ss}] [C#] Loaded jvm.dll handle=0x{_jvmDllHandle.ToInt64():X}");

            var pCreateVm = NativeLibrary.GetExport(_jvmDllHandle, "JNI_CreateJavaVM");
            var createJavaVm = Marshal.GetDelegateForFunctionPointer<JniApi.JNI_CreateJavaVM_Delegate>(pCreateVm);

            var optList = new List<string>(options);
            if (!optList.Exists(o => o.StartsWith("-Dfile.encoding=")))
                optList.Add("-Dfile.encoding=UTF-8");
            if (!optList.Exists(o => o.StartsWith("-Dlog4j2.formatMsgNoLookups=")))
                optList.Add("-Dlog4j2.formatMsgNoLookups=true");

            var nativeOptions = new JniApi.JavaVMOption[optList.Count];
            var allocatedStrings = new List<IntPtr>();

            try
            {
                for (var i = 0; i < optList.Count; i++)
                {
                    var bytes = Encoding.UTF8.GetBytes(optList[i] + "\0");
                    var strPtr = Marshal.AllocHGlobal(bytes.Length);
                    Marshal.Copy(bytes, 0, strPtr, bytes.Length);
                    allocatedStrings.Add(strPtr);

                    nativeOptions[i] = new JniApi.JavaVMOption
                    {
                        optionString = strPtr,
                        extraInfo = IntPtr.Zero
                    };
                }

                fixed (JniApi.JavaVMOption* pOptions = nativeOptions)
                {
                    var initArgs = new JniApi.JavaVMInitArgs
                    {
                        version = JniApi.JNI_VERSION_19,
                        nOptions = nativeOptions.Length,
                        options = (IntPtr)pOptions,
                        ignoreUnrecognized = 1
                    };

                    AppendLog(
                        $"[{DateTime.Now:HH:mm:ss}] [C#] Calling JNI_CreateJavaVM with {nativeOptions.Length} options...");
                    var result = createJavaVm(out _javaVmPtr, out var pEnv, &initArgs);
                    AppendLog($"[{DateTime.Now:HH:mm:ss}] [C#] JNI_CreateJavaVM returned {result}");
                    if (result != JniApi.JNI_OK)
                    {
                        initArgs.version = JniApi.JNI_VERSION_1_8;
                        result = createJavaVm(out _javaVmPtr, out pEnv, &initArgs);
                    }

                    if (result != JniApi.JNI_OK)
                        throw new InvalidOperationException($"JNI_CreateJavaVM failed with code: {result}");

                    _mainEnv = new JniEnv(pEnv);
                    _isInitialized = true;
                }
            }
            finally
            {
                foreach (var ptr in allocatedStrings) Marshal.FreeHGlobal(ptr);
            }
        }
    }

    /// <summary>
    ///     在当前线程附加到 JVM 并获取 JniEnv
    /// </summary>
    public JniEnv AttachCurrentThread(string threadName = "MinecraftBridgeThread")
    {
        if (_javaVmPtr == IntPtr.Zero)
            throw new InvalidOperationException("JVM is not initialized.");

        var functions = *(void***)_javaVmPtr;
        var del = Marshal.GetDelegateForFunctionPointer<AttachCurrentThreadDelegate>((IntPtr)functions[4]);

        var nameBytes = Encoding.UTF8.GetBytes(threadName + "\0");
        fixed (byte* pName = nameBytes)
        {
            var attachArgs = new JniApi.JavaVMAttachArgs
            {
                version = JniApi.JNI_VERSION_1_8,
                name = (IntPtr)pName,
                group = IntPtr.Zero
            };

            var res = del(_javaVmPtr, out var pEnv, &attachArgs);
            if (res != JniApi.JNI_OK)
                throw new InvalidOperationException($"AttachCurrentThread failed with code: {res}");

            return new JniEnv(pEnv);
        }
    }

    /// <summary>
    ///     在独立的后台线程中执行 Minecraft 主方法 (如 net.fabricmc.loader.impl.launch.knot.KnotClient)
    /// </summary>
    public void StartMinecraft(string mainClass, string[] gameArgs, Action<Exception>? onCrash = null)
    {
        if (!_isInitialized)
            throw new InvalidOperationException("JVM must be initialized before starting Minecraft.");

        if (IsRunning)
            throw new InvalidOperationException("Minecraft is already running in this process.");

        _exitNotified = false;

        _minecraftThread = new Thread(() =>
        {
            try
            {
                SdlEventRouter.SetMinecraftThreadId(GetCurrentThreadId());
                SdlEventRouter.Install();

                AppendLog(
                    $"[{DateTime.Now:HH:mm:ss}] [C#] Attaching thread to JVM and preparing to invoke {mainClass}.main...");

                var env = AttachCurrentThread("Minecraft-Main");

                var jniClassName = mainClass.Replace('.', '/');
                var cls = env.FindClass(jniClassName);
                if (cls == IntPtr.Zero)
                    throw new ClassNotFoundException($"Cannot find main class: {mainClass}");

                var mid = env.GetStaticMethodID(cls, "main", "([Ljava/lang/String;)V");
                if (mid == IntPtr.Zero)
                    throw new MissingMethodException($"Cannot find static main(String[]) in {mainClass}");

                var stringClass = env.FindClass("java/lang/String");
                var argsArray = env.NewObjectArray(gameArgs.Length, stringClass);

                for (var i = 0; i < gameArgs.Length; i++)
                {
                    var jstr = env.NewStringUTF(gameArgs[i]);
                    env.SetObjectArrayElement(argsArray, i, jstr);
                }

                AppendLog(
                    $"[{DateTime.Now:HH:mm:ss}] [C#] Invoking {mainClass}.main with {gameArgs.Length} arguments...");
                env.CallStaticVoidMethod(cls, mid, argsArray);

                AppendLog($"[{DateTime.Now:HH:mm:ss}] [C#] {mainClass}.main exited naturally.");
                NotifyMinecraftExited();
            }
            catch (Exception ex)
            {
                try
                {
                    fflush(IntPtr.Zero);
                    AppendLog($"\n[{DateTime.Now:HH:mm:ss}] [FATAL C# EXCEPTION]: {ex}");
                }
                catch
                {
                }

                onCrash?.Invoke(ex);
                NotifyMinecraftExited();
            }
        })
        {
            Name = "Minecraft-Main",
            IsBackground = true
        };

        _minecraftThread.Start();
    }

    public void DestroyJvm()
    {
        lock (_syncLock)
        {
            CurrentInstanceName = null;
            _javaVmPtr = IntPtr.Zero;
            _mainEnv = null;
            _isInitialized = false;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AttachCurrentThreadDelegate(IntPtr vm, out IntPtr penv, void* args);
}

public class ClassNotFoundException : Exception
{
    public ClassNotFoundException(string message) : base(message)
    {
    }
}