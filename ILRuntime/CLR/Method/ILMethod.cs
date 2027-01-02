using System;
using ILRuntime.Metadata;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Reflection;

using ILRuntime.Mono.Cecil;
using ILRuntime.Runtime;
using ILRuntime.Runtime.Intepreter.OpCodes;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Intepreter.RegisterVM;
using ILRuntime.Runtime.Debugger;
using ILRuntime.CLR.TypeSystem;
using ILRuntime.Reflection;
using ILRuntime.Hybrid;
using System.Diagnostics;
namespace ILRuntime.CLR.Method
{
    public sealed class ILMethod : IMethod
    {
        OpCode[] body;
        OpCodeR[] bodyRegister;
        volatile int[] symbolAddresses;
        bool symbolFixed;
        MethodReference reference;
        MethodDefinition def;
        List<IType> parameters;
        ILRuntime.Runtime.Enviorment.AppDomain appdomain;
        ILType declaringType;
#if ENABLE_NEO_MODE
        internal NeoModuleIndices ModuleIndices => declaringType.ModuleIndices;
        internal IMethod[] NeoMethods => ModuleIndices.Methods;

        // A caller needs only the closed signature, even for mutually recursive methods.
        internal sealed class NeoParameterLayout
        {
            internal readonly StackSlotInfo[] Slots;
            internal readonly int Bytes, References;

            internal NeoParameterLayout(ILMethod method)
            {
                int count = method.ParameterCount + (method.HasThis ? 1 : 0);
                Slots = count == 0 ? Array.Empty<StackSlotInfo>() : new StackSlotInfo[count];
                int bytes = 0, references = 0, position = 0;
                if (method.HasThis)
                {
                    IType receiver = method.declaringType;
                    if (receiver.IsValueType) receiver = receiver.MakeByRefType();
                    Slots[position++] = JITCompiler.AllocateNeoFrameSlot(receiver, ref bytes, ref references, method.appdomain);
                }
                for (int i = 0; i < method.ParameterCount; i++)
                {
                    // Delegate constructors receive the method object in the function pointer slot.
                    var parameter = method.IsConstructor && method.declaringType.IsDelegate && i == 1
                        ? method.appdomain.ObjectType : method.Parameters[i];
                    Slots[position++] = JITCompiler.AllocateNeoFrameSlot(parameter, ref bytes, ref references, method.appdomain);
                }
                Bytes = bytes;
                References = references;
            }
        }

        NeoParameterLayout neoParameters;
        internal NeoParameterLayout NeoParameters => neoParameters ??= new NeoParameterLayout(this);
#endif
        ExceptionHandler[] exceptionHandler, exceptionHandlerR;
        KeyValuePair<string, IType>[] genericParameters;
        IType[] genericArguments;
        ILMethod genericDefinition;
        Dictionary<int, int[]> jumptables, jumptablesR;
        bool isDelegateInvoke;
        bool isEventAdd, isEventRemove;
        int eventFieldIndex;
        bool jitPending;
        ILRuntimeMethodInfo refletionMethodInfo;
        ILRuntimeConstructorInfo reflectionCtorInfo;
        int paramCnt, localVarCnt, stackRegisterCnt;
        int jitFlags;
        bool jitOnDemand;
        bool jitImmediately;
        int warmupCounter = 0;
        Mono.Collections.Generic.Collection<Mono.Cecil.Cil.VariableDefinition> variables;
        int hashCode = -1;
        Runtime.Intepreter.RegisterVM.CompiledFrame compiledFrame;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
        bool isDebuggerStepThrough;
#endif
        static int instance_id = 0x10000000;
        MethodPatchContext patchCtx;

        const int JITWarmUpThreshold = 10;

        public bool Compiling { get; set; }

        // Diagnostic access must never run the lazy getters or advance the JIT threshold.
        internal Runtime.Intepreter.RegisterVM.CompiledFrame DiagnosticFrame => compiledFrame;
        internal OpCode[] DiagnosticStackBody => body;
        internal void CompileForInspection()
        {
            if (Compiling) throw new InvalidOperationException("Compilation already in progress.");
#if ENABLE_NEO_MODE
            InitCodeBody(true);
#else
            InitCodeBody(Template?.Info.IsRegisterVM ?? jitImmediately);
#endif
        }

        public bool IsRegisterBodyReady
        {
            get
            {
#if ENABLE_NEO_MODE
                return compiledFrame.NeoExecuteBody != null;
#else
                return bodyRegister != null;
#endif
            }
        }

        public MethodDefinition Definition { get { return def; } }

        internal MethodReference MethodReference { get { return reference; } }

        public Dictionary<int, int[]> JumpTables { get { return jumptables; } }
        public Dictionary<int, int[]> JumpTablesRegister { get { return jumptablesR; } }

        internal Dictionary<int, RegisterVMSymbol> RegisterVMSymbols
        {
            get
            {
                var address = symbolAddresses;
                if (compiledFrame.Symbols == null && symbolFixed)
                {
                    System.Threading.Interlocked.CompareExchange(ref compiledFrame.Symbols, DebugSymbols.Bind(this, address), null);
                    symbolAddresses = null;
                }
                return compiledFrame.Symbols;
            }
        }

        internal int DefinitionIndex { get; }
        internal MethodBodyData Template => declaringType.PrecompiledBodies?[DefinitionIndex];
        internal EmbeddedSymbols DebugSymbols => declaringType.DebugSymbols;
        internal void EnsureSource() => DebugSymbols?.EnsureSource(this);

        // Lowering changes PCs separately for each closed method. Only retain the
        // boundaries until the first lookup has built the final register map.
        bool TrackSymbolAddresses => DebugSymbols != null
#if ENABLE_NEO_MODE
            || appdomain.OfflineFrame?.Calls != null
#endif
            ;
        internal int[] SymbolAddresses => symbolAddresses;
        internal void SetSymbolAddresses(int[] address)
        {
            if (TrackSymbolAddresses) symbolAddresses = address;
        }

