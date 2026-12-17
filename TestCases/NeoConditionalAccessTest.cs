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
            public int Id;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int GetId() => Id;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Panel Create(int id) => new Panel { Id = id };

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int CoalesceId() => (Child ?? Create(Id + 7)).GetId();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int ChainId() => (Child?.Child ?? Child ?? Create(Id + 7)).GetId();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int EnsureId() => (Child ??= Create(Id + 7)).GetId();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public void IncrementSelected()
            {
                ref int selected = ref (Child != null ? ref Child.Id : ref Id);
                selected++;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int Pick(int index)
            {
                Panel selected;
                switch (index)
                {
                    case 0: selected = this; break;
                    case 1: selected = Child ?? Create(11); break;
                    case 2: selected = Child?.Child ?? Create(12); break;
                    case 3: selected = Create(Id + 3); break;
                    default: selected = Create(99); break;
                }
                return selected.GetId();
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public bool Matches(int id) => Id == id || (Child != null && Child.GetId() == id);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static long Combine(int first, int second, long third)
                => first * 1000000L + second * 1000L + third;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public long Arguments() => Combine(GetId(), Child?.GetId() ?? 7,
                Child != null && Child.Child != null ? (long)Child.Child.GetId() : 13L);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int SelectedId()
            {
                int id = Child != null ? Child.GetId() : GetId();
                return id;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int NestedId() => Child != null
                ? (Child.Child != null ? Child.Child.GetId() : Child.GetId())
                : GetId();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int Count() => Pending?.Count ?? 0;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public string Label() => "pending=" + (Pending?.Count ?? 0);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public float ChildSpeed() => Child?.Speed ?? 1f;
        }

        public static void NeoConditionalCoalesce()
        {
            var p = new Panel { Id = 100 };
            if (p.CoalesceId() != 107) throw new Exception("Missing fallback");
            p.Child = new Panel { Id = 201 };
            if (p.CoalesceId() != 201) throw new Exception("Lost left operand");
        }

        public static void NeoConditionalChain()
        {
            var p = new Panel { Id = 100 };
            if (p.ChainId() != 107) throw new Exception("Missing last operand");
            p.Child = new Panel { Id = 201 };
            if (p.ChainId() != 201) throw new Exception("Lost middle operand");
            p.Child.Child = new Panel { Id = 302 };
            if (p.ChainId() != 302) throw new Exception("Lost first operand");
        }

        public static void NeoConditionalArguments()
        {
            var p = new Panel { Id = 100 };
            if (p.Arguments() != 100007013L) throw new Exception("Missing default arguments");
            p.Child = new Panel { Id = 201 };
            if (p.Arguments() != 100201013L) throw new Exception("Lost second argument");
            p.Child.Child = new Panel { Id = 302 };
            if (p.Arguments() != 100201302L) throw new Exception("Lost third argument");
        }

        public static void NeoConditionalAssignment()
        {
            var p = new Panel { Id = 100 };
            if (p.EnsureId() != 107 || p.Child.Id != 107) throw new Exception("Missing assignment");
            p.Child.Id = 201;
            if (p.EnsureId() != 201 || p.Child.Id != 201) throw new Exception("Overwrote child");
        }

        public static void NeoConditionalReference()
        {
            var p = new Panel { Id = 100 };
            p.IncrementSelected();
            if (p.Id != 101) throw new Exception("Lost parent reference");
            p.Child = new Panel { Id = 201 };
            p.IncrementSelected();
            if (p.Id != 101 || p.Child.Id != 202) throw new Exception("Lost child reference");
        }

        public static void NeoConditionalSwitch()
        {
            var p = new Panel { Id = 100 };
            if (p.Pick(0) != 100 || p.Pick(1) != 11 || p.Pick(2) != 12 || p.Pick(3) != 103 || p.Pick(4) != 99)
                throw new Exception("Invalid switch result without child");
            p.Child = new Panel { Id = 201, Child = new Panel { Id = 302 } };
            if (p.Pick(1) != 201 || p.Pick(2) != 302) throw new Exception("Lost switch result");
        }

        public static void NeoConditionalShortCircuit()
        {
            var p = new Panel { Id = 100 };
            if (!p.Matches(100) || p.Matches(201)) throw new Exception("Missing short circuit");
            p.Child = new Panel { Id = 201 };
            if (!p.Matches(201) || p.Matches(302)) throw new Exception("Invalid comparison");
        }

        public static void NeoConditionalJoin()
        {
            var panel = new Panel { Id = 100 };
            if (panel.SelectedId() != 100 || panel.NestedId() != 100)
                throw new Exception("Lost first branch result");
            panel.Child = new Panel { Id = 201 };
            if (panel.SelectedId() != 201 || panel.NestedId() != 201)
                throw new Exception("Lost child result");
            panel.Child.Child = new Panel { Id = 302 };
            if (panel.NestedId() != 302)
                throw new Exception("Lost nested branch result");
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
