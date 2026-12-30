#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Threading;
using ILRuntime.CLR.Method;
using ILRuntime.Reflection;

namespace ILRuntime.CLR.TypeSystem
{
    public sealed unsafe partial class CLRType
    {
        readonly Dictionary<NeoNullableOperation, CLRMethod> nullableMethods;
        NullableLayout nullableLayout;
        readonly string nullableFullName;

        internal CLRType(IType underlying, CLRType element = null)
        {
            appdomain = underlying.AppDomain;
            NeoNullableUnderlyingType = underlying;
            elementType = element;
            isValueType = element == null;
            isBaseTypeInitialized = true;
            baseType = isValueType ? appdomain.GetType(typeof(ValueType)) : null;
            interfaceInitialized = true;
            interfaces = Array.Empty<IType>();
            nullableFullName = isValueType ? "System.Nullable`1<" + underlying.FullName + ">" : element.FullName + "&";
            clrType = typeof(Nullable<>);
            wraperType = new ILRuntimeWrapperType(this);
            if (isValueType)
            {
                genericArguments = new[] { new KeyValuePair<string, IType>("T", underlying) };
                nullableMethods = new Dictionary<NeoNullableOperation, CLRMethod>();
                byRefType = new CLRType(underlying, this);
            }
        }

        internal static Type GetClrGenericArgument(IType argument)
        {
            if (!(argument is CLRType { IsNeoNullable: true } nullable))
                return argument.TypeForCLR;
            if (nullable.IsByRef || !(nullable.NeoNullableUnderlyingType is CLRType underlying))
                throw nullable.UnsupportedNeoNullable("CLR generic argument");
            return typeof(Nullable<>).MakeGenericType(underlying.TypeForCLR);
        }

        internal bool IsNeoNullable => NeoNullableUnderlyingType != null;
        Type closedArrayElement;
        internal Type ArrayElementRuntimeType
        {
            get
            {
                if (!IsNeoNullable) return TypeForCLR;
                if (IsByRef || !(NeoNullableUnderlyingType is CLRType))
                    throw UnsupportedNeoNullable("array elements");
                return closedArrayElement ??= GetClrGenericArgument(this);
            }
        }
        internal IType NeoNullableUnderlyingType { get; }
        internal NullableLayout NeoNullableLayout
        {
            get
            {
                var layout = Volatile.Read(ref nullableLayout);
                if (layout != null) return layout;
                if (!IsNeoNullable || IsByRef) throw new InvalidOperationException();
                layout = new NullableLayout(NeoNullableUnderlyingType);
                return Interlocked.CompareExchange(ref nullableLayout, layout, null) ?? layout;
            }
        }

        internal NotSupportedException UnsupportedNeoNullable(string scenario) =>
            new NotSupportedException($"{FullName} is not supported in {scenario}.");

        internal CLRMethod BindNeoNullable(NeoNullableOperation operation)
        {
            lock (nullableMethods)
            {
                if (!nullableMethods.TryGetValue(operation, out var method))
                {
                    method = new NeoNullableBinding(this, operation).Method;
                    nullableMethods.Add(operation, method);
                    appdomain.CacheMethod(method);
                }
                return method;
            }
        }

        IMethod GetNeoNullableMethod(string name, int paramCount)
        {
            if (IsByRef)
                return null;
            switch (name)
            {
                case "get_HasValue" when paramCount == 0: return BindNeoNullable(NeoNullableOperation.HasValue);
                case "get_Value" when paramCount == 0: return BindNeoNullable(NeoNullableOperation.Value);
                case "GetValueOrDefault" when paramCount == 0: return BindNeoNullable(NeoNullableOperation.Default);
                case "GetValueOrDefault" when paramCount == 1: return BindNeoNullable(NeoNullableOperation.Fallback);
                case "op_Implicit" when paramCount == 1: return BindNeoNullable(NeoNullableOperation.Implicit);
                case "op_Explicit" when paramCount == 1: return BindNeoNullable(NeoNullableOperation.Explicit);
                case "Equals" when paramCount == 1: return BindNeoNullable(NeoNullableOperation.ObjectEquals);
                case "GetHashCode" when paramCount == 0: return BindNeoNullable(NeoNullableOperation.HashCode);
                case "ToString" when paramCount == 0: return BindNeoNullable(NeoNullableOperation.String);
                default: return null;
            }
        }

        IMethod GetNeoNullableMethod(string name, List<IType> parameters, IType returnType)
        {
            var method = GetNeoNullableMethod(name, parameters.Count);
            if (method == null || returnType != null && method.ReturnType != returnType)
                return null;
            for (int i = 0; i < parameters.Count; i++)
                if (method.Parameters[i] != parameters[i])
                    return null;
            return method;
        }

        List<IMethod> GetNeoNullableMethods()
        {
            if (IsByRef)
                return new List<IMethod>();
            return new List<IMethod>
            {
                BindNeoNullable(NeoNullableOperation.HasValue), BindNeoNullable(NeoNullableOperation.Value),
                BindNeoNullable(NeoNullableOperation.Default), BindNeoNullable(NeoNullableOperation.Fallback),
                BindNeoNullable(NeoNullableOperation.Implicit), BindNeoNullable(NeoNullableOperation.Explicit),
                BindNeoNullable(NeoNullableOperation.ObjectEquals), BindNeoNullable(NeoNullableOperation.HashCode),
                BindNeoNullable(NeoNullableOperation.String)
            };
        }

        internal Mono.Cecil.TypeReference ToNeoNullableCecilType(Mono.Cecil.ModuleDefinition module)
        {
            var type = new Mono.Cecil.GenericInstanceType(module.ImportReference(typeof(Nullable<>)));
            type.GenericArguments.Add(NeoNullableUnderlyingType is ILType il
                ? il.TypeReference : module.ImportReference(NeoNullableUnderlyingType.TypeForCLR));
            if (IsByRef)
                return new Mono.Cecil.ByReferenceType(type);
            return type;
        }

        internal sealed class NullableLayout
        {
            internal readonly int PayloadOffset, Size, ReferenceCount, Alignment;
            internal readonly NeoValueLayout Payload;
            internal int PayloadSize => Payload.Size;
            internal readonly int ResultSize;
            internal readonly bool SignExtendPayload;
            internal readonly CLRType BoxedPayload;

            internal NullableLayout(IType type)
            {
                Payload = type.NeoValueLayout;
                Alignment = Payload.Alignment;
                ResultSize = Payload.Size;
                if (type.IsPrimitive || type.IsEnum)
                {
                    Type storageType = type is ILType ilEnum && ilEnum.IsEnum ? ilEnum.FieldTypes[0].TypeForCLR : type.TypeForCLR;
                    if (storageType.IsEnum)
                        storageType = Enum.GetUnderlyingType(storageType);
                    SignExtendPayload = storageType == typeof(sbyte) || storageType == typeof(short);
                    ResultSize = Math.Max(4, Payload.Size);
                }
                else if (type is CLRType boxed && boxed.StructStorage == StructStorage.Boxed)
                    BoxedPayload = boxed;
                PayloadOffset = Alignment;
                Size = MemoryLayoutHelpers.AlignUp(PayloadOffset + Payload.Size, Alignment);
                ReferenceCount = Payload.ReferenceCount;
            }
        }

    }
}
#endif
