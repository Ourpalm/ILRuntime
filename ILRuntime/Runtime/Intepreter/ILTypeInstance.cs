using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using ILRuntime.CLR.Utils;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Stack;
using ILRuntime.Runtime.Enviorment;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;


#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif
namespace ILRuntime.Runtime.Intepreter
{
    public class ILTypeStaticInstance : ILTypeInstance
    {
        public unsafe ILTypeStaticInstance(ILType type)
        {
            this.type = type;
#if !ENABLE_NEO_MODE
            fields = new StackObject[type.StaticFieldTypes.Length];
            managedObjs = new AutoList(fields.Length);
            for (int i = 0; i < fields.Length; i++)
            {
                var ft = type.StaticFieldTypes[i];
                managedObjs.Add(null);
                StackObject.Initialized(ref fields[i], i, ft, managedObjs);
            }
            int idx = 0;
            foreach (var i in type.TypeDefinition.Fields)
            {
                if (i.IsStatic)
                {
                    if (i.InitialValue != null && i.InitialValue.Length > 0)
                    {
                        fields[idx].ObjectType = ObjectTypes.Object;
                        fields[idx].Value = idx;
                        managedObjs[idx] = i.InitialValue;
                    }
                    idx++;
                }
            }
#else
            int pSize = type.StaticTotalPrimitiveSize;
            int mCnt = type.StaticTotalReferenceCount;
            if (pSize > 0)
                fields = new byte[pSize];
            if (mCnt > 0)
            {
                managedObjs = new AutoList(mCnt);
                for (int i = 0; i < mCnt; i++)
                    managedObjs.Add(null);
            }
            int idxStatic = 0;
            foreach (var f in type.TypeDefinition.Fields)
            {
                if (f.IsStatic)
                {
                    if (f.InitialValue != null && f.InitialValue.Length > 0)
                    {
                        var offset = type.GetStaticFieldOffset(idxStatic);
                        if (managedObjs != null)
                            managedObjs[offset.ReferenceOffset] = f.InitialValue;
                    }
                    idxStatic++;
                }
            }
#endif
        }
    }

    unsafe class ILEnumTypeInstance : ILTypeInstance
    {
        public ILEnumTypeInstance(ILType type)
        {
            if (!type.IsEnum)
                throw new NotSupportedException();
            this.type = type;
#if !ENABLE_NEO_MODE
            fields = new StackObject[1];
#else
            var ut = type.FieldTypes[0];
            int size = type.AppDomain.GetPrimitiveSize(ut);
            fields = new byte[size];
#endif
        }
#if !ENABLE_NEO_MODE

        public override ILTypeInstance Clone()
        {
            ILEnumTypeInstance ins = new ILEnumTypeInstance(type);
            ins.fields[0] = fields[0];
            return ins;
        }

