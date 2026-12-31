#if ENABLE_NEO_MODE
using System;
using System.Collections.Generic;
using System.Threading;
using ILRuntime.CLR.Method;
using ILRuntime.Other;

namespace ILRuntime.CLR.TypeSystem
{
    // Executable operands belong to the caller's module. An executing frame can
    // keep its snapshot when another method grows the table during a nested call.
    internal sealed class NeoModuleIndices
    {
        readonly object writeLock = new object();
        readonly Dictionary<IMethod, int> methodIndices =
            new Dictionary<IMethod, int>(new ByReferenceKeyComparer<IMethod>());
        IMethod[] methods = new IMethod[8];
        int methodCount = 1; // Slot zero is the ignored System.Object constructor.

        internal IMethod[] Methods => Volatile.Read(ref methods);

        internal int AddMethod(IMethod method)
        {
            if (method == null) return 0;
            lock (writeLock)
            {
                if (methodIndices.TryGetValue(method, out int index)) return index;
                index = methodCount;
                var next = methods;
                if (index == next.Length)
                    Array.Resize(ref next, checked(index * 2));
                methodIndices.Add(method, index);
                next[index] = method;
                methodCount++;
                Volatile.Write(ref methods, next);
                return index;
            }
        }
    }
}
#endif