        internal void RemoveSymbolAddress(int pc, int oldLength)
        {
            if (!TrackSymbolAddresses) return;
            symbolAddresses ??= Enumerable.Range(0, oldLength + 1).ToArray();
            for (int i = 0; i < symbolAddresses.Length; i++)
                if (symbolAddresses[i] > pc) symbolAddresses[i]--;
        }

        internal bool HasSourceInstructions
        {
            get
            {
                EnsureSource();
                return def.Body.Instructions.Count != 0;
            }
        }

        internal int JITFlags { get { return jitFlags; } }

        internal bool IsRegisterVMSymbolFixed { get { return symbolFixed; } }

        internal IDelegateAdapter DelegateAdapter { get; set; }

        int startLine, endLine;
        internal int StartLine { get { EnsureLineRange(); return startLine; } }
        internal int EndLine { get { EnsureLineRange(); return endLine; } }

        void EnsureLineRange()
        {
            if (startLine != -1) return;
            EnsureSource();
            int first = int.MaxValue, last = 0;
            foreach (var point in def.DebugInformation.SequencePoints)
            {
                if (point.IsHidden) continue;
                first = Math.Min(first, point.StartLine);
                last = Math.Max(last, point.EndLine);
            }
            endLine = last;
            startLine = first == int.MaxValue ? 0 : first;
        }

        public ILRuntime.Runtime.Enviorment.AppDomain AppDomain { get { return appdomain; } }

        public MethodInfo ReflectionMethodInfo
        {
            get
            {
                if (IsConstructor)
                    throw new NotSupportedException();
                if (refletionMethodInfo == null)
                    refletionMethodInfo = new ILRuntimeMethodInfo(this);
                return refletionMethodInfo;
            }
        }

        public ConstructorInfo ReflectionConstructorInfo
        {
            get
            {
                if (!IsConstructor)
                    throw new NotSupportedException();
                if (reflectionCtorInfo == null)
                    reflectionCtorInfo = new ILRuntimeConstructorInfo(this);
                return reflectionCtorInfo;
            }
        }

        internal ExceptionHandler[] ExceptionHandler
        {
            get
            {
                return exceptionHandler;
            }
        }

        internal ExceptionHandler[] ExceptionHandlerRegister
        {
            get
            {
                return exceptionHandlerR;
            }
        }

        public string Name
        {
            get
            {
                return def.Name;
            }
        }

        public IType DeclearingType
        {
            get
            {
                return declaringType;
            }
        }

        public bool HasThis
        {
            get
            {
                return def.HasThis;
            }
        }
        public int GenericParameterCount
        {
            get
            {
                if (IsGenericInstance)
                    return 0;
                return def.GenericParameters.Count;
            }
        }
        public bool IsGenericInstance
        {
            get
            {
                return genericParameters != null;
            }
        }
        public Mono.Collections.Generic.Collection<Mono.Cecil.Cil.VariableDefinition> Variables
        {
            get
            {
                return variables;
            }
        }

        public KeyValuePair<string, IType>[] GenericArguments { get { return genericParameters; } }

        public IType[] GenericArugmentsArray { get { return genericArguments; } }

        public ILMethod GenericDefinition { get { return genericDefinition; } }

#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
        public bool IsDebuggerStepThrough { get { return isDebuggerStepThrough; } }
#endif
        public bool ShouldUseRegisterVM
        {
            get
            {
#if ENABLE_NEO_MODE
                // Bind a precompiled template or compile ordinary IL before the first invocation.
                if (compiledFrame.NeoExecuteBody == null && def.HasBody &&
                    (Template != null || def.Body.Instructions.Count > 0))
                    InitCodeBody(true);
                body = null;
                exceptionHandler = null;
                return true;
#else
                if (bodyRegister != null)
                {
                    body = null;
                    exceptionHandler = null;
                    return true;
                }
                else
                {
                    if (Template is MethodBodyData template)
                    {
                        if (!template.Info.IsRegisterVM) return false;
                        InitCodeBody(true);
                        return true;
                    }
                    if (def.HasBody && def.Body.Instructions.Count == 0)
                        return false;
                    if (jitImmediately)
                    {
                        InitCodeBody(true);
                        return true;
                    }
                    else
                    {
                        if (jitOnDemand)
                        {
                            warmupCounter++;
                            if (warmupCounter > JITWarmUpThreshold && !jitPending)
                            {
                                jitPending = true;
                                AppDomain.EnqueueJITCompileJob(this);
                            }
                        }
                        return false;
                    }
                }
#endif
            }
        }
        public ILMethod(MethodReference reference, MethodDefinition md, ILType type, ILRuntime.Runtime.Enviorment.AppDomain domain, int flags)
            : this(reference, md, type, domain, flags, type.TypeDefinition.Methods.IndexOf(md))
        {
        }

