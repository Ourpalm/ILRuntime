using System;
using System.IO;
using System.Reflection;
using ILRuntime.Runtime.Intepreter;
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

        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        public static object UnsubscribeFirst(object first, object second)
        {
#if !ENABLE_NEO_MODE
            // Legacy reflection passes the native Action backed by the adapter.
            first = ((Action)first).Target;
            second = ((Action)second).Target;
#endif
            // SafeDelegate retains the original handle when cloning the first subscriber.
            var handle = (IDelegateAdapter)first;
            var head = handle.Clone();
            head.Combine(((IDelegateAdapter)second).Clone());
            if (head.Equals((object)handle))
                throw new Exception("Different invocation lists compared equal");
            if (head.Equals(handle))
                head = head.Next;
            else
                head.Remove(handle);
            return head;
        }
        // CheckDelegateReuse inspects CLRMethod's reflection argument cache.
        [ILRuntime.Runtime.CLRBinding.SkipCLRBindingGeneration]
        public static int Call(Func<int, int> callback, int argument) => callback(argument);

        public static void CallByRef(Func<int, int> callback, ref int value, out int result)
        {
            result = callback(value);
            value += result;
        }

        public static void CheckDelegateReuse(AppDomain domain)
        {
#if ENABLE_NEO_MODE
            var interpreter = new ILRuntime.Runtime.Intepreter.ILIntepreter(domain);
            var target = (ILRuntime.CLR.Method.ILMethod)domain.LoadedTypes["TestCases.NeoStep19Test"]
                .GetMethod("ReuseTarget", 1);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var call = domain.GetType(typeof(NeoStep19CLRHost)).GetMethod(nameof(Call), 2);
            var cache = call.GetType().GetField("invocationParam", fields);
            object[] previous = null;
            var stack = interpreter.GetType().GetProperty("Stack", fields).GetValue(interpreter);
            using ((IDisposable)stack)
            {
                for (int i = 0; i < 8; i++)
                {
                    try
                    {
                        object result = interpreter.Run(target, null, new object[] { i });
                        if (i % 2 == 0 || (int)result != i * 10 + 2)
                            throw new Exception("Incorrect result after delegate reentry");
                    }
                    catch (ILRuntime.Runtime.Intepreter.ILRuntimeException e)
                        when (i % 2 == 0 && e.Message == "callback failure")
                    {
                        // The delegate and its caller each cross an interpreter boundary.
                        if (!(e.GetInnerException() is ILRuntime.Runtime.Intepreter.ILRuntimeException callback) ||
                            !(callback.GetInnerException() is InvalidOperationException))
                            throw;
                    }
                    foreach (string property in new[] { "Frames", "ManagedStack" })
                    {
                        object items = stack.GetType().GetProperty(property).GetValue(stack);
                        if ((int)items.GetType().GetProperty("Count").GetValue(items) != 0)
                            throw new Exception("Unbalanced delegate stack " + property);
                    }
                    var parameters = (object[])cache.GetValue(call);
                    if (parameters.Length != 2 || Array.Exists(parameters, x => x != null))
                        throw new Exception("Reflection parameters retained after callback");
                    if (i != 0 && !ReferenceEquals(previous, parameters))
                        throw new Exception("CLRMethod did not reuse its reflection parameters");
                    previous = parameters;
                }
            }
#endif
        }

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
