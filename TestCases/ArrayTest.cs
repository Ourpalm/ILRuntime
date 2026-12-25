using ILRuntimeTest;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TestCases
{
    public class ArrayTest
    {
        public int val = 123;
        struct Attack
        {
            public int Id;
            public int[] Segments;
            public Action Callback;
        }

        sealed class Signal<T>
        {
            public Action<T> Handler;
            Action<T> GetHandler() => Handler;
            public void Invoke(T arg) => GetHandler()?.Invoke(arg);
        }

        void Receive(Attack attack)
        {
            if (attack.Id != 17 || attack.Segments.Length != 2 || attack.Callback == null)
                throw new Exception("Delegate lost struct fields");
            attack.Callback();
        }

        public static void GenericStructDelegate()
        {
            var receiver = new ArrayTest();
            var signal = new Signal<Attack> { Handler = receiver.Receive };
            bool called = false;
            signal.Invoke(new Attack { Id = 17, Segments = new int[2], Callback = () => called = true });
            if (!called) throw new Exception("Delegate callback missing");
        }


        static void StoreElement<T>(T[] array, int index, T value) => array[index] = value;
        static T LoadElement<T>(T[] array, int index) => array[index];
        static void StoreType(ref Type element, Type value) => element = value;

        enum Effect { None, Damage, Heal }

        public static void EnumArrayInGenericList()
        {
            var effects = new Effect[2];
            effects[0] = Effect.Damage;
            StoreElement(effects, 1, Effect.Heal);
            var list = new List<Effect[]> { effects, new Effect[0] };
            if (list[0][0] != Effect.Damage || LoadElement(list[0], 1) != Effect.Heal || list[1].Length != 0)
                throw new Exception("Enum array round trip failed");
        }

#if !ENABLE_NEO_MODE
        [ILRuntimeTest(IsToDo = true)]
#endif
        public static void ClrTypeArrayIdentity()
        {
            var types = new Type[] { typeof(string), null, null, typeof(ArrayTest) };
            StoreElement(types, 1, typeof(string));
            StoreType(ref types[2], typeof(string));
            var native = Type.GetTypeArray(new object[] { "sample" })[0];
            for (int i = 0; i < 3; i++)
                if ((object)types[i] != (object)native)
                    throw new Exception("CLR type identity lost at array index " + i);
            if ((object)types[3] != (object)typeof(ArrayTest))
                throw new Exception("Interpreted type identity lost");
        }

        public static void ArrayTest01()
        {
            var a = new int[0][];  //Assets/ILRuntime/Generated/System_Int32_Binding_Array.cs(26,78): error CS0178: Invalid rank specifier, expecting `,' or `]'
            var b = new int[0][][]; //Assets/ILRuntime/Generated/System_Int32[]_Binding_Array.cs

        }

        public static void ArrayTest02()
        {
            int[] aa = new int[] { 1, 2, 3, 4, 5 };

            uint index = 2;
            int i = 10;
            aa[index] = 20;
            i = aa[index];
            Console.WriteLine("i {0}", i);
        }

        public static void ArrayTest03()
        {
            double[] propValueArr = new double[] { 0.5, 0.5 };
            Console.WriteLine("{0} ", propValueArr[0]);
            //ArrayTest03Sub(propValueArr, 1, new ArrayTest03Cls(), 14);
        }
        public static void ArrayTestLong()
        {
            double[] propValueArr = new double[2];
            propValueArr[0] = 0.5;
            propValueArr[1] = 0.5;
            Console.WriteLine("{0} ", propValueArr[0]);
        }

        class ArrayTest03Cls
        {
            public float[] levelParam = new float[] { 0.5f, 0.5f };
        }

        static void ArrayTest03Sub(double[] propValurArr, int i, ArrayTest03Cls conf, int skillLevel)
        {
            propValurArr[i] += conf.levelParam[i] * (skillLevel - 1);
            Console.WriteLine("{0} buff0 {1} {2} {3} {4} {5} {6}", 61901, skillLevel, 0, 0, propValurArr[i], conf.levelParam[i], conf.levelParam[i] * (skillLevel - 1));
        }


        public static void ArrayTest04()
        {
            var t = typeof(ArrayTest);
            var arr = Array.CreateInstance(t, 10);
            for (int i = 0; i < 10; i++)
            {
                arr.SetValue(Activator.CreateInstance(t), i);
            }

            Console.WriteLine(arr.Length);

            ArrayTest[] arr2 = arr as ArrayTest[];
            for (int i = 0; i < 10; i++)
            {
                Console.WriteLine(arr2[i].val);
            }
        }

        public static void ArrayTest05()
        {
            ILRuntimeTest.TestFramework.TestVector3[] arr = new ILRuntimeTest.TestFramework.TestVector3[] { ILRuntimeTest.TestFramework.TestVector3.One, ILRuntimeTest.TestFramework.TestVector3.One2 };
            Console.WriteLine(arr[0].ToString());
        }

        public static void ArrayTest06()
        {
            int[,,] pos = new int[,,] { { { 1, 2, 3 }, { 3, 4, 5 } }, { { 1, 3, 3 }, { 2, 3, 4 } } };

            Console.WriteLine(pos[0, 1, 1]);
        }

#if !ENABLE_NEO_MODE
        [ILRuntimeTest(IsToDo = true)]
#endif
        public static void ArrayTest07()
        {
            int[,] a = new int[2, 3];
            a[0, 0] = 1;
            if (a[0, 0].ToString() != "1") throw new Exception("Multidimensional array receiver");
        }

        public static void ArrayTest08()
        {
            GenericArrayTest<ArrayTest> cls = new ArrayTest.GenericArrayTest<ArrayTest>();
            cls.Init();
            Console.WriteLine(cls.arr.Length);
            if (cls.arr.Length != 10)
                throw new Exception();
        }

        public static void ArrayBindTest()
        {
            ILRuntimeTest.TestFramework.TestClass4 cls = new ILRuntimeTest.TestFramework.TestClass4();
            cls.TestArrayOut(out var arr);
            Console.WriteLine(arr.Length);
        }

        static int[] sa = new int[] { 1, 2, 3, 4, 5 };
        public static void ArrayTest09()
        {
            uint index = 2;
            int i = sa[index]; 
            Console.WriteLine(i);
        }

        public static void ArrayTest10()
        {
            int[] aa = new int[] { 1, 2, 3, 4, 5 };
            int index = 2;
            int i = aa[index];
            Console.WriteLine(i);
        }
        public static void ArrayTest11()
        {
            ushort[] aa = new ushort[] { 1, 2, 65535, 4, 5 };
            uint index = 2;
            ushort i = aa[index]; 
            Console.WriteLine(i);
        }
        public static void ArrayTest12()
        {
            long[] aa = new long[3] { -1, 54 , 43742424878678 };
            uint index = 2;
            long i = aa[index]; 
            Console.WriteLine(i);
        }
        public static void ArrayTest13()
        {
            byte[] aa = new byte[] { 7, 16, 32 };
            uint index = 2;
            byte i = aa[index]; 
            Console.WriteLine(i);
        }
        public static void ArrayTest14()
        {
            char[] aa = new char[] {'a', 'b', 'c', 'd'}; //data is error ; ldtoken
            uint index = 2;
            char i = aa[index]; //元数据
            Console.WriteLine(i);
        }
        public static void ArrayTest15()
        {
            float[] aa = new float[] { 1.5f, float.MaxValue, 10.0f, 0.54587122115f };
            uint index = 3;
            float i = aa[index];
            Console.WriteLine(i);
        }
        public static void ArrayTest16()
        {
            double[] aa = new double[] { 1.5f, float.MaxValue, 10.0f, 0.54587122115f };
            uint index = 3;
            double i = aa[index];
            Console.WriteLine(i);
		}
		
        class GenericArrayTest<T>
        {
            public T[][] arr;
            public void Init()
            {
                arr = new T[10][];
                for(int i = 0; i < 10; i++)
                {
                    arr[i] = new T[20];
                }
            }
        }

        public static void ArrayTest17() //error
        {
            TestGenericDelegate<bool>[] array = new TestGenericDelegate<bool>[] { Callback1, Callback2, Callback3 };
            foreach (var item in array)
            {
                item?.Invoke(true);
            }
        }
        public delegate void TestGenericDelegate<T>(T t);
        static void Callback1(bool b)
        {
            Console.WriteLine("Callback1");
        }
        static void Callback2(bool b)
        {
            Console.WriteLine("Callback2");
        }
        static void Callback3(bool b)
        {
            Console.WriteLine("Callback3");
        }
    }
}
