#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Intepreter.RegisterVM;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Enviorment
{
    unsafe static partial class CLRRedirections
    {
        internal static void ArrayRangeOperation(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int pos = 0;
            object source = ILIntepreter.ReadNeoReference(frame, ref pos, refs) ?? throw new ArgumentNullException("array");
            if (method.Name == nameof(Array.Clear))
            {
                int start = method.ParameterCount == 1 ? 0 : ILIntepreter.ReadNeoInt32(frame, ref pos);
                int length = method.ParameterCount == 1
                    ? source is ILRuntimeValueTypeArray a ? a.Length : ((Array)source).Length
                    : ILIntepreter.ReadNeoInt32(frame, ref pos);
                if (source is ILRuntimeValueTypeArray values) values.Clear(start, length);
                else if (source is ILTypeInstance[] items && items.Length > 0 && items[0]?.Type.IsValueType == true)
                {
                    if (start < 0 || length < 0 || start > items.Length - length) throw new IndexOutOfRangeException();
                    var layout = items[0].Type.NeoValueLayout;
                    for (int i = start; i < start + length; i++)
                        fixed (byte* data = items[i].Primitives)
                            ILIntepreter.ClearNeoValue(data, layout.Size, items[i].ManagedObjects, 0, layout.ReferenceCount);
                }
                else Array.Clear((Array)source, start, length);
                return;
            }
            bool wide = method.Parameters[method.ParameterCount - 1].TypeForCLR == typeof(long);
            int Next() => wide ? checked((int)ILIntepreter.ReadNeoInt64(frame, ref pos)) : ILIntepreter.ReadNeoInt32(frame, ref pos);
            int from = method.ParameterCount == 5 ? Next() : 0;
            object target = ILIntepreter.ReadNeoReference(frame, ref pos, refs) ?? throw new ArgumentNullException("destinationArray");
            int to = method.ParameterCount == 5 ? Next() : 0;
            int count = Next();
            if (source is ILRuntimeValueTypeArray || target is ILRuntimeValueTypeArray ||
                source is ILTypeInstance[] elements && elements.Length != 0 && elements[0]?.Type.IsValueType == true)
                ILRuntimeValueTypeArray.Copy(source, from, target, to, count);
            else Array.Copy((Array)source, from, (Array)target, to, count);
        }

        static bool TryVectorLength(byte* frame, AutoList refs, bool dimension, out int length)
        {
            int index = *(int*)frame;
            if (index < 0) throw new NullReferenceException();
            if (refs[index] is ILRuntimeValueTypeArray values) length = values.Length;
            else if (refs[index] is ILRuntimeJaggedArray rows) length = rows.Length;
            else { length = 0; return false; }
            if (dimension && *(int*)(frame + 4) != 0) throw new IndexOutOfRangeException();
            return true;
        }

        static Array ArrayReceiver(byte* frame, AutoList refs)
        {
            int index = *(int*)frame;
            if (index < 0) throw new NullReferenceException();
            return (Array)refs[index];
        }

        internal static void ArrayLength(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = TryVectorLength(frame, refs, false, out int size) ? size : ArrayReceiver(frame, refs).Length;
            if (result != null) *(int*)result = value;
        }

        internal static void ArrayLongLength(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            long value = TryVectorLength(frame, refs, false, out int size) ? size : ArrayReceiver(frame, refs).LongLength;
            if (result != null) *(long*)result = value;
        }

        internal static void ArrayRank(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = TryVectorLength(frame, refs, false, out _) ? 1 : ArrayReceiver(frame, refs).Rank;
            if (result != null) *(int*)result = value;
        }

        internal static void ArrayGetLength(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = TryVectorLength(frame, refs, true, out int size) ? size : ArrayReceiver(frame, refs).GetLength(*(int*)(frame + 4));
            if (result != null) *(int*)result = value;
        }

        internal static void ArrayGetLongLength(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            long value = TryVectorLength(frame, refs, true, out int size) ? size : ArrayReceiver(frame, refs).GetLongLength(*(int*)(frame + 4));
            if (result != null) *(long*)result = value;
        }

        internal static void ArrayGetLowerBound(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = TryVectorLength(frame, refs, true, out _) ? 0 : ArrayReceiver(frame, refs).GetLowerBound(*(int*)(frame + 4));
            if (result != null) *(int*)result = value;
        }

        internal static void ArrayGetUpperBound(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int value = TryVectorLength(frame, refs, true, out int size) ? size - 1 : ArrayReceiver(frame, refs).GetUpperBound(*(int*)(frame + 4));
            if (result != null) *(int*)result = value;
        }

        // Array pseudo-methods have CLR metadata but their parameters must retain the
        // logical IL element type, even if several different types map to ILTypeInstance.
        internal static CLRMethod BindRectangularArray(IType array, string name, int count)
        {
            var binding = new RectangularArrayBinding(array);
            var domain = array.AppDomain;
            var element = array.ElementType;
            int rank = array.ArrayRank;
            var args = new List<IType>(count);
            for (int i = 0; i < count; i++)
                args.Add(domain.IntType);

            CLRRedirectionDelegateNeo redirect;
            IType result;
            if (name == ".ctor" && (count == rank || count == 2 * rank))
            {
                result = array;
                if (count == rank) redirect = binding.BindConstructor();
                else redirect = binding.CreateWithBounds;
            }
            else
            {
                if (name == "Address" && count == rank)
                {
                    result = element.MakeByRefType();
                    redirect = binding.Address;
                }
                else if (name == "Get" && count == rank)
                {
                    result = element;
                    redirect = binding.BindAccess(false);
                }
                else if (name == "Set" && count == rank + 1)
                {
                    args[rank] = element;
                    result = domain.VoidType;
                    redirect = binding.BindAccess(true);
                }
                else throw new MissingMethodException(array.FullName, name);
            }
            return new CLRMethod(name, array, result, args, redirect);
        }

        sealed class RectangularArrayBinding
        {
            // Different hotfix classes can share ILTypeInstance[,] as their backing type.
            // Retain the declared element for covariant stores without keeping the array alive.
            static readonly ConditionalWeakTable<Array, ILType> referenceElements =
                new ConditionalWeakTable<Array, ILType>();
            readonly IType element;
            readonly Type storage;
            readonly int rank;
            readonly ILType structure;
            readonly int valueOffset;
            readonly int valueRoot;

            internal RectangularArrayBinding(IType array)
            {
                element = array.ElementType;
                rank = array.ArrayRank;
                storage = array.TypeForCLR.GetElementType();
                if (element is ILType il && il.IsValueType && !il.IsEnum) structure = il;
                int bytes = 4 + rank * 4, roots = 1;
                var slot = Optimizer.AllocateNeoCallParamSlot(element, ref bytes, ref roots, array.AppDomain);
                valueOffset = slot.Offset;
                valueRoot = slot.RefOffset;
            }

            internal CLRRedirectionDelegateNeo BindConstructor()
            {
                if (rank > 4) return Create;
                if (storage == typeof(int)) return CreateTyped<int>;
                if (storage == typeof(float)) return CreateTyped<float>;
                if (storage == typeof(double)) return CreateTyped<double>;
                if (storage == typeof(long)) return CreateTyped<long>;
                if (storage == typeof(uint)) return CreateTyped<uint>;
                if (storage == typeof(ulong)) return CreateTyped<ulong>;
                if (storage == typeof(byte)) return CreateTyped<byte>;
                if (storage == typeof(sbyte)) return CreateTyped<sbyte>;
                if (storage == typeof(bool)) return CreateTyped<bool>;
                if (storage == typeof(char)) return CreateTyped<char>;
                if (storage == typeof(short)) return CreateTyped<short>;
                if (storage == typeof(ushort)) return CreateTyped<ushort>;
                if (storage == typeof(IntPtr)) return CreateTyped<IntPtr>;
                if (storage == typeof(UIntPtr)) return CreateTyped<UIntPtr>;
                if (storage == typeof(string)) return CreateTyped<string>;
                if (storage == typeof(object)) return CreateTyped<object>;
                if (storage == typeof(ILTypeInstance)) return CreateTyped<ILTypeInstance>;
                if (storage == typeof(decimal)) return CreateTyped<decimal>;
                if (storage == typeof(int?)) return CreateTyped<int?>;
                return Create;
            }

            void CreateTyped<T>(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int* lengths = (int*)(frame + 4);
                Array array;
                if (rank == 2) array = new T[lengths[0], lengths[1]];
                else if (rank == 3) array = new T[lengths[0], lengths[1], lengths[2]];
                else array = new T[lengths[0], lengths[1], lengths[2], lengths[3]];
                FinishCreation(array, refs, result, root);
            }

            void Create(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int* lengths = (int*)(frame + 4);
                for (int i = 0; i < rank; i++)
                    if (lengths[i] < 0) throw new OverflowException();
                Array array;
                if (rank == 2) array = Array.CreateInstance(storage, lengths[0], lengths[1]);
                else if (rank == 3) array = Array.CreateInstance(storage, lengths[0], lengths[1], lengths[2]);
                else array = Array.CreateInstance(storage, new ReadOnlySpan<int>(lengths, rank).ToArray());
                FinishCreation(array, refs, result, root);
            }

            internal void CreateWithBounds(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int* pairs = (int*)(frame + 4);
                var lower = new int[rank];
                var lengths = new int[rank];
                for (int i = 0; i < rank; i++)
                {
                    lower[i] = pairs[2 * i];
                    lengths[i] = pairs[2 * i + 1];
                    if (lengths[i] < 0) throw new OverflowException();
                }
                FinishCreation(Array.CreateInstance(storage, lengths, lower), refs, result, root);
            }

            void FinishCreation(Array array, AutoList refs, byte* result, int root)
            {
                if (structure != null)
                    for (int i = 0; i < array.Length; i++)
                        ILIntepreter.SetArrayItem(array, i, structure.Instantiate(true));
                else if (element is ILType il && !il.IsValueType && storage == typeof(ILTypeInstance))
                    referenceElements.Add(array, il);
                if (result != null) ILIntepreter.CommitNeoReferenceResult(result, refs, root, array);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            int Locate(byte* frame, AutoList refs, out Array array)
            {
                array = ArrayReceiver(frame, refs);
                int* indices = (int*)(frame + 4);
                int offset = 0;
                for (int i = 0; i < rank; i++)
                {
                    int length = array.GetLength(i);
                    int relative = indices[i] - array.GetLowerBound(i);
                    if ((uint)relative >= (uint)length) throw new IndexOutOfRangeException();
                    offset = checked(offset * length + relative);
                }
                return offset;
            }

            internal void Address(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                if (!element.IsValueType && (array.GetType().GetElementType() != storage ||
                    referenceElements.TryGetValue(array, out var actual) && actual != element))
                    throw new ArrayTypeMismatchException();
                if (result == null) return;
                // The same owner/offset ABI as ldelema. No managed pointer survives a GC.
                if (structure != null)
                {
                    refs[root] = ILIntepreter.GetArrayItem<ILTypeInstance>(array, offset);
                    offset = 0;
                }
                else refs[root] = array;
                *(int*)result = root;
                *(int*)(result + 4) = offset;
            }

            internal CLRRedirectionDelegateNeo BindAccess(bool store)
            {
                if (structure != null)
                {
                    if (store) return StoreStructure;
                    return LoadStructure;
                }
                if (element is CLRType { IsNeoNullable: true })
                {
                    if (store) return StoreNullable;
                    return LoadNullable;
                }
                if (storage == typeof(int)) return BindPrimitive<int>(store);
                if (storage == typeof(float)) return BindPrimitive<float>(store);
                if (storage == typeof(double)) return BindPrimitive<double>(store);
                if (storage == typeof(long)) return BindPrimitive<long>(store);
                if (storage == typeof(uint)) return BindPrimitive<uint>(store);
                if (storage == typeof(ulong)) return BindPrimitive<ulong>(store);
                if (storage == typeof(byte)) return BindPrimitive<byte>(store);
                if (storage == typeof(sbyte)) return BindPrimitive<sbyte>(store);
                if (storage == typeof(bool)) return BindPrimitive<bool>(store);
                if (storage == typeof(char)) return BindPrimitive<char>(store);
                if (storage == typeof(short)) return BindPrimitive<short>(store);
                if (storage == typeof(ushort)) return BindPrimitive<ushort>(store);
                if (storage == typeof(IntPtr)) return BindPrimitive<IntPtr>(store);
                if (storage == typeof(UIntPtr)) return BindPrimitive<UIntPtr>(store);
                if (store) return Store;
                return Load;
            }

            CLRRedirectionDelegateNeo BindPrimitive<T>(bool store) where T : unmanaged
            {
                if (rank == 2)
                {
                    if (store) return StoreMatrix<T>;
                    return LoadMatrix<T>;
                }
                if (rank == 3)
                {
                    if (store) return StoreCube<T>;
                    return LoadCube<T>;
                }
                if (store) return StorePrimitive<T>;
                return LoadPrimitive<T>;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static T Receiver<T>(byte* frame, AutoList refs) where T : class
            {
                int index = *(int*)frame;
                if (index < 0) throw new NullReferenceException();
                return (T)refs[index];
            }

            static void LoadMatrix<T>(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root) where T : unmanaged
            {
                int* p = (int*)frame;
                WritePrimitive(result, Receiver<T[,]>(frame, refs)[p[1], p[2]]);
            }

            void StoreMatrix<T>(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root) where T : unmanaged
            {
                int* p = (int*)frame;
                Receiver<T[,]>(frame, refs)[p[1], p[2]] = Unsafe.ReadUnaligned<T>(frame + valueOffset);
            }

            static void LoadCube<T>(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root) where T : unmanaged
            {
                int* p = (int*)frame;
                WritePrimitive(result, Receiver<T[,,]>(frame, refs)[p[1], p[2], p[3]]);
            }

            void StoreCube<T>(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root) where T : unmanaged
            {
                int* p = (int*)frame;
                Receiver<T[,,]>(frame, refs)[p[1], p[2], p[3]] = Unsafe.ReadUnaligned<T>(frame + valueOffset);
            }

            void LoadPrimitive<T>(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root) where T : unmanaged
            {
                int offset = Locate(frame, refs, out var array);
                WritePrimitive(result, ILIntepreter.GetArrayItem<T>(array, offset));
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static void WritePrimitive<T>(byte* result, T item) where T : unmanaged
            {
                if (result == null) return;
                // The evaluation stack widens sub-word results to int32.
                if (typeof(T) == typeof(short)) *(int*)result = Unsafe.As<T, short>(ref item);
                else if (typeof(T) == typeof(sbyte)) *(int*)result = Unsafe.As<T, sbyte>(ref item);
                else if (sizeof(T) == 1) *(int*)result = Unsafe.As<T, byte>(ref item);
                else if (sizeof(T) == 2) *(int*)result = Unsafe.As<T, ushort>(ref item);
                else Unsafe.WriteUnaligned(result, item);
            }

            void StorePrimitive<T>(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root) where T : unmanaged
            {
                int offset = Locate(frame, refs, out var array);
                ILIntepreter.SetArrayItem(array, offset, Unsafe.ReadUnaligned<T>(frame + valueOffset));
            }

            void LoadStructure(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                if (result == null) return;
                var item = ILIntepreter.GetArrayItem<ILTypeInstance>(array, offset);
                fixed (byte* source = item.Primitives)
                    ILIntepreter.CopyNeoValue(element.NeoValueLayout, source, item.ManagedObjects, 0, result, refs, root);
            }

            void StoreStructure(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                var item = ILIntepreter.GetArrayItem<ILTypeInstance>(array, offset);
                fixed (byte* target = item.Primitives)
                    ILIntepreter.CopyNeoValue(element.NeoValueLayout, frame + valueOffset, refs,
                        vm.NeoRedirectArgumentRefBase + valueRoot, target, item.ManagedObjects, 0);
            }

            void LoadNullable(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                if (result != null) ((CLRType)element).ArrayAccess.Load(vm, array, offset, result, refs, root);
            }

            void StoreNullable(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                ((CLRType)element).ArrayAccess.Store(vm, array, offset, frame + valueOffset, refs,
                    vm.NeoRedirectArgumentRefBase + valueRoot);
            }

            void Load(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                if (result != null) vm.WriteValue(result, element, ILIntepreter.GetArrayValue(array, offset), refs, root);
            }

            void Store(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                var value = vm.ReadValue(frame + valueOffset, element, refs, vm.NeoRedirectArgumentRefBase + valueRoot);
                if (!element.IsValueType)
                {
                    if (value is ILTypeInstance instance && referenceElements.TryGetValue(array, out var actual) &&
                        !instance.Type.CanAssignTo(actual))
                        throw new ArrayTypeMismatchException();
                    value = ILIntepreter.NeoArrayReference(array, value);
                }
                try { ILIntepreter.SetArrayValue(array, offset, value); }
                catch (InvalidCastException) { throw new ArrayTypeMismatchException(); }
            }
        }
    }
}
#endif