        internal ILMethod(MethodReference reference, MethodDefinition md, ILType type, ILRuntime.Runtime.Enviorment.AppDomain domain, int flags, int definitionIndex)
        {
            DefinitionIndex = definitionIndex;
            this.reference = reference;
            def = md;
            if (type.HasGenericParameter && !type.IsGenericInstance)
            {
                KeyValuePair<string, IType>[] gas = new KeyValuePair<string, IType>[type.TypeDefinition.GenericParameters.Count];
                for (int i = 0; i < gas.Length; i++)
                {
                    var gp = type.TypeDefinition.GenericParameters[i];
                    gas[i] = new KeyValuePair<string, IType>(gp.Name, new ILGenericParameterType(gp));
                }
                declaringType = (ILType)type.MakeGenericInstance(gas);
            }
            else
                declaringType = type;
            this.jitFlags = flags;
            if (def.ReturnType.IsGenericParameter)
            {
                ReturnType = FindGenericArgument(def.ReturnType.Name);
            }
            else
                ReturnType = domain.GetType(def.ReturnType, type, this);
            if (type.IsDelegate && def.Name == "Invoke")
                isDelegateInvoke = true;
            this.appdomain = domain;
            paramCnt = def.HasParameters ? def.Parameters.Count : 0;

            if (declaringType.IsGenericInstance)
            {
                if (reference is MethodDefinition)
                {
                    this.reference = new MethodReference(def.Name, ReturnType.ToTypeReference(appdomain.LoadedModules[0]), declaringType.TypeReference)
                    {
                        HasThis = def.HasThis,
                        ExplicitThis = def.ExplicitThis,
                        CallingConvention = def.CallingConvention
                    };
                    for (int i = 0; i < paramCnt; i++)
                    {
                        this.reference.Parameters.Add(new ParameterDefinition(Parameters[i].ToTypeReference(appdomain.LoadedModules[0])));
                    }
                }
            }
            if (def.HasCustomAttributes)
            {
                for (int i = 0; i < def.CustomAttributes.Count; i++)
                {
                    int f;
                    if (def.CustomAttributes[i].GetJITFlags(domain, out f))
                    {
                        this.jitFlags = f;
                        break;
                    }

#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
                    else if (def.CustomAttributes[i].AttributeType.Name == nameof(DebuggerStepThroughAttribute))
                    {
                        isDebuggerStepThrough = true;
                    }
#endif
                }
            }
            jitImmediately = (jitFlags & ILRuntimeJITFlags.JITImmediately) == ILRuntimeJITFlags.JITImmediately;
            jitOnDemand = (jitFlags & ILRuntimeJITFlags.JITOnDemand) == ILRuntimeJITFlags.JITOnDemand;
#if DEBUG && !DISABLE_ILRUNTIME_DEBUG
            if (def.HasBody && DebugSymbols != null)
            {
                localVarCnt = def.Body.Variables.Count;
                variables = def.Body.Variables;
                startLine = -1;
            }
            else if (def.HasBody && def.Body.Instructions.Count > 0)
            {
                var sp = GetValidSequence(0, 1);
                if (sp != null)
                {
                    startLine = sp.StartLine;
                    sp = GetValidSequence(def.Body.Instructions.Count - 1, -1);
                    if (sp != null)
                    {
                        endLine = sp.EndLine;
                    }
                }
            }
#endif
        }

        public void FixRegisterVMSymbol()
        {
            if (!symbolFixed && compiledFrame.Symbols != null)
            {
                symbolFixed = true;
                JITCompiler.FixSymbol(compiledFrame.Symbols);
            }
        }

        Mono.Cecil.Cil.SequencePoint GetValidSequence(int startIdx, int dir)
        {
            var seqMapping = def.DebugInformation.GetSequencePointMapping();
            var cur = DebugService.FindSequencePoint(def.Body.Instructions[startIdx], seqMapping);
            while (cur != null && cur.StartLine == 0x0feefee)
            {
                startIdx += dir;
                if (startIdx >= 0 && startIdx < def.Body.Instructions.Count)
                {
                    cur = DebugService.FindSequencePoint(def.Body.Instructions[startIdx], seqMapping);
                }
                else
                    break;
            }

            return cur;
        }

        public IType FindGenericArgument(string name, bool findDeclaringType= true)
        {
            IType res = findDeclaringType ? declaringType.FindGenericArgument(name) : null;
            if ((res == null) && genericParameters != null)
            {
                foreach (var i in genericParameters)
                {
                    if (i.Key == name)
                        return i.Value;
                }
            }
            if (res == null && def.HasGenericParameters)
            {
                bool found = false;
                TypeReference pt = null;
                foreach (var j in def.GenericParameters)
                {
                    if (j.Name == name)
                    {
                        found = true;
                        pt = j;
                        break;
                    }
                }
                if (found)
                {
                    res = new ILGenericParameterType(pt);
                }
            }
            return res;
            
        }

        internal OpCode[] Body
        {
            get
            {
                if (body == null)
                    InitCodeBody(false);
                return body;
            }
        }

        internal void SetMethodPatchContext(MethodPatchContext context)
        {
            this.patchCtx = context;
        }

        internal void SetBodyAndJumptables(OpCode[] body, Dictionary<int, int[]> jumptables)
        {
            if (def.HasBody)
            {
                localVarCnt = def.Body.Variables.Count;
                variables = def.Body.Variables;
#if !DEBUG || DISABLE_ILRUNTIME_DEBUG
                def.Body = null;
#endif
            }
            this.body = body;
            this.jumptables = jumptables;
        }

        internal void SetExceptionHandler(ExceptionHandler[] handlers)
        {
            this.exceptionHandler = handlers;
        }

        internal OpCodeR[] BodyRegister
        {
            get
            {
#if ENABLE_NEO_MODE
                // Neo mode proxies through CompiledFrame.CodeBody so callers (inliner,
                // debugger, prewarm) share Legacy's "null means unavailable" contract.
                // CodeBody is released post-JIT for methods above the inline threshold,
                // so a non-null NeoExecuteBody + null CodeBody legitimately reports null.
                if (compiledFrame.NeoExecuteBody == null)
                    InitCodeBody(true);
                return compiledFrame.CodeBody;
#else
                if (bodyRegister == null)
                    InitCodeBody(true);
                return bodyRegister;
#endif
            }
        }

        public bool HasBody
        {
            get
            {
                return body != null;
            }
        }

        public int LocalVariableCount
        {
            get
            {
                return localVarCnt;
            }
        }

