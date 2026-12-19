using System;
using System.Runtime.InteropServices;

namespace Minecraft4OSU.Core.Jni;

public static unsafe class JniApi
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int JNI_CreateJavaVM_Delegate(
        out IntPtr pvm,
        out IntPtr penv,
        void* vm_args);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int JNI_GetCreatedJavaVMs_Delegate(
        IntPtr* vmBuf,
        int bufLen,
        out int nVMs);

    public const int JNI_VERSION_1_1 = 0x00010001;
    public const int JNI_VERSION_1_2 = 0x00010002;
    public const int JNI_VERSION_1_4 = 0x00010004;
    public const int JNI_VERSION_1_6 = 0x00010006;
    public const int JNI_VERSION_1_8 = 0x00010008;
    public const int JNI_VERSION_9 = 0x00090000;
    public const int JNI_VERSION_10 = 0x000a0000;
    public const int JNI_VERSION_19 = 0x00130000;
    public const int JNI_VERSION_20 = 0x00140000;
    public const int JNI_VERSION_21 = 0x00150000;

    public const int JNI_OK = 0;
    public const int JNI_ERR = -1;
    public const int JNI_EDETACHED = -2;
    public const int JNI_EVERSION = -3;
    public const int JNI_ENOMEM = -4;
    public const int JNI_EEXIST = -5;
    public const int JNI_EINVAL = -6;

    [StructLayout(LayoutKind.Sequential)]
    public struct JavaVMOption
    {
        public IntPtr optionString;
        public IntPtr extraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JavaVMInitArgs
    {
        public int version;
        public int nOptions;
        public IntPtr options;
        public byte ignoreUnrecognized;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JavaVMAttachArgs
    {
        public int version;
        public IntPtr name;
        public IntPtr group;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JNIInvokeInterface
    {
        public IntPtr reserved0;
        public IntPtr reserved1;
        public IntPtr reserved2;

        public IntPtr DestroyJavaVM;
        public IntPtr AttachCurrentThread;
        public IntPtr DetachCurrentThread;
        public IntPtr GetEnv;
        public IntPtr AttachCurrentThreadAsDaemon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JNINativeInterface
    {
        public IntPtr reserved0;
        public IntPtr reserved1;
        public IntPtr reserved2;
        public IntPtr reserved3;

        public IntPtr GetVersion;
        public IntPtr DefineClass;
        public IntPtr FindClass;
        public IntPtr FromReflectedMethod;
        public IntPtr FromReflectedField;
        public IntPtr ToReflectedMethod;
        public IntPtr GetSuperclass;
        public IntPtr IsAssignableFrom;
        public IntPtr ToReflectedField;

        public IntPtr Throw;
        public IntPtr ThrowNew;
        public IntPtr ExceptionOccurred;
        public IntPtr ExceptionDescribe;
        public IntPtr ExceptionClear;
        public IntPtr FatalError;

        public IntPtr PushLocalFrame;
        public IntPtr PopLocalFrame;

        public IntPtr NewGlobalRef;
        public IntPtr DeleteGlobalRef;
        public IntPtr DeleteLocalRef;
        public IntPtr IsSameObject;
        public IntPtr NewLocalRef;
        public IntPtr EnsureLocalCapacity;

        public IntPtr AllocObject;
        public IntPtr NewObject;
        public IntPtr NewObjectA;
        public IntPtr NewObjectV;

        public IntPtr GetObjectClass;
        public IntPtr IsInstanceOf;

        public IntPtr GetMethodID;
        // Many virtual call pointers...
    }
}