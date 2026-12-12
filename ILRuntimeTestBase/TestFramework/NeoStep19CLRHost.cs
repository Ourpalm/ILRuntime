using System;
using System.IO;
using System.Reflection;
using AppDomain = ILRuntime.Runtime.Enviorment.AppDomain;
using Cecil = ILRuntime.Mono.Cecil;
using Cil = ILRuntime.Mono.Cecil.Cil;

namespace ILRuntimeTest.TestFramework
{
    public static class NeoStep19CLRHost
    {
        private static int trace;
        public static void Fail(int line) => throw new Exception($"Step 19 delegate assertion failed at line {line}");
        public static void Reset() => trace = 0;
        public static void Record(int value) => trace = trace * 10 + value;
        public static void Mark() => Record(3);
        public static int Trace() => trace;
        public static int Call(Func<int, int> callback, int argument) => callback(argument);

        public static void CheckMethodTokens(AppDomain domain)
        {
            using (var module = Cecil.ModuleDefinition.CreateModule("NeoStep19Tokens", Cecil.ModuleKind.Dll))
            using (var bytes = new MemoryStream())
            {
                var container = new Cecil.TypeDefinition("Tests", "MethodTokens", Cecil.TypeAttributes.Public,
                    module.TypeSystem.Object);
                module.Types.Add(container);
                var genericOwner = new Cecil.TypeDefinition("Tests", "Owner`1", Cecil.TypeAttributes.Public,
                    module.TypeSystem.Object);
                genericOwner.GenericParameters.Add(new Cecil.GenericParameter("T", genericOwner));
                module.Types.Add(genericOwner);

                var target = new Cecil.MethodDefinition("Target", Cecil.MethodAttributes.Static | Cecil.MethodAttributes.Public,
                    module.TypeSystem.Int32);
                genericOwner.Methods.Add(target);
                var body = target.Body.GetILProcessor();
                body.Emit(Cil.OpCodes.Ldc_I4, 42);
                body.Emit(Cil.OpCodes.Ret);
                var closedOwner = new Cecil.GenericInstanceType(genericOwner);
                closedOwner.GenericArguments.Add(module.TypeSystem.Int32);
                var closedTarget = new Cecil.MethodReference(target.Name, target.ReturnType, closedOwner) { HasThis = false };
                EmitTokenReader(module, container, "GenericIL", closedTarget, closedOwner);
                EmitTokenReader(module, container, "CLR", module.ImportReference(typeof(Math).GetMethod("Abs", new[] { typeof(int) })), null);
                EmitTokenReader(module, container, "CreateAndCall", closedTarget, closedOwner, true);

                module.Write(bytes);
                bytes.Position = 0;
                domain.LoadAssembly(bytes);
                var il = (MethodInfo)domain.Invoke(container.FullName, "GenericIL", null);
                var clr = (MethodInfo)domain.Invoke(container.FullName, "CLR", null);
                if ((int)il.Invoke(null, null) != 42 || (int)clr.Invoke(null, new object[] { -42 }) != 42 ||
                    (int)domain.Invoke(container.FullName, "CreateAndCall", null) != 42)
                    throw new Exception("Step 19 method token resolved the wrong method");
            }
        }

        private static void EmitTokenReader(Cecil.ModuleDefinition module, Cecil.TypeDefinition container,
            string name, Cecil.MethodReference target, Cecil.TypeReference owner, bool invoke = false)
        {
            var reader = new Cecil.MethodDefinition(name, Cecil.MethodAttributes.Static | Cecil.MethodAttributes.Public,
                invoke ? module.TypeSystem.Int32 : module.ImportReference(typeof(MethodBase)));
            container.Methods.Add(reader);
            var il = reader.Body.GetILProcessor();
            il.Emit(Cil.OpCodes.Ldtoken, target);
            if (owner != null)
                il.Emit(Cil.OpCodes.Ldtoken, owner);
            var parameters = owner == null ? new[] { typeof(RuntimeMethodHandle) } :
                new[] { typeof(RuntimeMethodHandle), typeof(RuntimeTypeHandle) };
            il.Emit(Cil.OpCodes.Call, module.ImportReference(typeof(MethodBase).GetMethod("GetMethodFromHandle", parameters)));
            if (invoke)
            {
                il.Emit(Cil.OpCodes.Castclass, module.ImportReference(typeof(MethodInfo)));
                il.Emit(Cil.OpCodes.Ldtoken, module.ImportReference(typeof(Func<int>)));
                il.Emit(Cil.OpCodes.Call, module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle")));
                il.Emit(Cil.OpCodes.Callvirt, module.ImportReference(typeof(MethodInfo).GetMethod("CreateDelegate", new[] { typeof(Type) })));
                il.Emit(Cil.OpCodes.Castclass, module.ImportReference(typeof(Func<int>)));
                il.Emit(Cil.OpCodes.Callvirt, module.ImportReference(typeof(Func<int>).GetMethod("Invoke")));
            }
            il.Emit(Cil.OpCodes.Ret);
        }
    }
}