        public int StackRegisterCount
        {
            get
            {
                return stackRegisterCnt;
            }
        }

        internal ref readonly Runtime.Intepreter.RegisterVM.CompiledFrame CompiledFrame
        {
            get
            {
#if ENABLE_NEO_MODE
                if (compiledFrame.NeoExecuteBody == null)
#else
                if (compiledFrame.CodeBody == null)
#endif
                {
                    InitCodeBody(true);
                }
                return ref compiledFrame;
            }
        }

        public bool IsConstructor
        {
            get
            {
                return def.IsConstructor;
            }
        }

        public bool IsVirtual
        {
            get
            {
                return def.IsVirtual;
            }
        }

        public bool IsDelegateInvoke
        {
            get
            {
                return isDelegateInvoke;
            }
        }

        public bool IsEventAdd
        {
            get
            {
                return isEventAdd;
            }
        }

        public bool IsEventRemove
        {
            get
            {
                return isEventRemove;
            }
        }

        public int EventFieldIndex
        {
            get { return eventFieldIndex; }
        }

        public bool IsStatic
        {
            get { return def.IsStatic; }
        }

        public int ParameterCount
        {
            get
            {
                return paramCnt;
            }
        }


        public List<IType> Parameters
        {
            get
            {
                if (parameters == null)
                {
                    InitParameters();
                }
                return parameters;
            }
        }

        public IType ReturnType
        {
            get;
            private set;
        }

        string signatureString;
        public string SignatureString
        {
            get
            {
                if (signatureString == null)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.Append(Name);
                    sb.Append('|');
                    sb.Append(GenericParameterCount);
                    sb.Append('(');
                    var ps = Parameters;
                    if (ps != null)
                    {
                        for (int i = 0; i < ps.Count; i++)
                        {
                            if (i > 0)
                                sb.Append(',');
                            sb.Append(ps[i] != null ? ps[i].FullName : string.Empty);
                        }
                    }
                    sb.Append(")->");
                    sb.Append(ReturnType != null ? ReturnType.FullName : string.Empty);
                    signatureString = sb.ToString();
                }
                return signatureString;
            }
        }

        public void Prewarm(bool recursive)
        {
            HashSet<ILMethod> alreadyPrewarmed = null;
            if (recursive)
            {
                alreadyPrewarmed = new HashSet<ILMethod>();
            }
            Prewarm(alreadyPrewarmed);
        }

        void PrewarmBody(HashSet<ILMethod> alreadyPrewarmed)
        {
            //当前方法用到的IType，提前InitializeMethods()。各个子调用，提前InitParameters()
            var body = Body;

            foreach (var ins in body)
            {
                switch (ins.Code)
                {
                    case OpCodeEnum.Call:
                    case OpCodeEnum.Newobj:
                    case OpCodeEnum.Ldftn:
                    case OpCodeEnum.Ldvirtftn:
                    case OpCodeEnum.Callvirt:
                        {
                            var m = appdomain.GetMethod(ins.TokenInteger);
                            if (m is ILMethod)
                            {
                                ILMethod ilm = (ILMethod)m;
                                //如果参数alreadyPrewarmed不为空，则不仅prewarm当前方法，还会递归prewarm所有子调用
                                //如果参数alreadyPrewarmed为空，则只prewarm当前方法
                                if (alreadyPrewarmed != null)
                                {
                                    ilm.Prewarm(alreadyPrewarmed);
                                }
                            }
                            else if (m is CLRMethod)
                            {
                                CLRMethod clrm = (CLRMethod)m;
                                ILRuntime.CLR.Utils.Extensions.GetTypeFlags(clrm.DeclearingType.TypeForCLR);
                            }
                        }
                        break;
                    case OpCodeEnum.Ldfld:
                    case OpCodeEnum.Stfld:
                    case OpCodeEnum.Ldflda:
                    case OpCodeEnum.Ldsfld:
                    case OpCodeEnum.Ldsflda:
                    case OpCodeEnum.Stsfld:
                    case OpCodeEnum.Ldtoken:
                        {
                            //提前InitializeBaseType()
                            var t = appdomain.GetType((int)(ins.TokenLong >> 32));
                            if (t != null)
                            {
                                var baseType = t.BaseType;
                            }
                        }
                        break;
                }
            }
        }

