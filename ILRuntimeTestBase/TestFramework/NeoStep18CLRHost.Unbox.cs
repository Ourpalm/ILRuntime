using System;
#if ENABLE_NEO_MODE
using System.IO;
using System.Runtime.CompilerServices;
using Cecil = ILRuntime.Mono.Cecil;
using Cil = ILRuntime.Mono.Cecil.Cil;
#endif

namespace ILRuntimeTest.TestFramework
{
    public struct NeoStep182BoxedPayload
    {
        public int Number;

        public NeoStep182BoxedPayload(int number) => Number = number;

        public void Set(int number) => Number = number;
    }

    public static partial class NeoStep18CLRHost
    {
        public static void TestNullableUnboxInstructions()
        {
#if ENABLE_NEO_MODE
            using var module = Cecil.ModuleDefinition.CreateModule("NeoStep182Unbox", Cecil.ModuleKind.Dll);
            var tests = new Cecil.TypeDefinition("Tests", "Unbox",
                Cecil.TypeAttributes.Public | Cecil.TypeAttributes.Class, module.TypeSystem.Object);
            module.Types.Add(tests);
            var nullable = module.ImportReference(typeof(int?));
            var value = module.ImportReference(typeof(int?).GetMethod("get_Value"));

            Cecil.MethodDefinition Method(string name, Cecil.TypeReference result, params Cecil.TypeReference[] parameters)
            {
                var method = new Cecil.MethodDefinition(name, Cecil.MethodAttributes.Public | Cecil.MethodAttributes.Static, result);
                foreach (var parameter in parameters)
                    method.Parameters.Add(new Cecil.ParameterDefinition(parameter));
                tests.Methods.Add(method);
                method.Body.InitLocals = true;
                return method;
            }

            var readTwo = Method("ReadTwo", module.TypeSystem.Int32, module.TypeSystem.Object, module.TypeSystem.Object);
            readTwo.Body.Variables.Add(new Cil.VariableDefinition(module.TypeSystem.Int32));
            readTwo.Body.Variables.Add(new Cil.VariableDefinition(nullable));
            var il = readTwo.Body.GetILProcessor();
            il.Emit(Cil.OpCodes.Ldarg_0);
            il.Emit(Cil.OpCodes.Unbox, nullable);
            il.Emit(Cil.OpCodes.Ldarg_1);
            il.Emit(Cil.OpCodes.Unbox, nullable);
            il.Emit(Cil.OpCodes.Call, value);
            il.Emit(Cil.OpCodes.Stloc_0);
            il.Emit(Cil.OpCodes.Ldobj, nullable);
            il.Emit(Cil.OpCodes.Stloc_1);
            il.Emit(Cil.OpCodes.Ldloca, readTwo.Body.Variables[1]);
            il.Emit(Cil.OpCodes.Call, value);
            il.Emit(Cil.OpCodes.Ldc_I4, 10);
            il.Emit(Cil.OpCodes.Mul);
            il.Emit(Cil.OpCodes.Ldloc_0);
            il.Emit(Cil.OpCodes.Add);
            il.Emit(Cil.OpCodes.Ret);

            var copy = Method("Copy", module.TypeSystem.Int32, module.TypeSystem.Object);
            copy.Body.Variables.Add(new Cil.VariableDefinition(nullable));
            il = copy.Body.GetILProcessor();
            var loop = il.Create(Cil.OpCodes.Ldloca, copy.Body.Variables[0]);
            var read = il.Create(Cil.OpCodes.Ldloca, copy.Body.Variables[0]);
            il.Append(loop);
            il.Emit(Cil.OpCodes.Ldarg_0);
            il.Emit(Cil.OpCodes.Unbox, nullable);
            il.Emit(Cil.OpCodes.Cpobj, nullable);
            il.Emit(Cil.OpCodes.Ldloca, copy.Body.Variables[0]);
            il.Emit(Cil.OpCodes.Call, value);
            il.Emit(Cil.OpCodes.Brtrue, read);
            il.Emit(Cil.OpCodes.Ldc_I4_1);
            il.Emit(Cil.OpCodes.Box, module.TypeSystem.Int32);
            il.Emit(Cil.OpCodes.Starg, copy.Parameters[0]);
            il.Emit(Cil.OpCodes.Br, loop);
            il.Append(read);
            il.Emit(Cil.OpCodes.Call, value);
            il.Emit(Cil.OpCodes.Ret);

            var checkLayout = typeof(NeoStep18CLRHost).GetMethod(nameof(RequireNullableNativeLayout));
            var verifyLayout = Method("VerifyLayout", module.TypeSystem.Void);
            il = verifyLayout.Body.GetILProcessor();
            il.Emit(Cil.OpCodes.Ldc_I4_0);
            il.Emit(Cil.OpCodes.Ldc_I4, 255);
            il.Emit(Cil.OpCodes.Newobj, module.ImportReference(typeof(byte?).GetConstructor(new[] { typeof(byte) })));
            il.Emit(Cil.OpCodes.Ldc_I8, 0x1122334455667788L);
            il.Emit(Cil.OpCodes.Newobj, module.ImportReference(typeof(long?).GetConstructor(new[] { typeof(long) })));
            il.Emit(Cil.OpCodes.Call, module.ImportReference(checkLayout));
            il.Emit(Cil.OpCodes.Ret);

            using var bytes = new MemoryStream();
            module.Write(bytes);
            bytes.Position = 0;
            var app = new ILRuntime.Runtime.Enviorment.AppDomain(ILRuntime.Runtime.ILRuntimeJITFlags.JITNeo);
            try
            {
                NeoFixture.Load(app, bytes);
                unsafe
                {
                    app.RegisterCLRMethodRedirectionNeo(checkLayout, (intp, frame, refs, method, newobj, result, root) =>
                    {
                        if (((long)frame & 7) != 0 || Unsafe.Read<byte?>(frame + 4) != 255 ||
                            Unsafe.Read<long?>(frame + 8) != 0x1122334455667788L)
                            throw new InvalidOperationException("Neo Nullable call argument layout cannot be read as CLR values.");
                    });
                }
                app.Invoke(tests.FullName, verifyLayout.Name, null);
                if (!Equals(12, app.Invoke(tests.FullName, readTwo.Name, null, 1, 2)) ||
                    !Equals(1, app.Invoke(tests.FullName, copy.Name, null, 0)))
                    throw new InvalidOperationException("Neo Nullable unbox read or cpobj source failed.");
            }
            finally
            {
                app.Dispose();
            }
#endif
        }

        public static void RequireNullableNativeLayout(int padding, byte? narrow, long? wide)
        {
            throw new InvalidOperationException("Expected the Neo layout test redirection.");
        }
    }
}
