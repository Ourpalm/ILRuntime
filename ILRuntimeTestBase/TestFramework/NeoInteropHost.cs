using System;

namespace ILRuntimeTest.TestFramework
{
    public enum InteropByte : byte { A = 1, B = 2 }
    public enum InteropShort : short { A = -7, B = 9 }
    public enum InteropLong : long { High = 0x100000002 }

    public sealed class NeoInteropHost
    {
        public Type Field;
        public static object StaticField;

        public static bool CheckNeoBindings()
        {
#if ENABLE_NEO_MODE
            var type = TestBase.TestSession.LastSession.Appdomain.GetType(typeof(NeoInteropHost));
            bool IsBound(string name, int count) =>
                ((ILRuntime.CLR.Method.CLRMethod)type.GetMethod(name, count)).RedirectionNeo != null;
            if (IsBound(nameof(Reflected), 5) || !IsBound(nameof(Bound), 4) || !IsBound(nameof(EnumSlots), 6))
                throw new InvalidOperationException("Unexpected CLR binding coverage");
            return true;
#else
            return false;
#endif
        }

        public NeoInteropHost(Type type)
        {
            CheckType(type);
        }

        static void CheckType(object value)
        {
            if (!ReferenceEquals(value, typeof(string)))
                throw new InvalidOperationException("Expected the native CLR Type, got " + value?.GetType());
        }

        public static void Reflected(Type type, object boxed, object callback, object instance, ref Type byRef)
        {
            CheckType(type);
            CheckType(boxed);
            CheckType(byRef);
            if (!(callback is Action) || !(instance is TestClass2))
                throw new InvalidOperationException("Interpreter object escaped into CLR reflection");
        }

        public static void Bound(object boxed, ref Type byRef, ref Action callback, ref TestClass2 instance)
        {
            CheckType(boxed);
            CheckType(byRef);
            if (callback == null || instance == null)
                throw new InvalidOperationException("Missing CLR argument");
            byRef = typeof(int);
            callback();
        }

        public void CheckStorage(object[] values, Action[] callbacks)
        {
            CheckType(Field);
            CheckType(StaticField);
            CheckType(values[0]);
            if (!(values[1] is Action) || !(values[2] is TestClass2))
                throw new InvalidOperationException("Interpreter object escaped into object[]");
            callbacks[0]();
        }

        public static InteropLong EnumSlots(InteropByte first, InteropByte second, InteropShort third,
            InteropShort fourth, InteropLong wide, int tail)
        {
            if (first != InteropByte.A || second != InteropByte.B || third != InteropShort.A ||
                fourth != InteropShort.B || wide != InteropLong.High || tail != 17)
                throw new InvalidOperationException("Enum argument layout mismatch");
            return wide;
        }
    }
}
