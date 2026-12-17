using System;
namespace TestCases
{
    public static class NeoEnumReturnTest
    {
        enum Kind { Scenario = 3 }
        enum WideKind : long { Large = 0x100000003L }

        sealed class Wrapper<T>
        {
            public Func<T> Callback;
            public int Calls;
            public Func<T> GetDelegate() => Callback;
            public void HandleOnInvoke() => Calls++;
            public T Invoke()
            {
                try
                {
                    var dele = GetDelegate();
                    if (dele != null)
                        return dele.Invoke();
                    else
                        return default;
                }
                finally { HandleOnInvoke(); }
            }
            public T Direct() => GetDelegate().Invoke();
        }
        static Kind Read() => Kind.Scenario;
        static WideKind ReadWide() => WideKind.Large;

        public static void NeoEnumReturnWide()
        {
            var wrapper = new Wrapper<WideKind> { Callback = ReadWide };
            if (wrapper.Invoke() != WideKind.Large) throw new Exception("Lost 64-bit enum");
        }

        public static void NeoEnumReturn()
        {
            var wrapper = new Wrapper<Kind> { Callback = Read };
            if (wrapper.Direct() != Kind.Scenario) throw new Exception("direct");
            int value = (int)wrapper.Invoke();
            if (value != 3) throw new Exception("wrapper returned " + value);
            if (wrapper.Calls != 1) throw new Exception("finally");
            wrapper.Callback = null;
            if (wrapper.Invoke() != default || wrapper.Calls != 2)
                throw new Exception("Missing default return or finally");
        }
    }
}
