#if ENABLE_NEO_MODE
using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Collections.Generic;
using ILRuntime.CLR.Method;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter.RegisterVM;

namespace ILRuntime.Metadata
{
    internal sealed class FrameReader : BinaryReader
    {
        readonly ILMethod method;
        readonly ILType owner;
        readonly ModuleBuilder builder;
        readonly NeoModuleIndices indices;
        readonly JITCompiler resolver;
        Dictionary<int, IMethod> delegates;

        // ILType.MakeGenericInstance and ILMethod.MakeGenericMethod keep the
        // module's definition entry. Only fixed bodies can use this cache.
        internal static CompiledFrame Restore(MethodBodyData body, ILMethod method)
        {
            var shared = Volatile.Read(ref body.Info.Frame);
            if (shared == null)
            {
                var builder = body.Pending;
                using var reader = new FrameReader(builder.Assembly.OpenBody(body.Info), method, builder);
                var frame = reader.Decode(body.Info);
                if (!method.Definition.HasGenericParameters && !method.Definition.DeclaringType.HasGenericParameters)
                    return frame;

                // Publish only after resolving all slots and specializing calls.
                // The struct copy shares arrays. Each ILMethod binds its own Symbols.
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                body.SymbolAddresses = method.SymbolAddresses;
#endif
                var candidate = new StrongBox<CompiledFrame>(frame);
                shared = Interlocked.CompareExchange(ref body.Info.Frame, candidate, null) ?? candidate;
            }
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            method.SetSymbolAddresses(body.SymbolAddresses);
#endif
            return shared.Value;
        }

        FrameReader(Stream stream, ILMethod method, ModuleBuilder builder) : base(stream)
        {
            this.method = method;
            this.builder = builder;
            owner = (ILType)method.DeclearingType;
            indices = method.ModuleIndices;
            resolver = new JITCompiler(method.AppDomain, owner, method);
        }

        int Signed()
        {
            int n = Read7BitEncodedInt();
            return (int)((uint)n >> 1) ^ -(n & 1);
        }

        int Number()
        {
            int n = Read7BitEncodedInt();
            return n >= 0 ? n : throw new InvalidDataException();
        }

        T[] Items<T>(Func<T> read)
        {
            int count = Number();
            if (count == 0) return null;
            if (--count > BaseStream.Length - BaseStream.Position) throw new InvalidDataException();
            if (count == 0) return Array.Empty<T>();
            var items = new T[count];
            for (int i = 0; i < count; i++) items[i] = read();
            return items;
        }

        StackSlotInfo Slot() => new StackSlotInfo {
            Offset = Signed(), RefOffset = Signed(), Size = Number(), RefCount = Number(), IsRef = ReadBoolean()
        };
        ushort[] Indices() => Items(() => checked((ushort)Number()));
        IType TypeId()
        {
            int id = Number();
            return id == 0 ? null : ResolveType(id - 1);
        }
        IType ResolveType(int id)
        {
            var signature = builder.Assembly.TypeReferences[id];
            var existing = indices.Types[id];
            if (existing != null) return existing;
            Mono.Cecil.TypeReference reference;
            lock (builder) reference = builder.Type(signature, method.Definition.DeclaringType, method.Definition);
            var type = method.AppDomain.GetType(reference, owner, method);
            indices.AddType(type, id);
            return type;
        }

        void Field(int id)
        {
            var metadata = builder.Assembly.FieldReferences[id];
            if (indices.Fields[id].Owner != null) return;
            var field = builder.Field(metadata, method.Definition);
            var type = (CLRType)method.AppDomain.GetType(field.DeclaringType, owner, method);
            indices.AddField(type, type.GetFieldIndex(field), id);
        }

