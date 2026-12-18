using System;
using ILRuntime.Runtime.CLRBinding;
using ILRuntimeTest.TestFramework;

namespace TestCases
{
    static class NeoInteropTest
    {
        sealed class Child : TestClass2
        {
            protected override void AbMethod1() { }
            public override float AbMethod2(int arg1) => arg1;
        }

        static int calls;
        static void Callback() => calls++;

        [SkipCLRBindingGeneration]
        public static void ReflectionAndStorage()
        {
            Type type = typeof(string);
            Action callback = Callback;
            var child = new Child();
            NeoInteropHost.Reflected(type, type, callback, child, ref type);
            var host = new NeoInteropHost(typeof(string)) { Field = typeof(string) };
            NeoInteropHost.StaticField = typeof(string);
            object[] values = { typeof(string), callback, child };
            calls = 0;
            host.CheckStorage(values, new Action[] { callback });
            if (calls != 1 || !ReferenceEquals(values[2], child))
                throw new InvalidOperationException("CLR array round trip changed identity");
        }

        public static void GeneratedReferences()
        {
            Type type = typeof(string);
            Action callback = Callback;
            TestClass2 child = new Child();
            TestClass2 original = child;
            calls = 0;
            NeoInteropHost.Bound(typeof(string), ref type, ref callback, ref child);
            if (calls != 1 || type != typeof(int) || !ReferenceEquals(child, original))
                throw new InvalidOperationException("CLR ref writeback changed identity or value");
        }

        [SkipCLRBindingGeneration]
        public static void GeneratedEnumSlots()
        {
            // Legacy boxes enum returns through Int32 and cannot represent this value.
            if (NeoInteropHost.CheckNeoBindings())
                CheckWideReturn();
        }

        static void CheckWideReturn()
        {
            var result = NeoInteropHost.EnumSlots(InteropByte.A, InteropByte.B,
                InteropShort.A, InteropShort.B, InteropLong.High, 17);
            if (result != InteropLong.High || result == (InteropLong)2)
                throw new InvalidOperationException("Truncated enum return");
        }
    }
}
