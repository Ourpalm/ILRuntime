using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace TestCases
{
    public static class NeoConditionalAccessTest
    {
        sealed class Panel
        {
            public Stack<int> Pending;
            public Panel Child;
            public float Speed;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int Count() => Pending?.Count ?? 0;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public string Label() => "pending=" + (Pending?.Count ?? 0);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public float ChildSpeed() => Child?.Speed ?? 1f;
        }

        public static void NeoConditionalReceiver()
        {
            var panel = new Panel();
            if (panel.Count() != 0 || panel.Label() != "pending=0" || panel.ChildSpeed() != 1f)
                throw new Exception("Null receiver");
            panel.Pending = new Stack<int>();
            panel.Pending.Push(3);
            panel.Child = new Panel { Speed = 2.5f };
            if (panel.Count() != 1 || panel.Label() != "pending=1" || panel.ChildSpeed() != 2.5f)
                throw new Exception("Lost conditional receiver");
        }
    }
}