        void Resolve(OpCodeR op)
        {
            switch (op.Code)
            {
                case OpCodeREnum.Box: case OpCodeREnum.Unbox: case OpCodeREnum.Unbox_Any:
                case OpCodeREnum.Unbox_NullableFrame: case OpCodeREnum.Isinst: case OpCodeREnum.Castclass:
                case OpCodeREnum.Newarr: case OpCodeREnum.Initobj: case OpCodeREnum.Ldobj:
                case OpCodeREnum.Stobj: case OpCodeREnum.Cpobj:
                    ResolveType(op.Operand); break;
                case OpCodeREnum.Ldtoken when op.Operand == 1:
                case OpCodeREnum.EnterCatch:
                    ResolveType(op.Operand2); break;
                case OpCodeREnum.Ldtoken when op.Operand == 0:
                    ResolveType(op.Operand4); break;
                case OpCodeREnum.Ldfld: case OpCodeREnum.Stfld:
                    Field(op.Operand2); break;
                case OpCodeREnum.Ldflda:
                    if (ResolveType(op.Operand) is CLRType clr && clr.StructStorage != StructStorage.Inline)
                        Field(op.Operand2);
                    break;
                case OpCodeREnum.Ldsfld: case OpCodeREnum.Stsfld:
                    if (ResolveType(op.Operand2) is CLRType) Field(op.Operand3);
                    break;
                case OpCodeREnum.Ldsflda:
                    ResolveType(op.Operand);
                    if (ResolveType(op.Operand3) is CLRType) Field(op.Operand2);
                    break;
                case OpCodeREnum.Ldstr:
                    if ((uint)op.Operand2 >= (uint)builder.Assembly.StringCount) throw new InvalidDataException();
                    break;
                case OpCodeREnum.Call: case OpCodeREnum.Callvirt: case OpCodeREnum.Callvirt_IL:
                case OpCodeREnum.Callvirt_CLR: case OpCodeREnum.Newobj: case OpCodeREnum.EventAdd:
                case OpCodeREnum.EventRemove: case OpCodeREnum.Ldftn: case OpCodeREnum.Ldvirtftn:
                case OpCodeREnum.Ldtoken when op.Operand == 2:
                    int id = op.Operand2;
                    if ((uint)id >= builder.Assembly.MethodReferences.Length) throw new InvalidDataException();
                    var target = indices.Methods[id];
                    if (target == null)
                    {
                        target = resolver.ResolveCallTarget(op, builder.MethodAt(id, method.Definition), out _)
                            ?? throw new MissingMethodException();
                        indices.AddMethod(target, id);
                    }
                    if (target.IsDelegateInvoke && (op.Code == OpCodeREnum.Call || op.Code == OpCodeREnum.Callvirt ||
                        op.Code == OpCodeREnum.Callvirt_CLR || op.Code == OpCodeREnum.Callvirt_IL))
                        (delegates ??= new Dictionary<int, IMethod>()).Add(op.Operand, target);
                    break;
            }
        }

        int mapIndex;
        NeoCallParamMap Map()
        {
            int flags = ReadByte();
            if (flags > 31) throw new InvalidDataException();
            var m = new NeoCallParamMap {
                TemporaryResult = (flags & 1) != 0, ForwardResult = (flags & 2) != 0,
                InterfaceSources = Items(Slot),
                PrimitiveSrc = Indices(), PrimitiveDst = Indices(), PrimitiveSize = Indices(),
                RefSrc = Indices(), RefDst = Indices(), NewobjScratch = Slot()
            };
            if (m.PrimitiveSrc?.Length != m.PrimitiveDst?.Length || m.PrimitiveSrc?.Length != m.PrimitiveSize?.Length ||
                m.RefSrc?.Length != m.RefDst?.Length) throw new InvalidDataException();
            if ((flags & 8) != 0) m.NewobjLayout = TypeId().NeoValueLayout;
            if ((flags & 16) != 0) m.RedirectReceiverScratch = Slot();
            m.RedirectReceiverOffset = Signed();
            m.NewobjArgumentRefCount = Number();
            m.ManagedArgumentCount = Number();
            m.ValueArguments = Items(() => (TypeId().NeoValueLayout, Slot(), Signed()));
            if ((flags & 4) != 0)
                m.DelegateLayout = new NeoDelegateLayout(Items(Slot), Items(ReadBoolean), Number(), Signed(),
                    ReadBoolean(), ReadBoolean(), delegates[mapIndex] is CLRMethod clr
                        ? method.AppDomain.DelegateManager.GetNativeInvoker(clr) : null);
            mapIndex++;
            return m;
        }

