using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Intepreter;

namespace ILRuntime.Reflection
{
    public class ILRuntimeWrapperType : Type
    {
        CLRType type;
        Type et;

        public CLRType CLRType { get { return type; } }

        public Type RealType
        {
            get
            {
#if ENABLE_NEO_MODE
                if (type.IsNeoNullable)
                    // A logical Nullable has no native type to unwrap during Neo execution.
                    return this;
#endif
                return et;
            }
        }

        Type MemberType
        {
            get
            {
#if ENABLE_NEO_MODE
                if (type.IsNeoNullable)
                    throw type.UnsupportedNeoNullable("reflection member access");
#endif
                return et;
            }
        }

        public override Guid GUID
        {
            get
            {
                return et.GUID;
            }
        }

        public override Module Module
        {
            get
            {
                return et.Module;
            }
        }

        public override Assembly Assembly
        {
            get
            {
                return et.Assembly;
            }
        }

        public override string FullName
        {
            get
            {
                return type.FullName;
            }
        }

        public override string Namespace
        {
            get
            {
                return et.Namespace;
            }
        }

        public override string AssemblyQualifiedName
        {
            get
            {
#if ENABLE_NEO_MODE
                if (type.IsNeoNullable)
                    return FullName + ", " + et.Assembly.FullName;
#endif
                return et.AssemblyQualifiedName;
            }
        }

        public override Type BaseType
        {
            get
            {
#if ENABLE_NEO_MODE
                if (type.IsNeoNullable)
                    return type.BaseType?.TypeForCLR;
#endif
                return et.BaseType;
            }
        }

        public override Type UnderlyingSystemType
        {
            get
            {
#if ENABLE_NEO_MODE
                if (type.IsNeoNullable)
                    return this;
#endif
                return et.UnderlyingSystemType;
            }
        }

        public override string Name
        {
            get
            {
                return type.Name;
            }
        }

        public ILRuntimeWrapperType(CLRType t)
        {
            type = t;
#if ENABLE_NEO_MODE
            if (t.IsNeoNullable)
            {
                et = typeof(Nullable<>);
                return;
            }
#endif
            et = t.TypeForCLR;
        }

        public override object InvokeMember(string name, BindingFlags invokeAttr, Binder binder, object target, object[] args, ParameterModifier[] modifiers, CultureInfo culture, string[] namedParameters)
        {
            return MemberType.InvokeMember(name, invokeAttr, binder, target, args, modifiers, culture, namedParameters);
        }

        protected override ConstructorInfo GetConstructorImpl(BindingFlags bindingAttr, Binder binder, CallingConventions callConvention, Type[] types, ParameterModifier[] modifiers)
        {
            return MemberType.GetConstructor(bindingAttr, binder, callConvention, types, modifiers);
        }

        public override ConstructorInfo[] GetConstructors(BindingFlags bindingAttr)
        {
            return MemberType.GetConstructors(bindingAttr);
        }

        protected override MethodInfo GetMethodImpl(string name, BindingFlags bindingAttr, Binder binder, CallingConventions callConvention, Type[] types, ParameterModifier[] modifiers)
        {
            var memberType = MemberType;
            return types != null ? memberType.GetMethod(name, bindingAttr, binder, callConvention, types, modifiers) :
                memberType.GetMethod(name, bindingAttr);
        }

        public override MethodInfo[] GetMethods(BindingFlags bindingAttr)
        {
            return MemberType.GetMethods(bindingAttr);
        }

        public override FieldInfo GetField(string name, BindingFlags bindingAttr)
        {
            return MemberType.GetField(name, bindingAttr);
        }

        public override FieldInfo[] GetFields(BindingFlags bindingAttr)
        {
            return MemberType.GetFields(bindingAttr);
        }

        public override Type GetInterface(string name, bool ignoreCase)
        {
            return et.GetInterface(name, ignoreCase);
        }

        public override Type[] GetInterfaces()
        {
            return et.GetInterfaces();
        }

        public override EventInfo GetEvent(string name, BindingFlags bindingAttr)
        {
            return MemberType.GetEvent(name, bindingAttr);
        }

        public override EventInfo[] GetEvents(BindingFlags bindingAttr)
        {
            return MemberType.GetEvents(bindingAttr);
        }

        protected override PropertyInfo GetPropertyImpl(string name, BindingFlags bindingAttr, Binder binder, Type returnType, Type[] types, ParameterModifier[] modifiers)
        {
            return MemberType.GetProperty(name, bindingAttr);
        }

        public override PropertyInfo[] GetProperties(BindingFlags bindingAttr)
        {
            return MemberType.GetProperties(bindingAttr);
        }

        public override Type[] GetNestedTypes(BindingFlags bindingAttr)
        {
            return MemberType.GetNestedTypes(bindingAttr);
        }

        public override int GetHashCode()
        {
            return type.GetHashCode();
        }