        void PrewarmBodyRegister(HashSet<ILMethod> alreadyPrewarmed)
        {
            //当前方法用到的IType，提前InitializeMethods()。各个子调用，提前InitParameters()
            var body = BodyRegister;
            if (body == null)
                return;

            foreach (var ins in body)
            {
                switch (ins.Code)
                {
                    case OpCodeREnum.Call:
                    case OpCodeREnum.Newobj:
                    case OpCodeREnum.Ldftn:
                    case OpCodeREnum.Ldvirtftn:
                    case OpCodeREnum.Callvirt:
                        {
                            var m = appdomain.GetMethod(ins.Operand);
                            if (m is ILMethod)
                            {
                                ILMethod ilm = (ILMethod)m;
                                //如果参数alreadyPrewarmed不为空，则不仅prewarm当前方法，还会递归prewarm所有子调用
                                //如果参数alreadyPrewarmed为空，则只prewarm当前方法
                                if (alreadyPrewarmed != null)
                                {
                                    ilm.Prewarm(alreadyPrewarmed);
                                }
                            }
                            else if (m is CLRMethod)
                            {
                                CLRMethod clrm = (CLRMethod)m;
                                ILRuntime.CLR.Utils.Extensions.GetTypeFlags(clrm.DeclearingType.TypeForCLR);
                            }
                        }
                        break;
                    case OpCodeREnum.Ldfld:
                    case OpCodeREnum.Stfld:
                    case OpCodeREnum.Ldflda:
                    case OpCodeREnum.Ldsfld:
                    case OpCodeREnum.Ldsflda:
                    case OpCodeREnum.Stsfld:
                    case OpCodeREnum.Ldtoken:
                        {
                            //提前InitializeBaseType()
                            var t = appdomain.GetType((int)(ins.OperandLong >> 32));
                            if (t != null)
                            {
                                var baseType = t.BaseType;
                            }
                        }
                        break;
                }
            }
        }
        private void Prewarm(HashSet<ILMethod> alreadyPrewarmed)
        {
            if (alreadyPrewarmed != null && alreadyPrewarmed.Add(this) == false)
                return;
            if (GenericParameterCount > 0 && !IsGenericInstance)
                return;
#if ENABLE_NEO_MODE
            if (!def.HasBody || declaringType.HasGenericParameter) return;
            var dependencies = CompiledFrame.NeoDependencies;
            if (alreadyPrewarmed == null) return;
            var methods = NeoMethods;
            foreach (int index in dependencies)
                ((ILMethod)methods[index]).Prewarm(alreadyPrewarmed);
#else
            //当前方法用到的CLR局部变量，提前InitializeFields()、GetTypeFlags()
            for (int i = 0; i < LocalVariableCount; i++)
            {
                var v = Variables[i];
                var vt = v.VariableType;
                IType t;
                if (vt.IsGenericParameter)
                {
                    t = FindGenericArgument(vt.Name);
                }
                else
                {
                    t = appdomain.GetType(v.VariableType, DeclearingType, this);
                }
                if (t is CLRType)
                {
                    CLRType ct = (CLRType)t;
                    var fields = ct.Fields;
                    ILRuntime.CLR.Utils.Extensions.GetTypeFlags(ct.TypeForCLR);
                }
            }
            if (jitImmediately || jitOnDemand)
                PrewarmBodyRegister(alreadyPrewarmed);
            else
                PrewarmBody(alreadyPrewarmed);
#endif
        }

        internal void InitCodeBody(bool register)
        {
#if ENABLE_NEO_MODE
            try { InitCodeBodyCore(register); }
            catch
            {
                compiledFrame = default;
                symbolAddresses = null;
                exceptionHandlerR = null;
                Compiling = false;
                throw;
            }
#else
            InitCodeBodyCore(register);
#endif
        }

        void InitCodeBodyCore(bool register)
        {
            if (def.HasBody)
            {
                localVarCnt = def.Body.Variables.Count;
                if (Template is MethodBodyData template)
                {
#if ENABLE_NEO_MODE
                    if (template.Info.BodyLength != 0 && !template.Info.RequiresBinding)
                    {
                        var builder = template.Pending;
                        using var reader = new FrameReader(builder.Assembly.OpenBody(template.Info), this, builder);
                        compiledFrame = reader.Restore(template.Info);
                        Compiling = false;
                    }
                    else
#endif
                    {
                        template.EnsureBound();
                        if (!template.Info.IsRegisterVM)
                        {
                            BindStackTemplate(template);
                            return;
                        }
                        if (!register) throw new InvalidOperationException("Precompiled template requires the register VM");
                        new JITCompiler(appdomain, declaringType, this).BindTemplate(template, ref compiledFrame);
                    }
                    symbolFixed = DebugSymbols != null;
                    stackRegisterCnt = compiledFrame.StackRegisterCount;
                    jumptablesR = compiledFrame.SwitchTargets;
#if ENABLE_NEO_MODE
                    exceptionHandlerR = compiledFrame.NeoExceptionHandlers;
#else
                    exceptionHandlerR = compiledFrame.TemplateHandlers;
                    bodyRegister = compiledFrame.CodeBody;
#endif
                    variables = def.Body.Variables;
                    return;
                }
                bool hasInstruction = def.Body.Instructions.Count > 0;
#if ILRUNTIME_PRECOMPILED_ONLY
                if (hasInstruction) throw new NotSupportedException("IL compilation disabled in this client");
#endif
                var addr = new Dictionary<Mono.Cecil.Cil.Instruction, int>();
                bool noRelease = false;
                if (register && hasInstruction)
                {
                    JITCompiler jit = new JITCompiler(appdomain, declaringType, this);
                    jit.Compile(addr, ref compiledFrame);
#if !ENABLE_NEO_MODE
                    bodyRegister = compiledFrame.CodeBody;
#endif
                    stackRegisterCnt = compiledFrame.StackRegisterCount;
                    jumptablesR = compiledFrame.SwitchTargets;
                }
                else
                {
                    if (hasInstruction)
                        InitStackCodeBody(addr);
                    else if(declaringType.IsGenericInstance)
                    {
                        var gd = declaringType.GetGenericDefinition();
                        var mi = gd.GetMethodByGenericDefinition(this);
                        if (mi.patchCtx.IsValid)
                        {
                            mi.patchCtx.GenerateCodeBody(declaringType.TypeReference, this, appdomain);
                            return;
                        }
                        else
                            body = new OpCode[0];
                    }
                    if (jitOnDemand)
                        noRelease = bodyRegister == null;
                }
#if ENABLE_NEO_MODE
                if (register) exceptionHandlerR = compiledFrame.NeoExceptionHandlers;
                else
#endif
                if (def.Body.ExceptionHandlers.Count > 0)
                {
                    ExceptionHandler[] ehs;
                    if (register)
                    {
                        if (exceptionHandlerR == null)
                            exceptionHandlerR = new Method.ExceptionHandler[def.Body.ExceptionHandlers.Count];
                        ehs = exceptionHandlerR;
                    }
                    else
                    {
                        if (exceptionHandler == null)
                            exceptionHandler = new Method.ExceptionHandler[def.Body.ExceptionHandlers.Count];
                        ehs = exceptionHandler;
                    }

                    for (int i = 0; i < def.Body.ExceptionHandlers.Count; i++)
                    {
                        var eh = def.Body.ExceptionHandlers[i];
                        ExceptionHandler e = new ExceptionHandler();
                        e.HandlerStart = addr[eh.HandlerStart];
                        e.HandlerEnd = eh.HandlerEnd != null ? addr[eh.HandlerEnd] - 1 : def.Body.Instructions.Count - 1;
                        e.TryStart = addr[eh.TryStart];
                        e.TryEnd = addr[eh.TryEnd] - 1;
                        switch (eh.HandlerType)
                        {
                            case Mono.Cecil.Cil.ExceptionHandlerType.Catch:
                                e.CatchType = appdomain.GetType(eh.CatchType, declaringType, this);
                                e.HandlerType = ExceptionHandlerType.Catch;
                                break;
                            case Mono.Cecil.Cil.ExceptionHandlerType.Finally:
                                e.HandlerType = ExceptionHandlerType.Finally;
                                break;
                            case Mono.Cecil.Cil.ExceptionHandlerType.Fault:
                                e.HandlerType = ExceptionHandlerType.Fault;
                                break;
#if ENABLE_NEO_MODE
                            // Binding generation walks the stack representation even for Neo methods.
                            case Mono.Cecil.Cil.ExceptionHandlerType.Filter:
                                e.HandlerType = ExceptionHandlerType.Filter;
                                e.FilterStart = addr[eh.FilterStart];
                                break;
#endif
                            default:
                                throw new NotImplementedException();
                        }
                        ehs[i] = e;
                    }
                    //Mono.Cecil.Cil.ExceptionHandlerType.
                }
                variables = def.Body.Variables;
#if !DEBUG || DISABLE_ILRUNTIME_DEBUG
                //Release Method body to save memory
                if(!noRelease)
                    def.Body = null;
#endif
            }
            else
            {
                body = new OpCode[0];
#if !ENABLE_NEO_MODE
                bodyRegister = new OpCodeR[0];
#endif
            }
        }