        CompiledFrame Decode(MethodMetadata info)
        {
            var code = info.ReadInstructions(this);
            lock (builder)
                foreach (var op in code) Resolve(op);
            var f = new CompiledFrame {
                NeoExecuteBody = code, StackRegisterCount = Number(), TotalStructSize = Number(), TotalRefSize = Number(),
                ParamPrimitiveSize = Number(), ParamReferenceCount = Number(), LocalsPrimitiveSize = Number(),
                LocalsReferenceCount = Number(), ReturnPrimitiveSize = Number(), ReturnRefCount = Number(),
            };
#if DEBUG
            f.MaxOutgoingBytes = Number();
#else
            Number();
#endif
            f.ReturnsByRef = ReadBoolean();
            f.NeoReturnLayout = TypeId()?.NeoValueLayout;
            f.LocalInfos = Items(Slot);
            f.ParamInfos = Items(Slot);
            f.LocalIsReference = Items(ReadBoolean);
            f.LocalTypes = Items(TypeId);
            f.NeoValueLayouts = Items(() => TypeId()?.NeoValueLayout);
            f.NeoCallParams = Items(Map);
            f.NeoDependencies = Items(Number);
            // Call-site lists have no role once the final opcodes are published.
            var redirections = Items(Number);
            var virtualCalls = Items(Number);
            f.SwitchTargets = new Dictionary<int,int[]>();
            f.NeoExceptionHandlers = Items(() => {
                var h = new ExceptionHandler {
                    HandlerType = (ExceptionHandlerType)ReadByte(), CatchType = TypeId(),
                    TryStart = Number(), TryEnd = Number(), HandlerStart = Number(), HandlerEnd = Number(),
                    FilterStart = Signed(), ExceptionOffset = Signed(), ExceptionRefOffset = Signed()
                };
                if (h.HandlerType > ExceptionHandlerType.Filter || (h.HandlerType == ExceptionHandlerType.Catch) != (h.CatchType != null) ||
                    h.TryStart > h.TryEnd || h.TryEnd >= code.Length || h.HandlerStart > h.HandlerEnd || h.HandlerEnd >= code.Length ||
                    h.HandlerType == ExceptionHandlerType.Filter && (h.FilterStart <= h.TryEnd || h.FilterStart >= h.HandlerStart))
                    throw new InvalidDataException();
                return h;
            });
            for (int i = Number(); i > 0; i--)
            {
                int key = Signed();
                var targets = Items(Number);
                foreach (int target in targets) if (target >= code.Length) throw new InvalidDataException();
                f.SwitchTargets.Add(key, targets);
            }
            if (method.DebugSymbols != null)
            {
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                var addresses = Items(Number);
                if (addresses != null)
                {
                    if (addresses.Length != info.SymbolLength + 1 || addresses[0] != 0 ||
                        addresses[info.SymbolLength] != code.Length) throw new InvalidDataException();
                    for (int i = 1; i < addresses.Length; i++)
                        if (addresses[i] < addresses[i - 1]) throw new InvalidDataException();
                    method.SetSymbolAddresses(addresses);
                }
                f.DebugLocalMoves = new List<(int,int,int)>(Items(() => (Signed(), Signed(), Signed())));
                if (f.NeoCallParams != null)
                    foreach (ref var map in f.NeoCallParams.AsSpan())
                    {
                        map.SourceRegisters = Items(() => checked((short)Signed()));
                        map.Destinations = Items(Slot);
                    }
#else
                BaseStream.Position = BaseStream.Length;
#endif
            }
            if (BaseStream.Position != BaseStream.Length) throw new InvalidDataException();
            foreach (var op in code)
            {
                if ((op.Code == OpCodeREnum.Call || op.Code == OpCodeREnum.Callvirt ||
                    op.Code == OpCodeREnum.Callvirt_CLR || op.Code == OpCodeREnum.Callvirt_IL ||
                    op.Code == OpCodeREnum.Newobj) &&
                    (f.NeoCallParams == null || (uint)op.Operand >= f.NeoCallParams.Length))
                    throw new InvalidDataException();
                if (op.Code == OpCodeREnum.Switch && !f.SwitchTargets.ContainsKey(op.Operand) ||
                    (Optimizer.IsBranching(op.Code) || op.Code == OpCodeREnum.Leave || op.Code == OpCodeREnum.Leave_S) &&
                    (uint)op.Operand >= code.Length ||
                    Optimizer.IsIntermediateBranching(op.Code) && (uint)op.Operand4 >= code.Length)
                    throw new InvalidDataException();
            }
            foreach (int id in f.NeoDependencies)
                if (id >= builder.Assembly.MethodReferences.Length || !(indices.Methods[id] is ILMethod))
                    throw new InvalidDataException();
            foreach (int pc in redirections)
                if (pc >= code.Length || code[pc].Code != OpCodeREnum.Call && code[pc].Code != OpCodeREnum.Callvirt_CLR)
                    throw new InvalidDataException();
            if (virtualCalls != null)
                foreach (int pc in virtualCalls)
                {
                    if (pc >= code.Length || code[pc].Code != OpCodeREnum.Callvirt &&
                        code[pc].Code != OpCodeREnum.Callvirt_IL && code[pc].Code != OpCodeREnum.Callvirt_CLR)
                        throw new InvalidDataException();
                    ref var op = ref code[pc];
                    int receiver = op.Operand4 & unchecked((int)0xffff0000);
                    JITCompiler.InitializeCallvirtDispatch(ref op, indices.Methods[op.Operand2]);
                    op.Operand4 |= receiver;
                }
            JITCompiler.BindClrRedirections(code, redirections, indices.Methods);
            return f;
        }
    }
}
#endif
