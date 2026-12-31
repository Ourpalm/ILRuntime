using System;
using System.Collections.Generic;
using System.IO;
using Cecil = ILRuntime.Mono.Cecil;
using Cil = ILRuntime.Mono.Cecil.Cil;

namespace ILRuntimeTest.TestFramework
{
    public static partial class NeoStep18CLRHost
    {
        public struct NativePair
        {
            public int Tag;
            public IntPtr Signed;
            public UIntPtr Unsigned;
        }

        public struct NativeEnvelope
        {
            public uint Header;
            public NativePair Pair;
        }

        public static NativeEnvelope CheckNativeEnvelope(NativeEnvelope value)
        {
            if (value.Header != 19 || value.Pair.Tag != 23 ||
                value.Pair.Signed.ToInt64() != -7 || value.Pair.Unsigned.ToUInt64() != 0x80000001UL)
                throw new Exception("VM to CLR native integer layout");
            value.Pair.Signed = new IntPtr(-11);
            value.Pair.Unsigned = new UIntPtr(uint.MaxValue);
            return value;
        }

        public static unsafe void RegisterArrayTupleConstructor()
        {
#if ENABLE_NEO_MODE
            var ctor = typeof(ValueTuple<TestClass3Adaptor.Adaptor[], int>).GetConstructor(new[] { typeof(TestClass3Adaptor.Adaptor[]), typeof(int) });
            TestBase.TestSession.LastSession.Appdomain.RegisterCLRMethodRedirectionNeo(ctor, (intp, frame, refs, method, isNewObj, destination, refBase) =>
            {
                int primitive = 4, reference = 0;
                var items = intp.ReadNeoConstructorArgument<TestClass3Adaptor.Adaptor[]>(method, 0, frame, refs, refBase, ref primitive, ref reference);
                int count = intp.ReadNeoConstructorArgument<int>(method, 1, frame, refs, refBase, ref primitive, ref reference);
                intp.WriteNeoConstructorResult(method, destination, refs, refBase, (items, count));
            });
#endif
        }

        public static unsafe void RegisterTupleConstructor()
        {
#if ENABLE_NEO_MODE
            var ctor = typeof(ValueTuple<TestClass3, int>).GetConstructor(new[] { typeof(TestClass3), typeof(int) });
            TestBase.TestSession.LastSession.Appdomain.RegisterCLRMethodRedirectionNeo(ctor, (intp, frame, refs, method, isNewObj, destination, refBase) =>
            {
                int primitive = 4, reference = 0;
                var item = intp.ReadNeoConstructorArgument<TestClass3>(method, 0, frame, refs, refBase, ref primitive, ref reference);
                int number = intp.ReadNeoConstructorArgument<int>(method, 1, frame, refs, refBase, ref primitive, ref reference);
                intp.WriteNeoConstructorResult(method, destination, refs, refBase, new ValueTuple<TestClass3, int>(item, number));
            });
#endif
        }

        public static int? EchoNullableInt(int? value) => value;

        public static int[,] BoundedMatrix() =>
            (int[,])Array.CreateInstance(typeof(int), new[] { 2, 2 }, new[] { -1, 3 });

        public static int?[,] NullableMatrix(int?[,] matrix)
        {
            if (matrix[1, 0] != 19) throw new InvalidOperationException("Lost nullable matrix element.");
            matrix[0, 1] = 23;
            return matrix;
        }

        public static int[,] CheckMatrix(int[,] values)
        {
            if (values[-1, 4] != 13) throw new InvalidOperationException("Matrix writeback failed.");
            values[0, 3] = 7;
            return values;
        }

        public static int?[] UpdateNullableItems(int?[] values)
        {
            if (values[1] != 42) throw new InvalidOperationException("Lost array write.");
            values[1] = 17;
            return values;
        }

