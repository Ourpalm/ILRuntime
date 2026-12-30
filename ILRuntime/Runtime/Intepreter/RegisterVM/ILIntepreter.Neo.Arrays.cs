#if ENABLE_NEO_MODE
using System;
using System.Runtime.CompilerServices;

namespace ILRuntime.Runtime.Intepreter
{
    public unsafe partial class ILIntepreter
    {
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

        internal static object GetArrayValue(Array array, int offset) =>
            array.Rank == 1 ? array.GetValue(offset) : array.GetValue(Coordinates(array, offset));

        internal static void SetArrayValue(Array array, int offset, object value)
        {
            if (array.Rank == 1) array.SetValue(value, offset);
            else array.SetValue(value, Coordinates(array, offset));
        }
    }
}
#endif
