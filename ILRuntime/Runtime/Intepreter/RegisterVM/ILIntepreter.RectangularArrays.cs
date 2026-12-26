#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter.RegisterVM;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
using AutoList = System.Collections.Generic.List<object>;
#else
using AutoList = ILRuntime.Other.UncheckedList<object>;
#endif

namespace ILRuntime.Runtime.Intepreter
{
    public unsafe partial class ILIntepreter
    {
        internal static void ArrayRangeOperation(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
            bool newObject, byte* result, int root)
        {
            int pos = 0;
            object source = ReadNeoReference(frame, ref pos, refs) ?? throw new ArgumentNullException("array");
            if (method.Name == nameof(Array.Clear))
            {
                int start = method.ParameterCount == 1 ? 0 : ReadNeoInt32(frame, ref pos);
                int length = method.ParameterCount == 1
                    ? source is ILRuntimeValueTypeArray a ? a.Length : ((Array)source).Length
                    : ReadNeoInt32(frame, ref pos);
                if (source is ILRuntimeValueTypeArray values) values.Clear(start, length);
                else if (source is ILTypeInstance[] items && items.Length > 0 && items[0]?.Type.IsValueType == true)
                {
                    if (start < 0 || length < 0 || start > items.Length - length) throw new IndexOutOfRangeException();
                    var layout = items[0].Type.NeoValueLayout;
                    for (int i = start; i < start + length; i++)
                        fixed (byte* data = items[i].Primitives)
                            ClearNeoValue(data, layout.Size, items[i].ManagedObjects, 0, layout.ReferenceCount);
                }
                else Array.Clear((Array)source, start, length);
                return;
            }
            bool wide = method.Parameters[method.ParameterCount - 1].TypeForCLR == typeof(long);
            int Next() => wide ? checked((int)ReadNeoInt64(frame, ref pos)) : ReadNeoInt32(frame, ref pos);
            int from = method.ParameterCount == 5 ? Next() : 0;
            object target = ReadNeoReference(frame, ref pos, refs) ?? throw new ArgumentNullException("destinationArray");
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

        // Offsets in managed references are zero-based row-major indices. Keep the
        // array rooted and obtain an interior ref only for the duration of an operation.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref T ArrayItemRef<T>(Array array, int offset)
        {
            if (array is T[] vector) return ref vector[offset];
            CheckNeoArrayIndex(array, offset);
            int x = array.GetLowerBound(0), y = array.GetLowerBound(1);
            if (array is T[,] matrix) return ref Unsafe.Add(ref matrix[x, y], offset);
            int z = array.GetLowerBound(2);
            if (array is T[,,] cube) return ref Unsafe.Add(ref cube[x, y, z], offset);
            if (array is T[,,,] fourth) return ref Unsafe.Add(ref fourth[x, y, z, array.GetLowerBound(3)], offset);
            return ref Unsafe.Add(ref FirstHighRankItem<T>(array), offset);
        }

        // The CLR permits up to 32 dimensions. On .NET Standard there is no
        // MemoryMarshal.GetArrayDataReference(Array). Use typed array access so
        // neither the CLR nor IL2CPP object header layout is assumed.
        static ref T FirstHighRankItem<T>(Array array)
        {
            var b = Coordinates(array, 0);
            switch (array.Rank)
            {
                case 5: return ref ((T[,,,,])array)[b[0], b[1], b[2], b[3], b[4]];
                case 6: return ref ((T[,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5]];
                case 7: return ref ((T[,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6]];
                case 8: return ref ((T[,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7]];
                case 9: return ref ((T[,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8]];
                case 10: return ref ((T[,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9]];
                case 11: return ref ((T[,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10]];
                case 12: return ref ((T[,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11]];
                case 13: return ref ((T[,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12]];
                case 14: return ref ((T[,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13]];
                case 15: return ref ((T[,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14]];
                case 16: return ref ((T[,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15]];
                case 17: return ref ((T[,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16]];
                case 18: return ref ((T[,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17]];
#if ENABLE_IL2CPP
                // Unity 2022.3 names generated C++ indices i..z. Rank 19 would emit '{'.
                case int rank when rank >= 19:
                    throw new NotSupportedException("IL2CPP cannot address rectangular arrays with more than 18 dimensions.");
#else
                case 19: return ref ((T[,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18]];
                case 20: return ref ((T[,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19]];
                case 21: return ref ((T[,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20]];
                case 22: return ref ((T[,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21]];
                case 23: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22]];
                case 24: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23]];
                case 25: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24]];
                case 26: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24], b[25]];
                case 27: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24], b[25], b[26]];
                case 28: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24], b[25], b[26], b[27]];
                case 29: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24], b[25], b[26], b[27], b[28]];
                case 30: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24], b[25], b[26], b[27], b[28], b[29]];
                case 31: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24], b[25], b[26], b[27], b[28], b[29], b[30]];
                case 32: return ref ((T[,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,])array)[b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19], b[20], b[21], b[22], b[23], b[24], b[25], b[26], b[27], b[28], b[29], b[30], b[31]];
#endif
                default: throw new ArrayTypeMismatchException();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static T GetArrayItem<T>(Array array, int offset)
        {
            if (array is T[] vector) return vector[offset];
            return ArrayItemRef<T>(array, offset);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SetArrayItem<T>(Array array, int offset, T value)
        {
            if (array is T[] vector) vector[offset] = value;
            else ArrayItemRef<T>(array, offset) = value;
        }

        [ThreadStatic] static int[][] arrayCoordinates;

        static int[] Coordinates(Array array, int offset)
        {
            CheckNeoArrayIndex(array, offset);
            int rank = array.Rank;
            // Array.GetValue/SetValue require an exact-length array. Do not retain
            // the scratch buffer across a call into the interpreter.
            var buffers = arrayCoordinates ??= new int[33][];
            var indices = buffers[rank] ??= new int[rank];
            for (int i = rank - 1; i >= 0; i--)
            {
                int size = array.GetLength(i);
                indices[i] = offset % size + array.GetLowerBound(i);
                offset /= size;
            }
            return indices;
        }

        static object GetArrayValue(Array array, int offset) =>
            array.Rank == 1 ? array.GetValue(offset) : array.GetValue(Coordinates(array, offset));

        static void SetArrayValue(Array array, int offset, object value)
        {
            if (array.Rank == 1) array.SetValue(value, offset);
            else array.SetValue(value, Coordinates(array, offset));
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
                        SetArrayItem(array, i, structure.Instantiate(true));
                else if (element is ILType il && !il.IsValueType && storage == typeof(ILTypeInstance))
                    referenceElements.Add(array, il);
                if (result != null) CommitNeoReferenceResult(result, refs, root, array);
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
                    refs[root] = GetArrayItem<ILTypeInstance>(array, offset);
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
                WritePrimitive(result, GetArrayItem<T>(array, offset));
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
                SetArrayItem(array, offset, Unsafe.ReadUnaligned<T>(frame + valueOffset));
            }

            void LoadStructure(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                if (result == null) return;
                var item = GetArrayItem<ILTypeInstance>(array, offset);
                fixed (byte* source = item.Primitives)
                    CopyNeoValue(element.NeoValueLayout, source, item.ManagedObjects, 0, result, refs, root);
            }

            void StoreStructure(ILIntepreter vm, byte* frame, AutoList refs, CLRMethod method,
                bool newObject, byte* result, int root)
            {
                int offset = Locate(frame, refs, out var array);
                var item = GetArrayItem<ILTypeInstance>(array, offset);
                fixed (byte* target = item.Primitives)
                    CopyNeoValue(element.NeoValueLayout, frame + valueOffset, refs,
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
                if (result != null) vm.WriteValue(result, element, GetArrayValue(array, offset), refs, root);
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
                    value = NeoArrayReference(array, value);
                }
                try { SetArrayValue(array, offset, value); }
                catch (InvalidCastException) { throw new ArrayTypeMismatchException(); }
            }
        }
    }
}
#endif