        void BindStackTemplate(MethodBodyData template)
        {
            variables = def.Body.Variables;
            var code = (OpCode[])template.Info.CodeBody.Clone();
            for (int i = 0; i < code.Length; i++)
            {
                var token = template.Bindings[i];
                if (token == null) continue;
                ref var op = ref code[i];
                if (op.Code == OpCodeEnum.Ldstr)
                {
                    op.TokenLong = appdomain.BindString(token, checked((int)op.TokenLong));
                }
                else if (token is int[] targets)
                {
                    (jumptables ??= new Dictionary<int, int[]>())[op.TokenInteger] = targets;
                }
                else
                {
                    op.TokenInteger = 0;
                    op.TokenLong = 0;
                    InitToken(ref op, token, null);
                    if (i > 0 && code[i - 1].Code == OpCodeEnum.Constrained)
                        code[i - 1].TokenLong = op.TokenInteger;
                }
            }
            var clauses = template.Info.ExceptionHandlers;
            if (clauses.Length > 0)
            {
                exceptionHandler = new ExceptionHandler[clauses.Length];
                for (int i = 0; i < clauses.Length; i++)
                {
                    var e = clauses[i];
                    exceptionHandler[i] = new ExceptionHandler {
                        HandlerType = (ExceptionHandlerType)e.HandlerType, TryStart = e.TryStart, TryEnd = e.TryEnd,
                        HandlerStart = e.HandlerStart, HandlerEnd = e.HandlerEnd,
                        CatchType = template.CatchTypes[i] == null ? null : appdomain.GetType(template.CatchTypes[i], declaringType, this)
                    };
                }
            }
            body = code;
        }

        void InitStackCodeBody(Dictionary<Mono.Cecil.Cil.Instruction, int> addr)
        {
            body = new OpCode[def.Body.Instructions.Count];
            for (int i = 0; i < body.Length; i++)
            {
                var c = def.Body.Instructions[i];
                OpCode code = new OpCode();
                code.Code = (OpCodeEnum)c.OpCode.Code;
                addr[c] = i;
                body[i] = code;
            }
            for (int i = 0; i < body.Length; i++)
            {
                var c = def.Body.Instructions[i];
                InitToken(ref body[i], c.Operand, addr);
                if (i > 0 && c.OpCode.Code == Mono.Cecil.Cil.Code.Callvirt && def.Body.Instructions[i - 1].OpCode.Code == Mono.Cecil.Cil.Code.Constrained)
                {
                    body[i - 1].TokenLong = body[i].TokenInteger;
                }
            }
        }