        public static int SumSequence(IEnumerable<int> values, IEnumerable<int> same)
        {
            if (!ReferenceEquals(values, same)) throw new InvalidOperationException("Duplicate iterator bridge.");
            int total = 0;
            foreach (int item in values) total += item;
            return total;
        }

        public static void CheckSequenceBridge(System.Collections.IEnumerable values, object expected)
        {
            if (!(values is IEnumerable<ILRuntime.Runtime.Intepreter.ILTypeInstance> typed))
                throw new InvalidOperationException("Lost the hotfix element type.");
            using (var cursor = typed.GetEnumerator())
            {
                if (!cursor.MoveNext() || !ReferenceEquals(cursor.Current, expected) || cursor.MoveNext())
                    throw new InvalidOperationException("Lost the hotfix element identity.");
            }
        }

        public static void CheckStringBridge(IEnumerable<object> values, IEnumerable<string> same)
        {
            if (!ReferenceEquals(values, same)) throw new InvalidOperationException("Lost the covariant bridge.");
            using (var cursor = same.GetEnumerator())
                if (!cursor.MoveNext() || cursor.Current != "one") throw new InvalidOperationException("Lost string.");
        }

        public static void CheckDecimalBridge(IEnumerable<decimal> values)
        {
            using (var cursor = values.GetEnumerator())
                if (!cursor.MoveNext() || cursor.Current != 12.5m) throw new InvalidOperationException("Lost decimal.");
        }

        public static NeoStep18Payload? EchoNullableStruct(NeoStep18Payload? value) => value;

        public static void UnsupportedNullableRef(ref int? value) => value = null;

        public static List<int?> EchoNullableList(List<int?> value) => value;

        public static T EchoGeneric<T>(T value) => value;

        public static Func<int, long?> NullableCallback() => value => value < 0 ? (long?)null : value;

        public static void CheckNullableRejections()
        {
#if ENABLE_NEO_MODE
            var app = TestBase.TestSession.LastSession.Appdomain;
            var type = app.GetType("TestCases.NeoStep181Test");
            CheckNullableRejection(app, type, "CreateUnmappableNullableArray", "array");
            CheckNullableRejection(app, type, "InvokeNullableRef", "ref/out");
            CheckNullableRejection(app, type, "MakeUnmappableGeneric", "generic");
#endif
        }

#if ENABLE_NEO_MODE
        static void CheckNullableRejection(ILRuntime.Runtime.Enviorment.AppDomain app, ILRuntime.CLR.TypeSystem.IType type,
            string method, string scenario)
        {
            try
            {
                app.Invoke(type.GetMethod(method, 0), null);
            }
            catch (NotSupportedException ex) when (ex.Message.Contains("Nullable") && ex.Message.Contains(scenario))
            {
                return;
            }
            throw new InvalidOperationException("Expected a Nullable diagnostic for " + method);
        }
#endif

