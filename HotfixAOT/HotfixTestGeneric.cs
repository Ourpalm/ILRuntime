//#define PATCHED
using ILRuntime.Runtime;
using System;
using System.Collections.Generic;

namespace HotfixAOT
{
    [ILRuntimePatch]
    public class HotfixTestGeneric<T>
    {
        private T obj;

        public HotfixTestGeneric(T val)
        {
            TestVirtual();
            obj = val;
            TestVal(val);

        }

        public void Append(List<T> list)
        {
#if PATCHED
            list.Insert(0, obj);
#else
            list.Add(obj);
#endif
        }

        public T GetValue()
        {
#if PATCHED
            return Transform(obj);
#else
            return obj;
#endif
        }

        protected virtual void TestVirtual()
        {

        }

        public void SetTransformer(object t)
        {
#if PATCHED
            Console.WriteLine("T:" + typeof(T).FullName);
            transformer = (Func<T, T>)t;
#endif
        }

        public void TestVal(object val)
        {
        }

#if PATCHED
        private T result;
        Func<T, T> transformer;
        
        T Transform(T obj)
        {
            return transformer(obj);
        }
#endif
    }

    [ILRuntimePatch]
    public struct GenericStruct<T>
    {
        public T Value;
        public T GetValue()
        {
#if PATCHED
            return default(T);
#else
            return Value;
#endif
        }
        
        public void SetValue(T val)
        {
#if PATCHED
            Value = val;
#else
            Value = val;
#endif
        }
    }

    [ILRuntimePatch]
    public class HotfixTestGenericMethods
    {
        public T GenericMethod<T>(T val)
        {
#if PATCHED
            return default(T);
#else
            return val;
#endif
        }

        public void Replace<T>(ref T value, out T previous, T replacement)
        {
            previous = value;
#if PATCHED
            value = replacement;
#endif
        }
    }

    // The injected base call must use the derived type's T in its declaring
    // type and the base method's own generic parameter position in its signature.
    public abstract class GenericContainerBase<T>
    {
        protected List<T> items = new List<T>();

        public virtual void Add(T item)
        {
            items.Add(item);
        }

        public virtual int Count => items.Count;

        public T this[int index] => items[index];
    }

    public abstract class GenericContainerMiddle<TUnused, T> : GenericContainerBase<T>
    {
        public override void Add(T item)
        {
            base.Add(item);
        }
    }

    [ILRuntimePatch]
    public class GenericContainer<T> : GenericContainerMiddle<int, T>
    {
#if PATCHED
        private int added;
#endif

        public override void Add(T item)
        {
#if PATCHED
            base.Add(item);
            added++;
#else
            base.Add(item);
#endif
        }

        public int GetAddedCount()
        {
#if PATCHED
            return added;
#else
            return Count;
#endif
        }

        public void CallBaseAddDirectly(T item)
        {
            base.Add(item);
        }
    }

    [ILRuntimePatch]
    public class UnchangedGenericValuePair<TFirst, TSecond>
    {
        public readonly TFirst First;
        public readonly TSecond Second;

        public UnchangedGenericValuePair(TFirst first, TSecond second)
        {
            First = first;
            Second = second;
        }
    }

    public class HotfixTestGenericTestCases
    {
        static bool Test01(bool patched)
        {
            HotfixTestGeneric<int> cls = new HotfixTestGeneric<int>(100);
            List<int> list = new List<int>();
            list.Add(0);
            cls.Append(list);
            return patched ? list[0] == 100 : list[0] == 0;
        }
        static bool Test02(bool patched)
        {
            HotfixTestGeneric<int> cls = new HotfixTestGeneric<int>(100);
            cls.SetTransformer(new Func<int, int>((a) => a + 200));
            return patched ? cls.GetValue() == 300 : cls.GetValue() == 100;
        }
        static bool Test03(bool patched)
        {
            var st = new GenericStruct<int>();
            st.SetValue(42);
            return patched ? st.GetValue() == 0 : st.GetValue() == 42;
        }

        static bool Test04(bool patched)
        {
            var obj = new HotfixTestGenericMethods();
            if (patched)
                return obj.GenericMethod<int>(99) == 0 && obj.GenericMethod<string>("test") == null;
            else
                return obj.GenericMethod<int>(99) == 99 && obj.GenericMethod<string>("test") == "test";
        }

        static bool Test05(bool patched)
        {
            var obj = new GenericContainer<int>();
            obj.Add(1);
            obj.Add(2);
            obj.Add(3);
            int sum = obj[0] + obj[1] + obj[2];
            return sum == 6 && obj.GetAddedCount() == 3;
        }

        static bool Test06(bool patched)
        {
            var obj = new GenericContainer<string>();
            obj.CallBaseAddDirectly("a");
            obj.CallBaseAddDirectly("b");
            return obj.Count == 2 && obj[0] == "a" && obj[1] == "b";
        }

        static bool TestGenericRefOut(bool patched)
        {
            var obj = new HotfixTestGenericMethods();
            var bounds = new TestVector3 { X = 1, Y = 2, Z = 3 };
            obj.Replace(ref bounds, out var previousBounds, new TestVector3 { X = 4, Y = 5, Z = 6 });

            double number = 1.5;
            obj.Replace(ref number, out var previousNumber, 3.5);

            string text = "original";
            obj.Replace(ref text, out var previousText, "replacement");

            return previousBounds.X == 1 && previousBounds.Y == 2 && previousBounds.Z == 3
                && bounds.X == (patched ? 4 : 1) && bounds.Y == (patched ? 5 : 2) && bounds.Z == (patched ? 6 : 3)
                && previousNumber == 1.5 && number == (patched ? 3.5 : 1.5)
                && previousText == "original" && text == (patched ? "replacement" : "original");
        }

        static bool TestUnchangedGenericConstructor(bool patched)
        {
            var pair = new UnchangedGenericValuePair<int, string>(42, "original");
            return pair.First == 42 && pair.Second == "original";
        }

        public static IEnumerable<ITestCase> GetTestCases()
        {
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(Test01)}", Test01);
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(Test02)}", Test02);
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(Test03)}", Test03);
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(Test04)}", Test04);
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(Test05)}", Test05);
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(Test06)}", Test06);
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(TestGenericRefOut)}", TestGenericRefOut);
            yield return new DelegateTestCase($"{nameof(HotfixTestGenericTestCases)}.{nameof(TestUnchangedGenericConstructor)}", TestUnchangedGenericConstructor);
        }
    }
}