        unsafe void InitToken(ref OpCode code, object token, Dictionary<Mono.Cecil.Cil.Instruction, int> addr)
        {
            switch (code.Code)
            {
                case OpCodeEnum.Leave:
                case OpCodeEnum.Leave_S:
                case OpCodeEnum.Br:
                case OpCodeEnum.Br_S:
                case OpCodeEnum.Brtrue:
                case OpCodeEnum.Brtrue_S:
                case OpCodeEnum.Brfalse:
                case OpCodeEnum.Brfalse_S:
                //比较流程控制
                case OpCodeEnum.Beq:
                case OpCodeEnum.Beq_S:
                case OpCodeEnum.Bne_Un:
                case OpCodeEnum.Bne_Un_S:
                case OpCodeEnum.Bge:
                case OpCodeEnum.Bge_S:
                case OpCodeEnum.Bge_Un:
                case OpCodeEnum.Bge_Un_S:
                case OpCodeEnum.Bgt:
                case OpCodeEnum.Bgt_S:
                case OpCodeEnum.Bgt_Un:
                case OpCodeEnum.Bgt_Un_S:
                case OpCodeEnum.Ble:
                case OpCodeEnum.Ble_S:
                case OpCodeEnum.Ble_Un:
                case OpCodeEnum.Ble_Un_S:
                case OpCodeEnum.Blt:
                case OpCodeEnum.Blt_S:
                case OpCodeEnum.Blt_Un:
                case OpCodeEnum.Blt_Un_S:
                    code.TokenInteger = addr[(Mono.Cecil.Cil.Instruction)token];
                    break;
                case OpCodeEnum.Ldc_I4:
                    code.TokenInteger = (int)token;
                    break;
                case OpCodeEnum.Ldc_I4_S:
                    code.TokenInteger = (sbyte)token;
                    break;
                case OpCodeEnum.Ldc_I8:
                    code.TokenLong = (long)token;
                    break;
                case OpCodeEnum.Ldc_R4:
                    {
                        float val = (float)token;
                        code.TokenInteger = *(int*)&val;
                    }
                    break;
                case OpCodeEnum.Ldc_R8:
                    {
                        double val = (double)token;
                        code.TokenLong = *(long*)&val;
                    }
                    break;
                case OpCodeEnum.Stloc:
                case OpCodeEnum.Stloc_S:
                case OpCodeEnum.Ldloc:
                case OpCodeEnum.Ldloc_S:
                case OpCodeEnum.Ldloca:
                case OpCodeEnum.Ldloca_S:
                    {
                        Mono.Cecil.Cil.VariableDefinition vd = (Mono.Cecil.Cil.VariableDefinition)token;
                        code.TokenInteger = vd.Index;
                    }
                    break;
                case OpCodeEnum.Ldarg_S:
                case OpCodeEnum.Ldarg:
                case OpCodeEnum.Ldarga:
                case OpCodeEnum.Ldarga_S:
                case OpCodeEnum.Starg:
                case OpCodeEnum.Starg_S:
                    {
                        Mono.Cecil.ParameterDefinition vd = (Mono.Cecil.ParameterDefinition)token;
                        code.TokenInteger = vd.Index;
                        if (HasThis)
                            code.TokenInteger++;
                    }
                    break;
                case OpCodeEnum.Call:
                case OpCodeEnum.Newobj:
                case OpCodeEnum.Ldftn:
                case OpCodeEnum.Ldvirtftn:
                case OpCodeEnum.Callvirt:
                    {
                        try
                        {
                            bool invalidToken;
                            var m = appdomain.GetMethod(token, declaringType, this, out invalidToken);
                            if (m != null)
                            {
                                if (code.Code == OpCodeEnum.Callvirt && m is ILMethod)
                                {
                                    ILMethod ilm = (ILMethod)m;
                                    if (!ilm.def.IsAbstract && !ilm.def.IsVirtual && !ilm.DeclearingType.IsInterface)
                                        code.Code = OpCodeEnum.Call;
                                }
                                if (invalidToken)
                                    code.TokenInteger = m.GetHashCode();
                                else
                                    code.TokenInteger = token.GetHashCode();
                            }
                            else
                            {
                                //Cannot find method or the method is dummy
                                MethodReference _ref = (MethodReference)token;
                                int paramCnt = _ref.HasParameters ? _ref.Parameters.Count : 0;
                                if (_ref.HasThis)
                                    paramCnt++;
                                code.TokenLong = paramCnt;
                            }
                        }
                        catch(Exception e)
                        {
                            appdomain.CacheException(e);
                            MethodReference _ref = (MethodReference)token;
                            int paramCnt = _ref.HasParameters ? _ref.Parameters.Count : 0;
                            if (_ref.HasThis)
                                paramCnt++;
                            code.TokenLong = (long)paramCnt | ((long)e.GetHashCode() << 32);
                        }
                    }
                    break;
                case OpCodeEnum.Constrained:
                case OpCodeEnum.Box:
                case OpCodeEnum.Unbox_Any:
                case OpCodeEnum.Unbox:
                case OpCodeEnum.Initobj:
                case OpCodeEnum.Isinst:
                case OpCodeEnum.Newarr:
                case OpCodeEnum.Stobj:
                case OpCodeEnum.Ldobj:
                case OpCodeEnum.Castclass:
                    {
                        code.TokenInteger = GetTypeTokenHashCode(token);
                    }
                    break;
                case OpCodeEnum.Stfld:
                case OpCodeEnum.Ldfld:
                case OpCodeEnum.Ldflda:
                    {
                        code.TokenLong = appdomain.GetStaticFieldIndex(token, declaringType, this);
                    }
                    break;

                case OpCodeEnum.Stsfld:
                case OpCodeEnum.Ldsfld:
                case OpCodeEnum.Ldsflda:
                    {
                        code.TokenLong = appdomain.GetStaticFieldIndex(token, declaringType, this);
                    }
                    break;
                case OpCodeEnum.Ldstr:
                    {
                        long hashCode = appdomain.CacheString(token);
                        code.TokenLong = hashCode;
                    }
                    break;
                case OpCodeEnum.Ldtoken:
                    {
                        if (token is FieldReference)
                        {
                            code.TokenInteger = 0;
                            code.TokenLong = appdomain.GetStaticFieldIndex(token, declaringType, this);
                        }
                        else if (token is TypeReference)
                        {
                            code.TokenInteger = 1;
                            code.TokenLong = GetTypeTokenHashCode(token);
                        }
                        else
                            throw new NotImplementedException();
                    }
                    break;
                case OpCodeEnum.Switch:
                    {
                        PrepareJumpTable(token, addr);
                        code.TokenInteger = token.GetHashCode();
                    }
                    break;
            }
        }

        public void SetEventAddOrRemove(bool isEventAdd, bool isEventRemove, int fieldIdx)
        {
            this.isEventRemove = isEventRemove;
            this.isEventAdd = isEventAdd;
            eventFieldIndex = fieldIdx;
        }

