using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Minecraft4OSU.Core.Jni;

public unsafe class JniEnv
{
    private readonly void** _functions;

    public JniEnv(IntPtr envPtr)
    {
        if (envPtr == IntPtr.Zero)
            throw new ArgumentNullException(nameof(envPtr));

        Handle = envPtr;
        _functions = *(void***)envPtr;
    }

    public IntPtr Handle { get; }

    // Standard JNI 1.8+ Table Offsets (in IntPtr words)
    // 4: GetVersion
    // 6: FindClass
    // 15: ExceptionOccurred
    // 16: ExceptionDescribe
    // 17: ExceptionClear
    // 113: GetStaticMethodID
    // 141: CallStaticVoidMethod
    // 167: NewStringUTF
    // 172: NewObjectArray
    // 174: SetObjectArrayElement
    // 228: ExceptionCheck

    public int GetVersion()
    {
        var del = Marshal.GetDelegateForFunctionPointer<GetVersionDelegate>((IntPtr)_functions[4]);
        return del(Handle);
    }

    public IntPtr FindClass(string name)
    {
        var del = Marshal.GetDelegateForFunctionPointer<FindClassDelegate>((IntPtr)_functions[6]);
        var utf8 = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* p = utf8)
        {
            var cls = del(Handle, p);
            CheckException();
            return cls;
        }
    }

    public IntPtr GetStaticMethodID(IntPtr clazz, string name, string signature)
    {
        var del = Marshal.GetDelegateForFunctionPointer<GetStaticMethodIDDelegate>((IntPtr)_functions[113]);
        var nameBytes = Encoding.UTF8.GetBytes(name + "\0");
        var sigBytes = Encoding.UTF8.GetBytes(signature + "\0");

        fixed (byte* pName = nameBytes)
        fixed (byte* pSig = sigBytes)
        {
            var mid = del(Handle, clazz, pName, pSig);
            CheckException();
            return mid;
        }
    }

    public void CallStaticVoidMethod(IntPtr clazz, IntPtr methodID, IntPtr arg1)
    {
        var del = Marshal.GetDelegateForFunctionPointer<CallStaticVoidMethod1Delegate>((IntPtr)_functions[141]);
        del(Handle, clazz, methodID, arg1);
        CheckException();
    }

    public IntPtr NewStringUTF(string text)
    {
        var del = Marshal.GetDelegateForFunctionPointer<NewStringUTFDelegate>((IntPtr)_functions[167]);
        var bytes = Encoding.UTF8.GetBytes((text ?? "") + "\0");
        fixed (byte* p = bytes)
        {
            var jstr = del(Handle, p);
            CheckException();
            return jstr;
        }
    }

    public IntPtr NewObjectArray(int length, IntPtr elementClass)
    {
        var del = Marshal.GetDelegateForFunctionPointer<NewObjectArrayDelegate>((IntPtr)_functions[172]);
        var arr = del(Handle, length, elementClass, IntPtr.Zero);
        CheckException();
        return arr;
    }

    public void SetObjectArrayElement(IntPtr array, int index, IntPtr val)
    {
        var del = Marshal.GetDelegateForFunctionPointer<SetObjectArrayElementDelegate>((IntPtr)_functions[174]);
        del(Handle, array, index, val);
        CheckException();
    }

    public bool ExceptionCheck()
    {
        var del = Marshal.GetDelegateForFunctionPointer<ExceptionCheckDelegate>((IntPtr)_functions[228]);
        return del(Handle) != 0;
    }

    public void ExceptionDescribe()
    {
        var del = Marshal.GetDelegateForFunctionPointer<ExceptionDescribeDelegate>((IntPtr)_functions[16]);
        del(Handle);
    }

    public void ExceptionClear()
    {
        var del = Marshal.GetDelegateForFunctionPointer<ExceptionClearDelegate>((IntPtr)_functions[17]);
        del(Handle);
    }

    public void CheckException()
    {
        if (ExceptionCheck())
        {
            ExceptionDescribe();
            ExceptionClear();
            throw new InvalidOperationException("A Java exception occurred during JNI operation.");
        }
    }

    // Delegates
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetVersionDelegate(IntPtr env);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr FindClassDelegate(IntPtr env, byte* name);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr GetStaticMethodIDDelegate(IntPtr env, IntPtr clazz, byte* name, byte* sig);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CallStaticVoidMethodVDelegate(IntPtr env, IntPtr clazz, IntPtr methodID, IntPtr args);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CallStaticVoidMethod1Delegate(IntPtr env, IntPtr clazz, IntPtr methodID, IntPtr arg1);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr NewStringUTFDelegate(IntPtr env, byte* bytes);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr NewObjectArrayDelegate(IntPtr env, int length, IntPtr elementClass, IntPtr initialElement);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void SetObjectArrayElementDelegate(IntPtr env, IntPtr array, int index, IntPtr val);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr ExceptionOccurredDelegate(IntPtr env);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ExceptionDescribeDelegate(IntPtr env);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ExceptionClearDelegate(IntPtr env);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate byte ExceptionCheckDelegate(IntPtr env);
}