        public static void CheckNullableHostInvocation(NeoStep18Payload payload)
        {
#if ENABLE_NEO_MODE
            var app = TestBase.TestSession.LastSession.Appdomain;
            const string testType = "TestCases.NeoStep181Test";
            var type = app.GetType(typeof(int?));
            var interpretedPayload = app.GetType(testType + "/Payload");
            var interpretedNullable = app.GetType("System.Nullable`1<" + interpretedPayload.FullName + ">");
            var reflection = type.ReflectionType as ILRuntime.Reflection.ILRuntimeWrapperType;
            if (!(type is ILRuntime.CLR.TypeSystem.CLRType) ||
                !ReferenceEquals(type, app.GetType("System.Nullable`1<System.Int32>")) ||
                reflection == null || !ReferenceEquals(type, reflection.CLRType) ||
                !ReferenceEquals(type, app.GetType(reflection)) ||
                !ReferenceEquals(reflection, reflection.RealType) ||
                reflection.GetGenericTypeDefinition() != typeof(Nullable<>) ||
                !ReferenceEquals(reflection, reflection.MakeByRefType().GetElementType()) ||
                !ReferenceEquals(interpretedNullable, app.GetType(interpretedNullable.ReflectionType)) ||
                !ReferenceEquals(interpretedNullable.ReflectionType.GetGenericArguments()[0], interpretedPayload.ReflectionType) ||
                interpretedNullable.ReflectionType.IsAssignableFrom(typeof(ILRuntime.Runtime.Intepreter.ILTypeInstance)) ||
                !ReferenceEquals(type.MakeByRefType(), app.GetType(typeof(int?).MakeByRefType())) ||
                !(type.GetMethod("get_HasValue", 0) is ILRuntime.CLR.Method.CLRMethod method) ||
                !ReferenceEquals(method.DeclearingType, type) ||
                !(interpretedNullable is ILRuntime.CLR.TypeSystem.CLRType) ||
                !ReferenceEquals(interpretedNullable.GenericArguments[0].Value, interpretedPayload))
                throw new InvalidOperationException("Neo Nullable must resolve to the canonical CLRType and CLRMethod.");
            if (!Equals(0, app.Invoke(testType, "ReturnHostInt", null, 0)) ||
                app.Invoke(testType, "ReturnHostInt", null, new object[] { null }) != null ||
                !(app.Invoke(testType, "ReturnHostStruct", null, payload) is NeoStep18Payload result) ||
                result.Number != payload.Number || result.Text != payload.Text ||
                app.Invoke(testType, "ReturnHostStruct", null, new object[] { null }) != null)
                throw new InvalidOperationException("Neo nullable AppDomain.Invoke round trip failed.");
#endif
        }

        public static void TestRepeatedIlConstruction()
        {
#if ENABLE_NEO_MODE
            // The second call returns without storing any field, so only newobj can clear the scratch.
            using (var module = Cecil.ModuleDefinition.CreateModule("NeoStep18Scratch", Cecil.ModuleKind.Dll))
            using (var bytes = new MemoryStream())
            {
                var value = new Cecil.TypeDefinition("Tests", "Scratch",
                    Cecil.TypeAttributes.Public | Cecil.TypeAttributes.Sealed | Cecil.TypeAttributes.SequentialLayout,
                    module.ImportReference(typeof(ValueType)));
                module.Types.Add(value);
                var number = new Cecil.FieldDefinition("Number", Cecil.FieldAttributes.Public, module.TypeSystem.Int32);
                var text = new Cecil.FieldDefinition("Text", Cecil.FieldAttributes.Public, module.TypeSystem.String);
                value.Fields.Add(number);
                value.Fields.Add(text);

                var constructor = new Cecil.MethodDefinition(".ctor",
                    Cecil.MethodAttributes.Public | Cecil.MethodAttributes.SpecialName | Cecil.MethodAttributes.RTSpecialName,
                    module.TypeSystem.Void);
                constructor.Parameters.Add(new Cecil.ParameterDefinition("initialize", Cecil.ParameterAttributes.None, module.TypeSystem.Boolean));
                value.Methods.Add(constructor);
                var il = constructor.Body.GetILProcessor();
                var end = il.Create(Cil.OpCodes.Ret);
                il.Emit(Cil.OpCodes.Ldarg_1);
                il.Emit(Cil.OpCodes.Brfalse, end);
                il.Emit(Cil.OpCodes.Ldarg_0);
                il.Emit(Cil.OpCodes.Ldc_I4, 42);
                il.Emit(Cil.OpCodes.Stfld, number);
                il.Emit(Cil.OpCodes.Ldarg_0);
                il.Emit(Cil.OpCodes.Ldstr, "initialized");
                il.Emit(Cil.OpCodes.Stfld, text);
                il.Append(end);

                var run = new Cecil.MethodDefinition("Run", Cecil.MethodAttributes.Public | Cecil.MethodAttributes.Static,
                    module.TypeSystem.Boolean);
                value.Methods.Add(run);
                run.Body.InitLocals = true;
                run.Body.Variables.Add(new Cil.VariableDefinition(module.TypeSystem.Boolean));
                var result = new Cil.VariableDefinition(value);
                run.Body.Variables.Add(result);
                il = run.Body.GetILProcessor();
                var construct = il.Create(Cil.OpCodes.Ldloc_0);
                var verify = il.Create(Cil.OpCodes.Ldloca, result);
                var fail = il.Create(Cil.OpCodes.Ldc_I4_0);
                il.Emit(Cil.OpCodes.Ldc_I4_1);
                il.Emit(Cil.OpCodes.Stloc_0);
                il.Append(construct);
                il.Emit(Cil.OpCodes.Newobj, constructor);
                il.Emit(Cil.OpCodes.Stloc_1);
                il.Emit(Cil.OpCodes.Ldloc_0);
                il.Emit(Cil.OpCodes.Brfalse, verify);
                il.Emit(Cil.OpCodes.Ldc_I4_0);
                il.Emit(Cil.OpCodes.Stloc_0);
                il.Emit(Cil.OpCodes.Br, construct);
                il.Append(verify);
                il.Emit(Cil.OpCodes.Ldfld, number);
                il.Emit(Cil.OpCodes.Brtrue, fail);
                il.Emit(Cil.OpCodes.Ldloca, result);
                il.Emit(Cil.OpCodes.Ldfld, text);
                il.Emit(Cil.OpCodes.Ldnull);
                il.Emit(Cil.OpCodes.Ceq);
                il.Emit(Cil.OpCodes.Ret);
                il.Append(fail);
                il.Emit(Cil.OpCodes.Ret);

                module.Write(bytes);
                bytes.Position = 0;
                var app = NeoFixture.CreateDomain();
                try
                {
                    NeoFixture.Load(app, bytes);
                    if (!Equals(true, app.Invoke(value.FullName, run.Name, null, Array.Empty<object>())))
                        throw new InvalidOperationException("Step 18 IL constructor scratch was not cleared.");
                }
                finally
                {
                    app.Dispose();
                }
            }
#endif
        }
    }