        public override string ToString()
        {
            var fields = type.TypeDefinition.Fields;
            long longVal = 0;
            int intVal = 0;
            bool isLong = this.fields[0].ObjectType == ObjectTypes.Long;
            if (isLong)
            {
                fixed (StackObject* f = this.fields)
                    longVal = *(long*)&f->Value;
            }
            else
                intVal = this.fields[0].Value;
            for (int i = 0; i < fields.Count; i++)
            {
                var f = fields[i];
                if (f.IsStatic)
                {
                    if (isLong)
                    {
                        long val = f.Constant is long ? (long)f.Constant : (long)(ulong)f.Constant;
                        if (val == longVal)
                            return f.Name;
                    }
                    else
                    {
                        if (f.Constant is int)
                        {
                            if ((int)f.Constant == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is short)
                        {
                            if ((short)f.Constant == intVal)
                                return f.Name;
                        }
                        else if(f.Constant is long)
                        {
                            if ((long)f.Constant == longVal)
                                return f.Name;
                        }
                        else if (f.Constant is byte)
                        {
                            if ((byte)f.Constant == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is uint)
                        {
                            int val = (int) (uint) f.Constant;
                            if (val == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is ushort)
                        {
                            if ((ushort)f.Constant == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is sbyte)
                        {
                            if ((sbyte)f.Constant == intVal)
                                return f.Name;
                        }
                        else
                            throw new NotImplementedException();
                    }
                }
            }
            return isLong ? longVal.ToString() : intVal.ToString();
        }
#else
        public override bool Equals(object obj)
        {
            var other = obj as ILEnumTypeInstance;
            return other != null && other.type == type && fields.AsSpan().SequenceEqual(other.fields);
        }

        public override int GetHashCode()
        {
            int hash = type.GetHashCode();
            for (int i = 0; i < fields.Length; i++)
                hash = unchecked(hash * 31 + fields[i]);
            return hash;
        }

        public override ILTypeInstance Clone()
        {
            var ins = new ILEnumTypeInstance(type);
            Buffer.BlockCopy(fields, 0, ins.fields, 0, fields.Length);
            return ins;
        }

        public override string ToString()
        {
            int size = fields.Length;
            long longVal = 0;
            int intVal = 0;
            bool isLong = size == 8;
            var span = new ReadOnlySpan<byte>(fields);
            switch (size)
            {
                case 1:
                    intVal = fields[0];
                    break;
                case 2:
                    intVal = MemoryMarshal.Read<short>(span);
                    break;
                case 4:
                    intVal = MemoryMarshal.Read<int>(span);
                    break;
                case 8:
                    longVal = MemoryMarshal.Read<long>(span);
                    break;
                default:
                    throw new NotImplementedException();
            }
            var defFields = type.TypeDefinition.Fields;
            for (int i = 0; i < defFields.Count; i++)
            {
                var f = defFields[i];
                if (f.IsStatic)
                {
                    if (isLong)
                    {
                        long val = f.Constant is long ? (long)f.Constant : (long)(ulong)f.Constant;
                        if (val == longVal)
                            return f.Name;
                    }
                    else
                    {
                        if (f.Constant is int)
                        {
                            if ((int)f.Constant == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is short)
                        {
                            if ((short)f.Constant == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is long)
                        {
                            if ((long)f.Constant == longVal)
                                return f.Name;
                        }
                        else if (f.Constant is byte)
                        {
                            if ((byte)f.Constant == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is uint)
                        {
                            int val = (int)(uint)f.Constant;
                            if (val == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is ushort)
                        {
                            if ((ushort)f.Constant == intVal)
                                return f.Name;
                        }
                        else if (f.Constant is sbyte)
                        {
                            if ((sbyte)f.Constant == intVal)
                                return f.Name;
                        }
                        else
                            throw new NotImplementedException();
                    }
                }
            }
            return isLong ? longVal.ToString() : intVal.ToString();
        }
#endif
    }

    public class ILTypeInstance
    {
        protected ILType type;
#if ENABLE_NEO_MODE
        protected byte[] fields;
#else
        protected StackObject[] fields;
#endif
        protected AutoList managedObjs;
        object clrInstance;
        ulong valueTypeMask;
        Dictionary<ILMethod, IDelegateAdapter> delegates;

        public ILType Type
        {
            get
            {
                return type;
            }
        }

#if ENABLE_NEO_MODE
        public StackObject[] Fields
        {
            get { return null; }
        }

        public byte[] Primitives
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return fields;
            }
        }
#else
        public StackObject[] Fields
        {
            get { return fields; }
        }
#endif

        public virtual bool IsValueType
        {
            get
            {
                return type.IsValueType && !Boxed;
            }
        }

        /// <summary>
        /// 是否已装箱
        /// </summary>
        public bool Boxed { get; set; }

        public AutoList ManagedObjects { get { return managedObjs; } }

        public object CLRInstance { get { return clrInstance; } set { clrInstance = value; } }

        protected ILTypeInstance()
        {

        }
        public ILTypeInstance(ILType type, bool initializeCLRInstance = true)
        {
            this.type = type;
#if ENABLE_NEO_MODE
            int pSize = type.TotalPrimitiveSize;
            int mCnt = type.TotalReferenceCount;
            if (pSize > 0)
                fields = new byte[pSize];
            if (mCnt > 0)
            {
                managedObjs = new AutoList(mCnt);
                for (int i = 0; i < mCnt; i++)
                    managedObjs.Add(null);
            }
#else
            fields = new StackObject[type.TotalFieldCount];
            var cnt = fields.Length;
            managedObjs = new AutoList(cnt);
            for (int i = 0; i < cnt; i++)
            {
                managedObjs.Add(null);
            }
            InitializeFields(type);
#endif

            if (initializeCLRInstance)
            {
                if (type.FirstCLRBaseType is Enviorment.CrossBindingAdaptor)
                {
                    clrInstance = ((Enviorment.CrossBindingAdaptor)type.FirstCLRBaseType).CreateCLRInstance(type.AppDomain, this);
                }
                else
                {
                    clrInstance = this;
                }
                if(type.FirstCLRInterface is Enviorment.CrossBindingAdaptor)
                {
                    if (clrInstance != this)//Only one CLRInstance is allowed atm, so implementing multiple interfaces is not supported
                    {
                        throw new NotSupportedException("Inheriting and implementing interface at the same time is not supported yet");
                    }
                    clrInstance = ((Enviorment.CrossBindingAdaptor)type.FirstCLRInterface).CreateCLRInstance(type.AppDomain, this);
                }
            }
            else
                clrInstance = this;
        }

#if ENABLE_NEO_MODE
        unsafe object AccessNeoField(int index, bool write, object value)
        {
            bool isStatic = this is ILTypeStaticInstance;
            Mono.Cecil.FieldDefinition definition;
            var field = isStatic ? type.StaticFieldTypes[index] : type.GetField(index, out definition);
            var offset = isStatic ? type.GetStaticFieldOffset(index) : type.GetFieldOffset(index);
            if (!field.IsValueType && !write)
                return managedObjs[offset.ReferenceOffset];

            var interpreter = type.AppDomain.RequestILIntepreter();
            try
            {
                if (!write && !field.IsPrimitive && !field.IsEnum &&
                    field is CLRType { IsNeoNullable: false, StructStorage: StructStorage.Boxed } boxed)
                    return interpreter.ReadBoxedField(this, offset.PrimitiveOffset, offset.ReferenceOffset, boxed);
                fixed (byte* bytes = Primitives)
                {
                    byte* address = bytes + offset.PrimitiveOffset;
                    if (!write)
                        return interpreter.ReadValue(address, field, managedObjs, offset.ReferenceOffset);
                    interpreter.WriteValue(address, field, value, managedObjs, offset.ReferenceOffset);
                    return null;
                }
            }
            finally
            {
                type.AppDomain.FreeILIntepreter(interpreter);
            }
        }
#endif

        public unsafe object this[int index]
        {
            get
            {
#if !ENABLE_NEO_MODE
                if (index < fields.Length && index >= 0)
                {
                    fixed (StackObject* ptr = fields)
                    {
                        StackObject* esp = &ptr[index];
                        return StackObject.ToObject(esp, null, managedObjs);
                    }
                }
                else
                {
                    if (Type.FirstCLRBaseType != null && Type.FirstCLRBaseType is Enviorment.CrossBindingAdaptor)
                    {
                        CLRType clrType = type.AppDomain.GetType(((Enviorment.CrossBindingAdaptor)Type.FirstCLRBaseType).BaseCLRType) as CLRType;
                        return clrType.GetFieldValue(index, clrInstance);
                    }
                    else
                        throw new TypeLoadException();
                }
#else
                return AccessNeoField(index, false, null);
#endif
            }
            set
            {
#if !ENABLE_NEO_MODE
                value = ILIntepreter.CheckAndCloneValueType(value, type.AppDomain);
                if (index < fields.Length && index >= 0)
                {
                    fixed (StackObject* ptr = fields)
                    {
                        StackObject* esp = &ptr[index];
                        if (value != null)
                        {
                            var vt = value.GetType();
                            if (vt.IsPrimitive)
                            {
                                ILIntepreter.UnboxObject(esp, value, managedObjs, type.AppDomain);
                            }
                            else if (vt.IsEnum)
                            {
                                esp->ObjectType = ObjectTypes.Integer;
                                esp->Value = value.ToInt32();
                                esp->ValueLow = 0;
                            }
                            else
                            {
                                
                                esp->ObjectType = ObjectTypes.Object;
                                esp->Value = index;
                                managedObjs[index] = value;
                            }
                        }
                        else
                            *esp = StackObject.Null;
                    }
                }
                else
                {
                    if (Type.FirstCLRBaseType != null && Type.FirstCLRBaseType is Enviorment.CrossBindingAdaptor)
                    {
                        CLRType clrType = type.AppDomain.GetType(((Enviorment.CrossBindingAdaptor)Type.FirstCLRBaseType).BaseCLRType) as CLRType;
                        clrType.SetFieldValue(index, ref clrInstance, value);
                    }
                    else
                        throw new TypeLoadException();
                }
#else
                AccessNeoField(index, true, value);
#endif
            }
        }
#if !ENABLE_NEO_MODE
        public unsafe void AssignFieldNoClone(int index, object value)
        {
            if (index < fields.Length && index >= 0)
            {
                fixed (StackObject* ptr = fields)
                {
                    StackObject* esp = &ptr[index];
                    if (value != null)
                    {
                        var vt = value.GetType();
                        if (vt.IsPrimitive)
                        {
                            ILIntepreter.UnboxObject(esp, value, managedObjs, type.AppDomain);
                        }
                        else if (vt.IsEnum)
                        {
                            esp->ObjectType = ObjectTypes.Integer;
                            esp->Value = value.ToInt32();
                            esp->ValueLow = 0;
                        }
                        else
                        {

                            esp->ObjectType = ObjectTypes.Object;
                            esp->Value = index;
                            managedObjs[index] = value;
                        }
                    }
                    else
                        *esp = StackObject.Null;
                }
            }
            else
            {
                if (Type.FirstCLRBaseType != null && Type.FirstCLRBaseType is Enviorment.CrossBindingAdaptor)
                {
                    CLRType clrType = type.AppDomain.GetType(((Enviorment.CrossBindingAdaptor)Type.FirstCLRBaseType).BaseCLRType) as CLRType;
                    clrType.SetFieldValue(index, ref clrInstance, value);
                }
                else
                    throw new TypeLoadException();
            }
        }
#endif

        const int SizeOfILTypeInstance = 21;
        public unsafe int GetSizeInMemory(HashSet<object> traversedObj)
        {
            if (traversedObj.Contains(this))
                return 0;
            traversedObj.Add(this);
            if (type == null)
                return SizeOfILTypeInstance;
#if ENABLE_NEO_MODE
            var size = SizeOfILTypeInstance + (fields != null ? fields.Length : 0);
#else
            var size = SizeOfILTypeInstance + sizeof(StackObject) * fields.Length;
#endif
            if (managedObjs != null)
            {
                size += managedObjs.Count * 4;
                foreach (var i in managedObjs)
                {
                    size += GetSizeInMemory(i, traversedObj);
                }
            }
            return size;
        }

        static int GetSizeInMemory(object obj, HashSet<object> traversedObj)
        {
            if (obj == null)
                return 0;
            if (obj is ILTypeInstance)
                return ((ILTypeInstance)obj).GetSizeInMemory(traversedObj);
            if (traversedObj.Contains(obj))
                return 0;
            traversedObj.Add(obj);
            if (obj is string)
            {
                return Encoding.Unicode.GetByteCount((string)obj);
            }
            Type t = obj.GetType();
            if (t.IsArray)
            {
                Array arr = (Array)obj;
                var et = t.GetElementType();
                int elementSize = 0;
                if (et.IsPrimitive)
                {
                    elementSize = System.Runtime.InteropServices.Marshal.SizeOf(et);
                }
                else
                    elementSize = 4;
                return arr.Length * elementSize;
            }
            else
            {
                if (t.IsPrimitive)
                {
                    return System.Runtime.InteropServices.Marshal.SizeOf(t);
                }
                else
                {
                    int size = 0;
                    System.Collections.ICollection collection = obj as System.Collections.ICollection;
                    if (collection != null)
                    {
                        var enu = collection.GetEnumerator();
                        while (enu.MoveNext())
                        {
                            size += GetSizeInMemory(enu.Current, traversedObj);
                        }
                    }
                    else
                    {
                        System.Collections.IDictionary dictionary = obj as System.Collections.IDictionary;
                        if (dictionary != null)
                        {
                            var enu = dictionary.GetEnumerator();
                            while (enu.MoveNext())
                            {
                                size += GetSizeInMemory(enu.Key, traversedObj);
                                size += GetSizeInMemory(enu.Value, traversedObj);
                            }
                        }
                    }
                    return size;
                }
            }
        }

#if !ENABLE_NEO_MODE
        void InitializeFields(ILType type)
        {
            for (int i = 0; i < type.FieldTypes.Length; i++)
            {
                var idx = type.FieldStartIndex + i;
                var ft = type.FieldTypes[i];
                if (ft.IsValueType && idx < 64)
                {
                    valueTypeMask |= (ulong)1 << idx;
                }
                StackObject.Initialized(ref fields[idx], idx, ft, managedObjs);
            }
            if (type.BaseType != null && type.BaseType is ILType)
                InitializeFields((ILType)type.BaseType);
        }
#endif

        internal unsafe void PushFieldAddress(int fieldIdx, StackObject* esp, AutoList managedStack)
        {
            esp->ObjectType = ObjectTypes.FieldReference;
            esp->Value = managedStack.Count;
            managedStack.Add(this);
            esp->ValueLow = fieldIdx;
        }

#if !ENABLE_NEO_MODE
        internal unsafe void PushToStack(int fieldIdx, StackObject* esp, ILIntepreter intp, AutoList managedStack)
        {
            if (fieldIdx < fields.Length && fieldIdx >= 0)
            {
                PushToStackSub(ref fields[fieldIdx], fieldIdx, esp, managedStack, intp);
            }
            else
            {
                if (Type.FirstCLRBaseType != null && Type.FirstCLRBaseType is Enviorment.CrossBindingAdaptor)
                {
                    CLRType clrType = intp.AppDomain.GetType(((Enviorment.CrossBindingAdaptor)Type.FirstCLRBaseType).BaseCLRType) as CLRType;
                    if (!clrType.CopyFieldToStack(fieldIdx, clrInstance, intp, ref esp, managedStack))
                    {
                        var obj = clrType.GetFieldValue(fieldIdx, clrInstance);
                        if (obj is CrossBindingAdaptorType)
                            obj = ((CrossBindingAdaptorType)obj).ILInstance;
                        ILIntepreter.PushObject(esp, managedStack, obj);
                    }
                }
                else
                    throw new TypeLoadException();
            }
        }

        internal unsafe void CopyToRegister(int fieldIdx,ref RegisterFrameInfo info, short reg)
        {
            if (fieldIdx < fields.Length && fieldIdx >= 0)
            {
                fixed(StackObject* ptr = fields)
                {
                    info.Intepreter.CopyToRegister(ref info, reg, &ptr[fieldIdx], managedObjs);
                }
            }
            else
            {
                if (Type.FirstCLRBaseType != null && Type.FirstCLRBaseType is Enviorment.CrossBindingAdaptor)
                {
                    CLRType clrType = info.Intepreter.AppDomain.GetType(((Enviorment.CrossBindingAdaptor)Type.FirstCLRBaseType).BaseCLRType) as CLRType;
                    var obj = clrType.GetFieldValue(fieldIdx, clrInstance);
                    if (obj is CrossBindingAdaptorType)
                        obj = ((CrossBindingAdaptorType)obj).ILInstance;
                    ILIntepreter.AssignToRegister(ref info, reg, obj);
                }
                else
                    throw new TypeLoadException();
            }
        }
#else
        internal unsafe void PushToStack(int fieldIdx, StackObject* esp, ILIntepreter intp, AutoList managedStack)
        {
        }

        internal unsafe void CopyToRegister(int fieldIdx,ref RegisterFrameInfo info, short reg)
        {
        }
#endif

        bool NeedCheckFieldValueType(int fieldIdx)
        {
            return fieldIdx >= 64 || ((valueTypeMask & ((ulong)1 << fieldIdx)) != 0);
        }

#if !ENABLE_NEO_MODE
        unsafe void PushToStackSub(ref StackObject field, int fieldIdx, StackObject* esp, AutoList managedStack, ILIntepreter intp)
        {
            if (field.ObjectType >= ObjectTypes.Object)
            {
                var obj = managedObjs[fieldIdx];
                if (obj != null && NeedCheckFieldValueType(fieldIdx))
                {
                    if (obj is ILTypeInstance)
                    {
                        ILTypeInstance ili = (ILTypeInstance)obj;
                        if (ili.type != null && ili.type.IsValueType)
                        {
                            intp.AllocValueType(esp, ili.type);
                            var dst = ILIntepreter.ResolveReference(esp);
                            ili.CopyValueTypeToStack(dst, managedStack);
                            return;
                        }
                    }
                    else
                    {
                        var ot = obj.GetType();
                        ValueTypeBinder binder;
                        if (ot.IsValueType && type.AppDomain.ValueTypeBinders.TryGetValue(ot, out binder))
                        {
                            intp.AllocValueType(esp, binder.CLRType);
                            var dst = ILIntepreter.ResolveReference(esp);
                            binder.CopyValueTypeToStack(obj, dst, managedStack);
                            return;
                        }
                    }
                }
                *esp = field;
                esp->Value = managedStack.Count;
                managedStack.Add(managedObjs[fieldIdx]);
            }
            else
                *esp = field;
        }

        internal unsafe void CopyValueTypeToStack(StackObject* ptr, AutoList mStack)
        {
            ptr->ObjectType = ObjectTypes.ValueTypeDescriptor;
            ptr->Value = type.TypeIndex;
            ptr->ValueLow = type.TotalFieldCount;
            for(int i = 0; i < fields.Length; i++)
            {
                var val = ptr - (i + 1);
                switch (val->ObjectType)
                {
                    case ObjectTypes.Object:
                    case ObjectTypes.FieldReference:
                    case ObjectTypes.ArrayReference:
                        mStack[val->Value] = ILIntepreter.CheckAndCloneValueType(managedObjs[i], type.AppDomain);
                        val->ValueLow = fields[i].ValueLow;
                        break;
                    case ObjectTypes.ValueTypeObjectReference:
                        {
                            var obj = managedObjs[i];
                            var dst = ILIntepreter.ResolveReference(val);
                            var vt = type.AppDomain.GetTypeByIndex(dst->Value);
                            if (vt is ILType)
                            {
                                ((ILTypeInstance)obj).CopyValueTypeToStack(dst, mStack);
                            }
                            else
                            {
                                ((CLRType)vt).ValueTypeBinder.CopyValueTypeToStack(obj, dst, mStack);
                            }
                        }
                        break;
                    default:
                        *val = fields[i];
                        break;
                }                
            }
        }
#else
        internal unsafe void CopyValueTypeToStack(StackObject* ptr, AutoList mStack)
        {
        }
#endif

#if !ENABLE_NEO_MODE
        internal void Clear()
        {   
            InitializeFields(type);
        }

        internal void InitializeField(int fieldIdx)
        {
            int curStart = type.FieldStartIndex;
            ILType curType = type;
            while(curType != null)
            {
                int maxIdx = curType.FieldStartIndex + curType.FieldTypes.Length;
                if (fieldIdx < maxIdx && fieldIdx >= curType.FieldStartIndex)
                {
                    var ft = curType.FieldTypes[fieldIdx - curType.FieldStartIndex];
                    StackObject.Initialized(ref fields[fieldIdx], fieldIdx, ft, managedObjs);
                    return;
                }
                else
                    curType = curType.BaseType as ILType;
            }
            throw new NotImplementedException();
        }

        internal unsafe void AssignFromStack(int fieldIdx, StackObject* esp, ILIntepreter intp, AutoList managedStack)
        {
            if (fieldIdx < fields.Length && fieldIdx >= 0)
                AssignFromStackSub(ref fields[fieldIdx], fieldIdx, esp, managedStack);
            else
            {
                var appdomain = intp != null ? intp.AppDomain : type.AppDomain;
                if (Type.FirstCLRBaseType != null && Type.FirstCLRBaseType is Enviorment.CrossBindingAdaptor)
                {
                    CLRType clrType = appdomain.GetType(((Enviorment.CrossBindingAdaptor)Type.FirstCLRBaseType).BaseCLRType) as CLRType;
                    if (intp != null && !clrType.AssignFieldFromStack(fieldIdx, ref clrInstance, intp, esp, managedStack))
                    {
                        var field = clrType.GetField(fieldIdx);
                        clrType.SetFieldValue(fieldIdx, ref clrInstance, field.FieldType.CheckCLRTypes(ILIntepreter.CheckAndCloneValueType(StackObject.ToObject(esp, appdomain, managedStack), appdomain)));
                    }
                }
                else
                    throw new TypeLoadException();
            }
        }

        internal unsafe void AssignFromStack(StackObject* esp, ILIntepreter intp, AutoList managedStack)
        {
            StackObject* val = ILIntepreter.ResolveReference(esp);
            int cnt = val->ValueLow;
            for (int i = 0; i < cnt; i++)
            {
                var addr = val - (i + 1);
                AssignFromStack(i, addr, intp, managedStack);
            }
        }

        unsafe void AssignFromStackSub(ref StackObject field, int fieldIdx, StackObject* esp, AutoList managedStack)
        {
            esp = ILIntepreter.GetObjectAndResolveReference(esp);
            field = *esp;
            switch (field.ObjectType)
            {
                case ObjectTypes.Object:
                case ObjectTypes.ArrayReference:
                case ObjectTypes.FieldReference:
                    field.ObjectType = ObjectTypes.Object;
                    field.Value = fieldIdx;
                    if (NeedCheckFieldValueType(fieldIdx))
                        managedObjs[fieldIdx] = ILIntepreter.CheckAndCloneValueType(managedStack[esp->Value], Type.AppDomain);
                    else
                        managedObjs[fieldIdx] = managedStack[esp->Value];
                    break;
                case ObjectTypes.ValueTypeObjectReference:
                    {
                        var domain = type.AppDomain;
                        field.ObjectType = ObjectTypes.Object;
                        field.Value = fieldIdx;
                        var dst = ILIntepreter.ResolveReference(esp);
                        var vt = domain.GetTypeByIndex(dst->Value);
                        if(vt is ILType)
                        {
                            var ins = managedObjs[fieldIdx];
                            if (ins == null)
                                throw new NullReferenceException();
                            ILTypeInstance child = (ILTypeInstance)ins;
                            child.AssignFromStack(esp, null, managedStack);
                        }
                        else
                        {
                            managedObjs[fieldIdx] = ((CLRType)vt).ValueTypeBinder.ToObject(dst, managedStack);
                        }
                        
                    }
                    break;
                default:
                    if (managedObjs != null)
                        managedObjs[fieldIdx] = null;
                    break;
            }
        }
#else
        internal void Clear()
        {
        }

        internal void InitializeField(int fieldIdx)
        {
        }

        internal unsafe void AssignFromStack(int fieldIdx, StackObject* esp, ILIntepreter intp, AutoList managedStack)
        {
        }

        internal unsafe void AssignFromStack(StackObject* esp, ILIntepreter intp, AutoList managedStack)
        {
        }
#endif

       
        public override string ToString()
        {
            var m = type.ToStringMethod;
            if (m != null)
            {
                if (m is ILMethod)
                {
                    var res = type.AppDomain.Invoke(m, this, null);
                    return res.ToString();
                }
                else
                    return clrInstance.ToString();
            }
            else
                return type.FullName;
        }

        public override bool Equals(object obj)
        {
#if !ENABLE_NEO_MODE
            if (type != null)
            {
                var m = type.EqualsMethod;
                if (m != null && m is ILMethod)
                {
                    using (var ctx = type.AppDomain.BeginInvoke(m))
                    {
                        ctx.PushObject(this);
                        ctx.PushObject(obj);
                        ctx.Invoke();
                        return ctx.ReadBool();
                    }
                }
                else
                {
                    if (this is ILEnumTypeInstance)
                    {
                        if (obj is ILEnumTypeInstance)
                        {
                            ILEnumTypeInstance enum1 = (ILEnumTypeInstance)this;
                            ILEnumTypeInstance enum2 = (ILEnumTypeInstance)obj;
                            if (enum1.type == enum2.type)
                            {
                                bool res;
                                if (enum1.fields[0].ObjectType == ObjectTypes.Integer)
                                    res = enum1.fields[0].Value == enum2.fields[0].Value;
                                else
                                    res = enum1.fields[0] == enum2.fields[0];
                                return res;
                            }
                            else
                                return false;
                        }
                        else
                            return base.Equals(obj);
                    }
                    else
                        return base.Equals(obj);
                }
            }
            else
#endif
                return base.Equals(obj);
        }
        public override int GetHashCode()
        {
#if !ENABLE_NEO_MODE
            if (type != null)
            {
                var m = type.GetHashCodeMethod;
                if (m != null && m is ILMethod)
                {
                    using (var ctx = type.AppDomain.BeginInvoke(m))
                    {
                        ctx.PushObject(this);
                        ctx.Invoke();
                        return ctx.ReadInteger();
                    }
                }
                else
                {
                    if (this is ILEnumTypeInstance)
                    {
                        return ((ILEnumTypeInstance)this).fields[0].Value.GetHashCode();
                    }
                    else
                        return base.GetHashCode();
                }
            }
            else
#endif
                return base.GetHashCode();
        }

        public virtual bool CanAssignTo(IType type)
        {
            return this.type.CanAssignTo(type);
        }

        public virtual ILTypeInstance Clone()
        {
            ILTypeInstance ins = new ILTypeInstance(type);
#if !ENABLE_NEO_MODE
            for (int i = 0; i < fields.Length; i++)
            {
                ins.fields[i] = fields[i];
                ins.managedObjs[i] = ILIntepreter.CheckAndCloneValueType(managedObjs[i], Type.AppDomain);
            }
#else
            if (fields != null)
                Array.Copy(fields, ins.fields, fields.Length);
            if (managedObjs != null)
            {
                for (int i = 0; i < managedObjs.Count; i++)
                    ins.managedObjs[i] = ILIntepreter.CheckAndCloneValueType(managedObjs[i], Type.AppDomain);
            }
#endif
            return ins;
        }

        internal IDelegateAdapter GetDelegateAdapter(ILMethod method)
        {
            if (delegates == null)
                return null;

            IDelegateAdapter res;
            if (delegates.TryGetValue(method, out res))
                return res;
            return null;
        }

        internal void SetDelegateAdapter(ILMethod method, IDelegateAdapter adapter)
        {
            if (delegates == null)
                delegates = new Dictionary<ILMethod, IDelegateAdapter>();

            if (!delegates.ContainsKey(method))
                delegates[method] = adapter;
            else
                throw new NotSupportedException();
        }
    }
}
