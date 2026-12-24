using System;
using System.Runtime.InteropServices;

namespace ILRuntimeTest.TestFramework
{
    // Keep the imports on the CLR side. Neo calls the extern methods directly.
    public static class NeoNativeMethods
    {
        public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        [DllImport("msvcrt.dll", EntryPoint = "memmove", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr MoveWindows(ref BlittableBenchmarkVector destination,
            [In] ref BlittableBenchmarkVector source, UIntPtr bytes);

        [DllImport("libc", EntryPoint = "memmove", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr MoveUnix(ref BlittableBenchmarkVector destination,
            [In] ref BlittableBenchmarkVector source, UIntPtr bytes);

        [DllImport("msvcrt.dll", EntryPoint = "memmove", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr MoveWindows(IntPtr destination, IntPtr source, UIntPtr bytes);

        [DllImport("libc", EntryPoint = "memmove", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr MoveUnix(IntPtr destination, IntPtr source, UIntPtr bytes);
    }
}