    public struct NeoStep18Payload
    {
        public int Number;
        public string Text;
    }

    public struct NeoStep18ClrValue
    {
        public NeoStep18Payload Payload;

        public NeoStep18ClrValue(string prefix, NeoStep18Payload payload, ref int count)
        {
            count += payload.Number;
            Payload.Number = count;
            Payload.Text = prefix + payload.Text;
        }
    }

    public struct NeoStep18RedirectedValue
    {
        public int Number;
        public string Text;

        public NeoStep18RedirectedValue(int number, string text, Exception failure)
        {
            Number = number;
            Text = text;
            if (failure != null)
                throw failure;
        }

        public static unsafe void Register(ILRuntime.Runtime.Enviorment.AppDomain app)
        {
#if ENABLE_NEO_MODE
            var constructor = typeof(NeoStep18RedirectedValue).GetConstructor(new[] { typeof(int), typeof(string), typeof(Exception) });
            app.RegisterCLRMethodRedirectionNeo(constructor, (intp, frame, refs, method, isNewObj, destination, refBase) =>
            {
                if (!isNewObj || *(int*)destination != 0 || refs[refBase] != null)
                    throw new InvalidOperationException("Step 18 constructor scratch was not cleared.");

                int primitive = 4;
                int reference = 0;
                int number = intp.ReadNeoConstructorArgument<int>(method, 0, frame, refs, refBase, ref primitive, ref reference);
                string text = intp.ReadNeoConstructorArgument<string>(method, 1, frame, refs, refBase, ref primitive, ref reference);
                Exception failure = intp.ReadNeoConstructorArgument<Exception>(method, 2, frame, refs, refBase, ref primitive, ref reference);
                var result = new NeoStep18RedirectedValue(number, text, null);
                intp.WriteNeoConstructorResult(method, destination, refs, refBase, result);
                if (failure != null)
                    throw failure;
            });
#endif
        }
    }
}
