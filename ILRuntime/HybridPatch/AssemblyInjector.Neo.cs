#if ENABLE_NEO_MODE
using ILRuntime.Mono.Cecil;
using ILRuntime.Mono.Cecil.Cil;
using ILRuntime.Runtime.Enviorment;
using System;
using System.Linq;

namespace ILRuntime.Hybrid
{
    internal partial class AssemblyInjector
    {
        internal const string NeoExtraGetter = "___@GetExtraFields";

        void InjectNeoFields(TypeHashInfo info, TypeReference owner, FieldReference extra)
        {
            MethodDefinition Accessor(string name, TypeReference result)
            {
                var method = new MethodDefinition(name, MethodAttributes.Static | MethodAttributes.Assembly, result);
                info.Definition.Methods.Add(method);
                return method;
            }

            if (extra != null)
            {
                var getter = Accessor(NeoExtraGetter, reflection.ILTypeInstanceType);
                getter.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
                var processor = getter.Body.GetILProcessor();
                processor.Emit(OpCodes.Ldarg_0);
                processor.Emit(owner.IsValueType ? OpCodes.Unbox : OpCodes.Castclass, owner);
                processor.Emit(OpCodes.Ldfld, extra);
                processor.Emit(OpCodes.Ret);
            }

            foreach (var item in info.Fields)
            {
                if (item.IsForeign) continue;
                var field = item.Definition.Resolve();
                if (field.HasConstant || (!field.IsStatic && owner.IsValueType)) continue;
                var reference = new FieldReference(field.Name, field.FieldType, owner);
                for (int i = 0; i < 2; i++)
                {
                    bool load = i == 0;
                    var method = Accessor(NeoAccessorName(load, item.Index),
                        load ? field.FieldType : module.TypeSystem.Void);
                    var il = method.Body.GetILProcessor();
                    if (!field.IsStatic)
                    {
                        method.Parameters.Add(new ParameterDefinition(owner));
                        il.Emit(OpCodes.Ldarg_0);
                    }
                    if (!load)
                    {
                        method.Parameters.Add(new ParameterDefinition(field.FieldType));
                        il.Emit(field.IsStatic ? OpCodes.Ldarg_0 : OpCodes.Ldarg_1);
                    }
                    il.Emit(field.IsStatic ? (load ? OpCodes.Ldsfld : OpCodes.Stsfld)
                        : (load ? OpCodes.Ldfld : OpCodes.Stfld), reference);
                    il.Emit(OpCodes.Ret);
                }
            }
        }

        internal static string NeoAccessorName(bool load, int index) =>
            (load ? "___@Get_" : "___@Set_") + index;

        static string PrimitiveSuffix(TypeReference type)
        {
            if (type.MetadataType == MetadataType.ValueType && type.Resolve().IsEnum)
                type = type.Resolve().Fields.Single(f => !f.IsStatic).FieldType;
            switch (type.MetadataType)
            {
                case MetadataType.Single: return "Float";
                case MetadataType.Double: return "Double";
                case MetadataType.Boolean: return "Bool";
                case MetadataType.Byte: return "Byte";
                case MetadataType.SByte: return "SByte";
                case MetadataType.Int16: return "Int16";
                case MetadataType.UInt16: return "UInt16";
                case MetadataType.UInt32: return "UInt32";
                case MetadataType.UInt64: return "UInt64";
                case MetadataType.Char: return "Char";
                case MetadataType.Int32: return "Int32";
                case MetadataType.Int64: return "Int64";
                default: return null;
            }
        }

        MethodReference ContextMethod(string name, TypeReference argument = null)
        {
            var definition = typeof(InvocationContext).GetMethods().Single(m =>
                m.Name == name && m.IsGenericMethodDefinition == (argument != null) &&
                (name != nameof(InvocationContext.ReadValueType) || m.GetParameters().Length == 0));
            var reference = module.ImportReference(definition);
            if (argument == null) return reference;
            var instance = new GenericInstanceMethod(reference);
            instance.GenericArguments.Add(argument);
            return instance;
        }

