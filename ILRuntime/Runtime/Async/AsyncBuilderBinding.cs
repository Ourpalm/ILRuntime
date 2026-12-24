#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Async
{
    public static unsafe class AsyncBuilderBinding
    {
        internal static bool TryBind(CLRType builder, GenericInstanceMethod call,
            IType[] args, List<IType> signature, out CLRMethod method)
        {
            method = null;
            int count = call.Name == "Start" ||
                (call.Name == "MoveNext" && builder.TypeForCLR == typeof(AsyncIteratorMethodBuilder)) ? 1 :
                call.Name == "AwaitUnsafeOnCompleted" || call.Name == "AwaitOnCompleted" ? 2 : 0;
            if (count == 0 || args.Length != count || signature.Count != count ||
                !call.HasThis || call.ReturnType.FullName != "System.Void" ||
                !(args[count - 1] is ILType)) return false;
            for (int i = 0; i < count; i++)
                if (!(call.Parameters[i].ParameterType is ByReferenceType byRef) ||
                    !(byRef.ElementType is GenericParameter gp) || gp.Position != i ||
                    gp.Type != GenericParameterType.Method) return false;

            foreach (var definition in builder.TypeForCLR.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (definition.Name != call.Name || !definition.IsGenericMethodDefinition ||
                    definition.ReturnType != typeof(void)) continue;
                var generic = definition.GetGenericArguments();
                var parameters = definition.GetParameters();
                if (generic.Length != count || parameters.Length != count ||
                    !Array.Exists(generic[count - 1].GetGenericParameterConstraints(), t => t == typeof(IAsyncStateMachine)) ||
                    parameters[0].ParameterType != generic[0].MakeByRefType() ||
                    parameters[count - 1].ParameterType != generic[count - 1].MakeByRefType()) continue;
                var closed = count == 1 ? definition.MakeGenericMethod(typeof(ILAsyncStateMachine)) :
                    definition.MakeGenericMethod(args[0] is ILType
                        ? call.Name == "AwaitUnsafeOnCompleted" ? typeof(ICriticalNotifyCompletion) : typeof(INotifyCompletion)
                        : args[0].TypeForCLR, typeof(ILAsyncStateMachine));
                var logical = new List<IType>(count);
                foreach (var arg in args) logical.Add(arg.MakeByRefType());
                method = CLRMethod.BindNative(builder, closed, args, logical, BindAsyncBuilder);
                return true;
            }
            return false;
        }

        static AsyncTargets Targets(CLRMethod method)
        {
            var args = method.GenericArguments;
            var state = (ILType)args[args.Length - 1];
            return state.AsyncTargets;
        }

        public static ILAsyncStateMachine GetStateMachine(ILIntepreter vm, CLRMethod method, byte* slot, AutoList refs)
            => GetStateMachine(vm, Targets(method), slot, refs, method.GenericArguments.Length == 1);

        static ILAsyncStateMachine GetStateMachine(ILIntepreter vm, AsyncTargets targets, byte* slot, AutoList refs, bool start)
        {
            int index = *(int*)slot, offset = *(int*)(slot + 4);
            object owner = null;
            if (!targets.Type.IsValueType)
                owner = (ILTypeInstance)vm.ReadAddress(index, offset, targets.Type, refs);
            else if (index >= 0)
            {
                owner = refs[index];
                if (!(owner is ILIntepreter.NeoValueOwner) || offset != 0)
                    throw new NotSupportedException("Expected a promoted state machine.");
            }
            else if (!start)
            {
                var layout = targets.Layout;
                var heap = new ILIntepreter.NeoValueOwner(targets.Type, layout);
                ref byte source = ref vm.ResolveNeoValueAddress(index, offset, layout.Size, layout.ReferenceCount,
                    refs, out var roots, out int rootBase);
                // Transfer ownership: Start still reads the same builder box after MoveNext returns.
                fixed (byte* from = &source, to = heap.Bytes)
                    ILIntepreter.CopyNeoValue(layout, from, roots, rootBase, to, heap.References, 0, false);
                owner = heap;
            }
            // Every suspension can spill a new awaiter, even after the first promotion.
            if (!start && owner is ILIntepreter.NeoValueOwner promoted)
                vm.Stack.DetachTemporaryResults(promoted.References);
            return new ILAsyncStateMachine(targets, owner, start ? vm : null, owner == null ? offset : 0,
                start ? (int)(slot + 8 - (byte*)vm.Stack.StackBase) : 0);
        }

        delegate void StartCall<T>(ref T builder, ref ILAsyncStateMachine machine);
        delegate void AwaitCall<T, A>(ref T builder, ref A awaiter, ref ILAsyncStateMachine machine);

        static CLRRedirectionDelegateNeo BindAsyncBuilder(CLRMethod method)
        {
            var args = method.GenericArguments;
            var builder = method.DeclearingType.TypeForCLR;
            string bind = args.Length == 1 ? nameof(BindStart) :
                method.MethodInfo.GetGenericArguments()[0].IsValueType ? nameof(BindValueAwait) : nameof(BindAwait);
            var factory = typeof(AsyncBuilderBinding).GetMethod(bind,
                BindingFlags.Static | BindingFlags.NonPublic);
            var types = args.Length == 1 ? new[] { builder } : new[] { builder, method.MethodInfo.GetGenericArguments()[0] };
            return (CLRRedirectionDelegateNeo)factory.MakeGenericMethod(types).Invoke(null, new object[] { method });
        }

        static CLRRedirectionDelegateNeo BindStart<T>(CLRMethod method) where T : struct
        {
            var targets = Targets(method);
            var start = (StartCall<T>)method.MethodInfo.CreateDelegate(typeof(StartCall<T>));
            return (vm, frame, refs, _, create, ret, retBase) =>
            {
                var machine = GetStateMachine(vm, targets, frame + 8, refs, true);
                start(ref vm.NeoReceiver<T>(frame, refs), ref machine);
            };
        }

        public static A ReadAwaiter<A>(ILIntepreter vm, CLRMethod method, byte* slot, AutoList refs)
        {
            if (!(method.GenericArguments[0] is ILType type)) return vm.ReadRef<A>(slot, refs);
            var value = (ILTypeInstance)vm.ReadAddress(*(int*)slot, *(int*)(slot + 4), type, refs);
            if (type.IsValueType)
                return (A)Adapters.StandardInterfaceBridge.WrapAwaiterCopy(value, typeof(A));
            return (A)Adapters.StandardInterfaceBridge.Convert(value, typeof(A));
        }

        public static void WriteAwaiter<A>(ILIntepreter vm, CLRMethod method, byte* slot, AutoList refs, A awaiter)
        {
            if (method.GenericArguments[0] is ILType type)
                vm.WriteAddress(*(int*)slot, *(int*)(slot + 4), type, ((CrossBindingAdaptorType)awaiter).ILInstance, refs);
            else
                vm.WriteRef(slot, refs, awaiter);
        }

        static CLRRedirectionDelegateNeo BindValueAwait<T, A>(CLRMethod method) where T : struct where A : struct
        {
            var targets = Targets(method);
            var awaitCall = (AwaitCall<T, A>)method.MethodInfo.CreateDelegate(typeof(AwaitCall<T, A>));
            return (vm, frame, refs, _, create, ret, retBase) =>
            {
                var machine = GetStateMachine(vm, targets, frame + 16, refs, false);
                awaitCall(ref vm.NeoReceiver<T>(frame, refs), ref vm.NeoReceiver<A>(frame + 8, refs), ref machine);
            };
        }

        static CLRRedirectionDelegateNeo BindAwait<T, A>(CLRMethod method) where T : struct
        {
            var targets = Targets(method);
            var awaitCall = (AwaitCall<T, A>)method.MethodInfo.CreateDelegate(typeof(AwaitCall<T, A>));
            return (vm, frame, refs, _, create, ret, retBase) =>
            {
                var machine = GetStateMachine(vm, targets, frame + 16, refs, false);
                A awaiter = ReadAwaiter<A>(vm, method, frame + 8, refs);
                try { awaitCall(ref vm.NeoReceiver<T>(frame, refs), ref awaiter, ref machine); }
                finally { WriteAwaiter(vm, method, frame + 8, refs, awaiter); }
            };
        }
    }
}
#endif
