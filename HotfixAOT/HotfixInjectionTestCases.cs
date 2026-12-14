using ILRuntime.Runtime;
using ILRuntime.Runtime.Intepreter;
using System;
using System.Collections.Generic;

namespace HotfixAOT
{
    [ILRuntimePatch]
    public class PartialGenericPatch<T>
    {
        public readonly T Value;
        public static int Counter;

        public PartialGenericPatch(T value)
        {
            Value = value;
        }

        public T ReadOriginal() => Value;

        public int Describe<TArgument>()
        {
#if PATCHED
            if (typeof(T) == typeof(int))
            {
                if (typeof(TArgument) == typeof(int))
                    return 11;
                return 12;
            }
            if (typeof(TArgument) == typeof(int))
                return 21;
            return 22;
#else
            return typeof(TArgument) == typeof(int) ? 1 : 2;
#endif
        }

        public static int IncrementCounter(int step)
        {
#if PATCHED
            Counter += step * 2;
#else
            Counter += step;
#endif
            return Counter;
        }
    }

    [ILRuntimePatch]
    public class InjectedConstructorBase<T>
    {
        public int BaseCalls;
        public T Value;

        public InjectedConstructorBase(T value)
        {
            BaseCalls++;
            Value = value;
        }
    }

    [ILRuntimePatch]
    public class InjectedConstructorDerived<T> : InjectedConstructorBase<T>
    {
        public int DerivedCalls;
        public int ChainedCalls;
        public int Result;
#if PATCHED
        private int extra;
#endif

        public InjectedConstructorDerived(T value) : this(value, 4)
        {
            ChainedCalls++;
        }

        public InjectedConstructorDerived(T value, int number) : base(value)
        {
            DerivedCalls++;
#if PATCHED
            extra += number;
            Result = 10 + extra;
#else
            Result = number;
#endif
        }
    }

    public class InjectionOverrideBase
    {
        public virtual int Read(bool fail) => 1;
    }

    [ILRuntimePatch]
    public class InjectionOverride : InjectionOverrideBase
    {
        public override int Read(bool fail)
        {
            if (fail)
                throw new InvalidOperationException("override");
#if PATCHED
            return 3;
#else
            return 2;
#endif
        }
    }

    public static class HotfixInjectionTestCases
    {
        static bool TestPartialGenericPatch(bool patched)
        {
            var number = new PartialGenericPatch<int>(42);
            var text = new PartialGenericPatch<string>("original");
            return number.ReadOriginal() == 42 && text.ReadOriginal() == "original"
                && number.Describe<string>() == (patched ? 12 : 2);
        }

        static bool TestGenericMethodCache(bool patched)
        {
            var number = new PartialGenericPatch<int>(42);
            var text = new PartialGenericPatch<string>("original");
            return number.Describe<string>() == (patched ? 12 : 2)
                && text.Describe<string>() == (patched ? 22 : 2)
                && number.Describe<int>() == (patched ? 11 : 1)
                && number.Describe<string>() == (patched ? 12 : 2)
                && text.Describe<string>() == (patched ? 22 : 2);
        }

        static bool TestGenericStaticFields(bool patched)
        {
            PartialGenericPatch<int>.Counter = 10;
            PartialGenericPatch<string>.Counter = 20;
            try
            {
                return PartialGenericPatch<int>.IncrementCounter(2) == (patched ? 14 : 12)
                    && PartialGenericPatch<string>.IncrementCounter(3) == (patched ? 26 : 23)
                    && PartialGenericPatch<int>.Counter == (patched ? 14 : 12)
                    && PartialGenericPatch<string>.Counter == (patched ? 26 : 23);
            }
            finally
            {
                PartialGenericPatch<int>.Counter = 0;
                PartialGenericPatch<string>.Counter = 0;
            }
        }

        static bool TestGenericDerivedConstructor(bool patched)
        {
            var direct = new InjectedConstructorDerived<int>(42, 7);
            var chained = new InjectedConstructorDerived<string>("value");
            return direct.BaseCalls == 1 && direct.DerivedCalls == 1 && direct.ChainedCalls == 0
                && direct.Value == 42 && direct.Result == (patched ? 17 : 7)
                && chained.BaseCalls == 1 && chained.DerivedCalls == 1 && chained.ChainedCalls == 1
                && chained.Value == "value" && chained.Result == (patched ? 14 : 4);
        }

        static bool TestOverrideAfterException(bool patched)
        {
            InjectionOverrideBase target = new InjectionOverride();
            try
            {
                target.Read(true);
                return false;
            }
            catch (Exception ex) when ((ex is ILRuntimeException interpreted ? interpreted.GetInnerException() : ex)
                is InvalidOperationException failure && failure.Message == "override")
            {
                return target.Read(false) == (patched ? 3 : 2);
            }
        }

        public static IEnumerable<ITestCase> GetTestCases()
        {
            yield return new DelegateTestCase($"{nameof(HotfixInjectionTestCases)}.{nameof(TestPartialGenericPatch)}", TestPartialGenericPatch);
            yield return new DelegateTestCase($"{nameof(HotfixInjectionTestCases)}.{nameof(TestGenericMethodCache)}", TestGenericMethodCache);
            yield return new DelegateTestCase($"{nameof(HotfixInjectionTestCases)}.{nameof(TestGenericStaticFields)}", TestGenericStaticFields);
            yield return new DelegateTestCase($"{nameof(HotfixInjectionTestCases)}.{nameof(TestGenericDerivedConstructor)}", TestGenericDerivedConstructor);
            yield return new DelegateTestCase($"{nameof(HotfixInjectionTestCases)}.{nameof(TestOverrideAfterException)}", TestOverrideAfterException);
        }
    }
}