        void InjectNeoInvocation(ref TypeInjectionContext ctx, MethodDefinition method, ILProcessor il,
            Instruction first, VariableDefinition context, FieldReference invoking)
        {
            void Emit(Instruction ins) => il.AppendInstruction(first, ins);
            void LoadContext() => Emit(il.Create(OpCodes.Ldloca, context));
            VariableDefinition Local(TypeReference type)
            {
                var local = new VariableDefinition(type);
                method.Body.Variables.Add(local);
                return local;
            }

            // Redirected instance methods have an explicit receiver in slot zero.
            int start = method.IsStatic ? 0 : 1;
            int count = method.Parameters.Count + start;
            var handles = new VariableDefinition[count];
            var reads = new MethodReference[count];
            var elements = new TypeReference[count];
            var begin = il.Create(OpCodes.Nop);
            Emit(begin);
            for (int slot = 0; slot < count; slot++)
            {
                var parameter = slot < start ? null : method.Parameters[slot - start];
                TypeReference element;
                if (parameter == null)
                {
                    if (!method.DeclaringType.IsValueType) continue;
                    element = ctx.IsGenericType ? ctx.DeclaringTypeGenericInstance : ctx.DeclaringType;
                }
                else if (parameter.ParameterType is ByReferenceType byRef)
                    element = byRef.ElementType;
                else continue;

                elements[slot] = element;
                string suffix = PrimitiveSuffix(element);
                var generic = suffix == null ? element : null;
                var put = ContextMethod("PutRef" + suffix, generic);
                reads[slot] = ContextMethod("ReadRef" + suffix, generic);
                var handleType = suffix == null
                    ? module.ImportReference(typeof(InvocationContext.Reference<>)).MakeGenericInstanceType(element)
                    : module.TypeSystem.Int32;
                handles[slot] = Local(handleType);
                LoadContext();
                il.AppendLdc(first, slot);
                if (parameter != null && parameter.IsOut && !parameter.IsIn)
                {
                    var zero = Local(element);
                    Emit(il.Create(OpCodes.Ldloca, zero));
                    Emit(il.Create(OpCodes.Initobj, element));
                    Emit(il.Create(OpCodes.Ldloc, zero));
                }
                else
                {
                    il.AppendLoadArgument(slot, first);
                    Emit(il.Create(OpCodes.Ldobj, element));
                }
                Emit(il.Create(OpCodes.Call, put));
                Emit(il.Create(OpCodes.Stloc, handles[slot]));
            }

            for (int slot = 0; slot < count; slot++)
            {
                if (handles[slot] != null)
                {
                    LoadContext();
                    Emit(il.Create(OpCodes.Ldloc, handles[slot]));
                    Emit(il.Create(OpCodes.Call, handles[slot].VariableType.IsGenericInstance
                        ? ContextMethod("PushReference", elements[slot]) : reflection.PushReferenceMethod));
                }
                else if (slot < start)
                {
                    LoadContext();
                    Emit(il.Create(OpCodes.Ldarg_0));
                    Emit(il.Create(OpCodes.Ldc_I4_1));
                    Emit(il.Create(OpCodes.Call, reflection.PushObjectMethod));
                }
                else
                {
                    var parameter = method.Parameters[slot - start];
                    var type = parameter.ParameterType;
                    if (type.IsValueType && !type.IsPrimitive && !type.IsGenericParameter)
                    {
                        LoadContext();
                        Emit(il.Create(OpCodes.Ldarga, parameter));
                        Emit(il.Create(OpCodes.Call, ContextMethod("PushValueType", type)));
                    }
                    else il.AppendPushArgument(module, reflection, context, parameter, slot, first);
                }
            }

            if (invoking != null)
            {
                Emit(il.Create(OpCodes.Ldarg_0));
                Emit(il.Create(OpCodes.Ldc_I4_1));
                Emit(il.Create(OpCodes.Stfld, invoking));
            }
            LoadContext();
            Emit(il.Create(OpCodes.Call, reflection.InvocationCtxInvokeMethod));
            for (int slot = 0; slot < count; slot++)
            {
                if (handles[slot] == null) continue;
                il.AppendLoadArgument(slot, first);
                LoadContext();
                Emit(il.Create(OpCodes.Ldloc, handles[slot]));
                Emit(il.Create(OpCodes.Call, reads[slot]));
                Emit(il.Create(OpCodes.Stobj, elements[slot]));
            }

            var result = method.ReturnType.MetadataType == MetadataType.Void ? null : Local(method.ReturnType);
            if (result != null)
            {
                var type = method.ReturnType;
                if (type.IsValueType && !type.IsPrimitive && !type.IsGenericParameter)
                {
                    LoadContext();
                    Emit(il.Create(OpCodes.Call, ContextMethod("ReadValueType", type)));
                }
                else il.AppendReadReturnValue(module, type, reflection, context, first);
                Emit(il.Create(OpCodes.Stloc, result));
            }
            var done = result == null ? il.Create(OpCodes.Ret) : il.Create(OpCodes.Ldloc, result);
            Emit(il.Create(OpCodes.Leave, done));
            var cleanup = il.Create(OpCodes.Nop);
            Emit(cleanup);
            if (invoking != null)
            {
                Emit(il.Create(OpCodes.Ldarg_0));
                Emit(il.Create(OpCodes.Ldc_I4_0));
                Emit(il.Create(OpCodes.Stfld, invoking));
            }
            LoadContext();
            Emit(il.Create(OpCodes.Call, reflection.DisposeMethod));
            Emit(il.Create(OpCodes.Endfinally));
            Emit(done);
            if (result != null) Emit(il.Create(OpCodes.Ret));
            method.Body.ExceptionHandlers.Insert(0, new ExceptionHandler(ExceptionHandlerType.Finally)
            {
                TryStart = begin, TryEnd = cleanup, HandlerStart = cleanup, HandlerEnd = done
            });
        }
    }
}
#endif
