#if ENABLE_NEO_MODE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter.RegisterVM;

namespace ILRuntime.CLR.Method
{
    internal enum NeoNullableOperation
    {
        Constructor, HasValue, Value, Default, Fallback, Implicit, Explicit,
        ObjectEquals, HashCode, String, Compare, Equals, UnderlyingType, ValueReference
    }

    internal sealed unsafe class NeoNullableBinding
    {
        internal CLRType NullableType { get; }
        internal CLRMethod Method { get; }
        internal IType DeclaringType { get; }
        internal StackSlotInfo FirstArgument { get; }
        internal StackSlotInfo SecondArgument { get; }
        internal IComparer ClrComparer { get; }
        internal IEqualityComparer ClrEqualityComparer { get; }
        internal ILMethod IlComparer { get; }
        internal int ComparerReceiverOffset { get; }

        internal NeoNullableBinding(CLRType type, NeoNullableOperation operation)
        {
            NullableType = type;
            var app = type.AppDomain;
            var underlying = type.NeoNullableUnderlyingType;
            bool isStaticHelper = operation == NeoNullableOperation.Compare || operation == NeoNullableOperation.Equals ||
                operation == NeoNullableOperation.UnderlyingType || operation == NeoNullableOperation.ValueReference;
            Type definition = isStaticHelper ? typeof(Nullable) : typeof(Nullable<>);
            DeclaringType = isStaticHelper ? app.GetType(definition) : type;
            var parameters = new List<IType>();
            IType returnType;
            string name;
            CLRRedirectionDelegateNeo redirect;
            switch (operation)
            {
                case NeoNullableOperation.Constructor:
                    name = ".ctor";
                    parameters.Add(underlying);
                    returnType = app.VoidType;
                    redirect = CLRRedirections.NullableConstructorNeo;
                    break;
                case NeoNullableOperation.HasValue:
                    name = "get_HasValue";
                    returnType = app.BoolType;
                    redirect = CLRRedirections.NullableHasValueNeo;
                    break;
                case NeoNullableOperation.Value:
                    name = "get_Value";
                    returnType = underlying;
                    redirect = CLRRedirections.NullableValueNeo;
                    break;
                case NeoNullableOperation.Default:
                case NeoNullableOperation.Fallback:
                    name = "GetValueOrDefault";
                    if (operation == NeoNullableOperation.Fallback)
                        parameters.Add(underlying);
                    returnType = underlying;
                    redirect = operation == NeoNullableOperation.Fallback
                        ? (CLRRedirectionDelegateNeo)CLRRedirections.NullableValueOrFallbackNeo : CLRRedirections.NullableValueOrDefaultNeo;
                    break;
                case NeoNullableOperation.Implicit:
                    name = "op_Implicit";
                    parameters.Add(underlying);
                    returnType = type;
                    redirect = CLRRedirections.NullableImplicitNeo;
                    break;
                case NeoNullableOperation.Explicit:
                    name = "op_Explicit";
                    parameters.Add(type);
                    returnType = underlying;
                    redirect = CLRRedirections.NullableExplicitNeo;
                    break;
                case NeoNullableOperation.ObjectEquals:
                    name = "Equals";
                    parameters.Add(app.ObjectType);
                    returnType = app.BoolType;
                    redirect = CLRRedirections.NullableObjectEqualsNeo;
                    break;
                case NeoNullableOperation.HashCode:
                    name = "GetHashCode";
                    returnType = app.IntType;
                    redirect = CLRRedirections.NullableHashCodeNeo;
                    break;
                case NeoNullableOperation.String:
                    name = "ToString";
                    returnType = app.GetType(typeof(string));
                    redirect = CLRRedirections.NullableToStringNeo;
                    break;
                case NeoNullableOperation.Compare:
                case NeoNullableOperation.Equals:
                    name = operation == NeoNullableOperation.Compare ? "Compare" : "Equals";
                    parameters.Add(type);
                    parameters.Add(type);
                    returnType = operation == NeoNullableOperation.Compare ? app.IntType : app.BoolType;
                    redirect = operation == NeoNullableOperation.Compare
                        ? (CLRRedirectionDelegateNeo)CLRRedirections.NullableCompareBoxedNeo : CLRRedirections.NullableEqualsBoxedNeo;
                    var primitiveRedirect = GetPrimitiveRedirection(underlying, operation);
                    if (primitiveRedirect != null)
                        redirect = primitiveRedirect;
                    else if (underlying is CLRType clr)
                    {
                        var typedRedirect = GetClrComparisonRedirection(clr, operation);
                        if (typedRedirect != null)
                            redirect = typedRedirect;
                        else if (operation == NeoNullableOperation.Compare)
                            ClrComparer = (IComparer)typeof(Comparer<>).MakeGenericType(clr.TypeForCLR).GetProperty("Default").GetValue(null);
                        else
                            ClrEqualityComparer = (IEqualityComparer)typeof(EqualityComparer<>).MakeGenericType(clr.TypeForCLR).GetProperty("Default").GetValue(null);
                    }
                    else if (underlying is ILType il)
                    {
                        IlComparer = operation == NeoNullableOperation.Compare
                            ? FindNullableInterfaceMethod(il, typeof(IComparable<>), "CompareTo") ??
                              FindNullableInterfaceMethod(il, typeof(IComparable), "CompareTo")
                            : FindNullableInterfaceMethod(il, typeof(IEquatable<>), "Equals") ?? il.EqualsMethod as ILMethod;
                        if (IlComparer != null)
                            redirect = operation == NeoNullableOperation.Compare
                                ? (CLRRedirectionDelegateNeo)CLRRedirections.NullableCompareNeo : CLRRedirections.NullableEqualsNeo;
                    }
                    break;
                case NeoNullableOperation.UnderlyingType:
                    name = "GetUnderlyingType";
                    returnType = app.GetType(typeof(Type));
                    parameters.Add(returnType);
                    redirect = CLRRedirections.NullableUnderlyingTypeNeo;
                    break;
                case NeoNullableOperation.ValueReference:
                    name = "GetValueRefOrDefaultRef";
                    parameters.Add(type.ByRefType);
                    returnType = underlying.MakeByRefType();
                    redirect = CLRRedirections.NullableValueReferenceNeo;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase member = null;
            if (operation == NeoNullableOperation.Constructor)
                member = definition.GetConstructor(definition.GetGenericArguments());
            else
                foreach (var candidate in definition.GetMethods(flags))
                    if (candidate.Name == name && candidate.GetParameters().Length == parameters.Count)
                    {
                        member = candidate;
                        break;
                    }
            if (member == null)
                throw type.UnsupportedNeoNullable($"core library member '{name}'");
            if (underlying.IsPrimitive && (operation == NeoNullableOperation.ObjectEquals ||
                operation == NeoNullableOperation.HashCode || operation == NeoNullableOperation.String))
                redirect = GetPrimitiveRedirection(underlying, operation) ?? redirect;
            int offset = member.IsStatic ? 0 : 8;
            int refs = 0;
            if (parameters.Count != 0)
                FirstArgument = Optimizer.AllocateNeoCallParamSlot(parameters[0], ref offset, ref refs, app);
            if (parameters.Count == 2)
                SecondArgument = Optimizer.AllocateNeoCallParamSlot(parameters[1], ref offset, ref refs, app);
            if (IlComparer != null)
                ComparerReceiverOffset = (offset + 7) & ~7;
            Method = new CLRMethod(member, (CLRType)app.GetType(definition), returnType, parameters, this, redirect);
        }

        static CLRRedirectionDelegateNeo GetClrComparisonRedirection(CLRType type, NeoNullableOperation operation)
        {
            if (type.StructStorage != StructStorage.Boxed && type.TotalReferenceCount != 0)
                return null;

            Type native = type.TypeForCLR;
            if (native == typeof(DateTime))
                return ClrComparisonRedirection<DateTime>(operation);
            if (native == typeof(DateTimeOffset))
                return ClrComparisonRedirection<DateTimeOffset>(operation);
            if (native == typeof(TimeSpan))
                return ClrComparisonRedirection<TimeSpan>(operation);
            if (native == typeof(decimal))
                return ClrComparisonRedirection<decimal>(operation);
            if (native == typeof(Guid))
                return ClrComparisonRedirection<Guid>(operation);
#if ENABLE_IL2CPP
            return null;
#else
            string name = operation == NeoNullableOperation.Compare
                ? nameof(CLRRedirections.NullableCompareClrNeo) : nameof(CLRRedirections.NullableEqualsClrNeo);
            var method = typeof(CLRRedirections).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
            try
            {
                return (CLRRedirectionDelegateNeo)method.MakeGenericMethod(native)
                    .CreateDelegate(typeof(CLRRedirectionDelegateNeo));
            }
            catch (NotSupportedException)
            {
                return null;
            }
#endif
        }

        static CLRRedirectionDelegateNeo ClrComparisonRedirection<T>(NeoNullableOperation operation) where T : struct =>
            operation == NeoNullableOperation.Compare
                ? (CLRRedirectionDelegateNeo)CLRRedirections.NullableCompareClrNeo<T> : CLRRedirections.NullableEqualsClrNeo<T>;

        static ILMethod FindNullableInterfaceMethod(ILType type, Type definition, string methodName)
        {
            foreach (var implemented in type.Implements)
            {
                Type native = implemented.TypeForCLR;
                if (native != definition &&
                    (!native.IsGenericType || native.GetGenericTypeDefinition() != definition ||
                     implemented.GenericArguments?[0].Value != type))
                    continue;
                bool generic = definition.IsGenericTypeDefinition;
                IType parameter = generic ? type : type.AppDomain.ObjectType;
                var parameters = new List<IType> { parameter };
                foreach (var method in type.GetMethods())
                    if (method is ILMethod il && il.ParameterCount == 1 && il.Parameters[0] == parameter &&
                        il.Name.StartsWith(definition.Namespace + "." + definition.Name.Split('`')[0], StringComparison.Ordinal) &&
                        il.Name.EndsWith("." + methodName, StringComparison.Ordinal))
                        return il;
                return type.GetMethod(methodName, parameters, null, null, true) as ILMethod;
            }
            return null;
        }

        static CLRRedirectionDelegateNeo GetPrimitiveRedirection(IType type, NeoNullableOperation operation)
        {
            if (!type.IsPrimitive && !type.IsEnum)
                return null;
            Type storageType = type.TypeForCLR;
            if (storageType.IsEnum)
                storageType = Enum.GetUnderlyingType(storageType);
            switch (Type.GetTypeCode(storageType))
            {
                case TypeCode.Boolean: return PrimitiveRedirection<bool>(operation);
                case TypeCode.Char: return PrimitiveRedirection<char>(operation);
                case TypeCode.SByte: return PrimitiveRedirection<sbyte>(operation);
                case TypeCode.Byte: return PrimitiveRedirection<byte>(operation);
                case TypeCode.Int16: return PrimitiveRedirection<short>(operation);
                case TypeCode.UInt16: return PrimitiveRedirection<ushort>(operation);
                case TypeCode.Int32: return PrimitiveRedirection<int>(operation);
                case TypeCode.UInt32: return PrimitiveRedirection<uint>(operation);
                case TypeCode.Int64: return PrimitiveRedirection<long>(operation);
                case TypeCode.UInt64: return PrimitiveRedirection<ulong>(operation);
                case TypeCode.Single: return PrimitiveRedirection<float>(operation);
                case TypeCode.Double: return PrimitiveRedirection<double>(operation);
                default:
                    if (storageType == typeof(IntPtr))
                        return PrimitiveRedirection<IntPtr>(operation);
                    if (storageType == typeof(UIntPtr))
                        return PrimitiveRedirection<UIntPtr>(operation);
                    return null;
            }
        }

        static CLRRedirectionDelegateNeo PrimitiveRedirection<T>(NeoNullableOperation operation) where T : struct
        {
            switch (operation)
            {
                case NeoNullableOperation.Compare: return CLRRedirections.NullableComparePrimitiveNeo<T>;
                case NeoNullableOperation.Equals: return CLRRedirections.NullableEqualsPrimitiveNeo<T>;
                case NeoNullableOperation.ObjectEquals: return CLRRedirections.NullableObjectEqualsPrimitiveNeo<T>;
                case NeoNullableOperation.HashCode: return CLRRedirections.NullableHashCodePrimitiveNeo<T>;
                case NeoNullableOperation.String: return CLRRedirections.NullableToStringPrimitiveNeo<T>;
                default: return null;
            }
        }
    }
}
#endif