        public override string ToString()
        {
            return type.FullName;
        }
        public override bool IsAssignableFrom(Type c)
        {
#if ENABLE_NEO_MODE
            if (c is ILRuntimeWrapperType wrapper && wrapper.type.IsNeoNullable)
                return type.IsNeoNullable ? type == wrapper.type : !wrapper.type.IsByRef && et.IsAssignableFrom(typeof(ValueType));
            if (type.IsNeoNullable)
            {
                if (type.IsByRef || c == null)
                    return false;
                if (c is ILRuntimeType ilType)
                    return type.NeoNullableUnderlyingType == ilType.ILType;
                Type source = c is ILRuntimeWrapperType clr ? clr.RealType : c;
                return type.NeoNullableUnderlyingType is CLRType underlying &&
                    underlying.TypeForCLR == (Nullable.GetUnderlyingType(source) ?? source);
            }
#endif
            if (c is ILRuntimeWrapperType)
                c = ((ILRuntimeWrapperType)c).RealType;
            if (c is ILRuntimeType)
                c = ((ILRuntimeType)c).ILType.TypeForCLR;
            return et.IsAssignableFrom(c);
        }

        public override bool IsInstanceOfType(object o)
        {
            if (o == null)
            {
                return false;
            }

            var instance = o as ILTypeInstance;
#if ENABLE_NEO_MODE
            if (type.IsNeoNullable && instance != null)
                return !type.IsByRef && instance.Type == type.NeoNullableUnderlyingType;
#endif
            return IsAssignableFrom(instance != null ? instance.Type.ReflectionType : o.GetType());
        }

        public override Type GetNestedType(string name, BindingFlags bindingAttr)
        {
            return MemberType.GetNestedType(name, bindingAttr);
        }

        public override MemberInfo[] GetMembers(BindingFlags bindingAttr)
        {
            return MemberType.GetMembers(bindingAttr);
        }

        protected override TypeAttributes GetAttributeFlagsImpl()
        {
            return et.Attributes;
        }

        protected override bool IsArrayImpl()
        {
            return et.IsArray;
        }

        protected override bool IsByRefImpl()
        {
            return type.IsByRef;
        }

        protected override bool IsValueTypeImpl()
        {
            return type.IsValueType;
        }

        protected override bool IsPointerImpl()
        {
            return et.IsPointer;
        }

        protected override bool IsPrimitiveImpl()
        {
            return et.IsPrimitive;
        }

        protected override bool IsCOMObjectImpl()
        {
            return et.IsCOMObject;
        }

        public override bool IsGenericType
        {
            get
            {
#if ENABLE_NEO_MODE
                if (type.IsNeoNullable)
                    return !type.IsByRef;
#endif
                return et.IsGenericType;
            }
        }

        public override bool IsGenericTypeDefinition
        {
            get
            {
#if ENABLE_NEO_MODE
                if (type.IsNeoNullable)
                    return false;
#endif
                return et.IsGenericTypeDefinition;
            }
        }

        public override Type GetGenericTypeDefinition()
        {
#if ENABLE_NEO_MODE
            if (type.IsNeoNullable)
                return type.IsByRef ? throw new InvalidOperationException() : et;
#endif
            return et.GetGenericTypeDefinition();
        }

        public override Type[] GetGenericArguments()
        {
#if ENABLE_NEO_MODE
            if (type.IsNeoNullable)
                return type.IsByRef ? Type.EmptyTypes : new[] { type.NeoNullableUnderlyingType.ReflectionType };
#endif
            var arguments = et.GetGenericArguments();
#if ENABLE_NEO_MODE
            // Keep reflected arguments identical to the logical types returned by ldtoken.
            for (int i = 0; i < arguments.Length; i++)
                if (Nullable.GetUnderlyingType(arguments[i]) != null)
                    arguments[i] = type.AppDomain.GetType(arguments[i]).ReflectionType;
#endif
            return arguments;
        }

        public override bool IsGenericParameter
        {
            get
            {
                return et.IsGenericParameter;
            }
        }
        public override Type GetElementType()
        {
#if ENABLE_NEO_MODE
            if (type.IsNeoNullable)
                return type.ElementType?.ReflectionType;
#endif
            return et.GetElementType();
        }

#if ENABLE_NEO_MODE
        public override Type MakeByRefType()
        {
            if (type.IsNeoNullable)
                return type.MakeByRefType().ReflectionType;
            return base.MakeByRefType();
        }
#endif

        protected override bool HasElementTypeImpl()
        {
#if ENABLE_NEO_MODE
            if (type.IsNeoNullable)
                return type.IsByRef;
#endif
            return et.HasElementType;
        }

        public override object[] GetCustomAttributes(bool inherit)
        {
            return et.GetCustomAttributes(inherit);
        }

        public override object[] GetCustomAttributes(Type attributeType, bool inherit)
        {
            return et.GetCustomAttributes(attributeType, inherit);
        }

        public override bool IsDefined(Type attributeType, bool inherit)
        {
            return et.IsDefined(attributeType, inherit);
        }

#if NET_4_6 || NET_STANDARD_2_0
        public override bool Equals(Type o)
        {
            return EqualsWrappedType(o);
        }
#endif
        public override bool Equals(object o)
        {
            return EqualsWrappedType(o as Type);
        }

        bool EqualsWrappedType(Type other)
        {
            var wrapper = other as ILRuntimeWrapperType;
#if ENABLE_NEO_MODE
            if (type.IsNeoNullable || wrapper != null && wrapper.type.IsNeoNullable)
                return wrapper != null && type == wrapper.type;
#endif
            return et == (wrapper != null ? wrapper.et : other);
        }
    }
}