        internal int GetTypeTokenHashCode(object token)
        {
            var t = appdomain.GetType(token, declaringType, this);
            bool isGenericParameter = CheckHasGenericParamter(token);
            if (t == null && isGenericParameter)
            {
                t = FindGenericArgument(((TypeReference)token).Name);
            }
            if (t != null)
            {
                if (t is ILType || isGenericParameter)
                {
                    appdomain.CacheType(t);
                    return t.GetHashCode();
                }
                else
                    return token.GetHashCode();
            }
            return 0;
        }

        bool CheckHasGenericParamter(object token)
        {
            if (token is TypeReference)
            {
                TypeReference _ref = ((TypeReference)token);
                if (_ref.IsArray)
                    return CheckHasGenericParamter(((ArrayType)_ref).ElementType);
                if (_ref.IsGenericParameter)
                    return true;
                if (_ref.IsGenericInstance)
                {
                    GenericInstanceType gi = (GenericInstanceType)_ref;
                    foreach(var i in gi.GenericArguments)
                    {
                        if (CheckHasGenericParamter(i))
                            return true;
                    }
                    return false;
                }
                else
                    return false;
            }
            else
                return false;
        }

        void PrepareJumpTable(object token, Dictionary<Mono.Cecil.Cil.Instruction, int> addr)
        {
            int hashCode = token.GetHashCode();

            if (jumptables == null)
                jumptables = new Dictionary<int, int[]>();
            if (jumptables.ContainsKey(hashCode))
                return;
            Mono.Cecil.Cil.Instruction[] e = token as Mono.Cecil.Cil.Instruction[];
            int[] addrs = new int[e.Length];
            for (int i = 0; i < e.Length; i++)
            {
                addrs[i] = addr[e[i]];
            }

            jumptables[hashCode] = addrs;
        }

        void InitParameters()
        {
            parameters = new List<IType>();
            foreach (var i in def.Parameters)
            {
                IType type = null;
                bool isByRef = false;
                bool isArray = false;
                int rank = 1;
                TypeReference pt = i.ParameterType;
                if (pt.IsByReference)
                {
                    isByRef = true;
                    pt = ((ByReferenceType)pt).ElementType;
                }
                if (pt.IsArray)
                {
                    isArray = true;
                    rank = ((ArrayType)pt).Rank;
                    pt = ((ArrayType)pt).ElementType;
                }
                if (pt.IsGenericParameter)
                {
                    type = FindGenericArgument(pt.Name);
                    if (type == null)
                    {
                        throw new NotSupportedException("Cannot find Generic Parameter " + pt.Name + " in " + def.FullName);
                    }
                }
                else
                    type = appdomain.GetType(pt, declaringType, this);

                if (isArray)
                    type = type.MakeArrayType(rank);
                if (isByRef)
                    type = type.MakeByRefType();
                parameters.Add(type);
            }
        }

        public IMethod MakeGenericMethod(IType[] genericArguments)
        {
            KeyValuePair<string, IType>[] genericParameters = new KeyValuePair<string, IType>[genericArguments.Length];
            for (int i = 0; i < genericArguments.Length; i++)
            {
                string name = def.GenericParameters[i].Name;
                IType val = genericArguments[i];
                genericParameters[i] = new KeyValuePair<string, IType>(name, val);
            }

            GenericInstanceMethod gim = new GenericInstanceMethod(reference);
            foreach (var i in genericArguments)
            {
                TypeReference tRef = null;
                if (i is ILType ilType)
                {
                    tRef = ilType.TypeReference;
                }
#if ENABLE_NEO_MODE
                else if (i is CLRType { IsNeoNullable: true } nullable)
                {
                    tRef = nullable.ToNeoNullableCecilType(appdomain.LoadedModules[0]);
                }
#endif
                else
                {
                    CLRType clrType = (CLRType)i;
                    tRef = appdomain.LoadedModules[0].ImportReference(clrType.TypeForCLR);
                }
                gim.GenericArguments.Add(tRef);
            }
            ILMethod m = new ILMethod(gim, def, declaringType, appdomain, jitFlags, DefinitionIndex);
            m.genericParameters = genericParameters;
            m.genericArguments = genericArguments;
            m.genericDefinition = this;
            if (m.def.ReturnType.IsGenericParameter)
            {
                m.ReturnType = m.FindGenericArgument(m.def.ReturnType.Name);
            }
#if ENABLE_NEO_MODE
            else if (m.def.ReturnType.ContainsGenericParameter)
            {
                m.ReturnType = appdomain.GetType(m.def.ReturnType, declaringType, m);
            }
#endif
            if(patchCtx.IsValid)
            {
                patchCtx.GenerateCodeBody(declaringType.TypeReference, m, appdomain);
            }
            return m;
        }

        string cachedName;
        public override string ToString()
        {
            if (cachedName == null)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(declaringType.FullName);
                sb.Append('.');
                sb.Append(Name);
                sb.Append('(');
                bool isFirst = true;
                if (parameters == null)
                    InitParameters();
                for (int i = 0; i < parameters.Count; i++)
                {
                    if (isFirst)
                        isFirst = false;
                    else
                        sb.Append(", ");
                    sb.Append(parameters[i].FullName);
                    sb.Append(' ');
                    sb.Append(def.Parameters[i].Name);
                }
                sb.Append(')');
                cachedName = sb.ToString();
            }
            return cachedName;
        }

        public override int GetHashCode()
        {
            if (hashCode == -1)
                hashCode = System.Threading.Interlocked.Add(ref instance_id, 1);
            return hashCode;
        }


        bool? isExtend;
        public bool IsExtend
        {
            get
            {
                if (isExtend == null)
                {
                    isExtend = this.IsExtendMethod();
                }
                return isExtend.Value;
            }
        }
    }
}
