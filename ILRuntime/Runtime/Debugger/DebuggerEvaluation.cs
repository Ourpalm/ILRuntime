using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using ILRuntime.Runtime.Intepreter;
using ILRuntime.Runtime.Debugger.Protocol;

namespace ILRuntime.Runtime.Debugger
{
    // A path starts at a paused local or a fully qualified runtime type.
    // Only the Host resolves stack addresses. They never come from a CLI request.
    sealed partial class DebuggerEvaluation
    {
        readonly DebugService service;
        Dictionary<int, object> references;
        int next;
        int thread, frame;
        StackFrameInfo context;
        internal volatile KeyValuePair<int, StackFrameInfo[]>[] Frames;

        public DebuggerEvaluation(DebugService service) { this.service = service; }

        public void SetFrames(KeyValuePair<int, StackFrameInfo[]>[] frames)
        {
            references?.Clear();
            Frames = frames;
            context = null;
        }

        struct Target
        {
            public object Value;
            public Type Type;
            public bool Static;
            public bool ConditionalNull;
            public BindingFlags Flags => BindingFlags.Public | BindingFlags.NonPublic |
                (Static ? BindingFlags.Static : BindingFlags.Instance);

            public Target(object value, Type declared = null)
            {
                Static = false;
                ConditionalNull = false;
                Value = value;
                if (value is ILTypeInstance il)
                {
                    Type = il.Type.ReflectionType;
                    Value = il.CLRInstance;
                }
                else if (value is Enviorment.CrossBindingAdaptorType adapter)
                    Type = adapter.ILInstance.Type.ReflectionType;
                else Type = value?.GetType() ?? declared;
            }

            public Target Member(string name)
            {
                if (!Static && Value == null) throw new NullReferenceException(name);
                var field = Type.GetField(name, Flags);
                if (field != null) return new Target(field.GetValue(Value), field.FieldType);
                var property = Type.GetProperty(name, Flags);
                if (property == null) throw new MissingMemberException(Type.FullName, name);
                return new Target(property.GetValue(Value, null), property.PropertyType);
            }

            public Target Call(string name, Target[] args)
            {
                if (!Static && Value == null) throw new NullReferenceException(name);
                var candidates = Type.GetMethods(Flags).Where(m => m.Name == name && !m.IsGenericMethod)
                    .Where(m => m.GetParameters().Length == args.Length)
                    .Where(m => m.GetParameters().Select((p, i) => args[i].Type == null
                        ? !p.ParameterType.IsValueType
                        : p.ParameterType == args[i].Type || p.ParameterType.IsAssignableFrom(args[i].Type)).All(x => x))
                    .ToArray();
                if (candidates.Length == 0) throw new MissingMethodException(Type.FullName, name);
                var exact = candidates.Where(m => m.GetParameters().Select((p,i) => p.ParameterType == args[i].Type).All(x => x)).ToArray();
                if (exact.Length == 1) candidates = exact;
                if (candidates.Length != 1) throw new AmbiguousMatchException(name);
                var method = candidates[0];
                return new Target(method.Invoke(Value, args.Select(a => a.Value).ToArray()), method.ReturnType);
            }
        }

        Target Root(string path)
        {
            var parts = path.Split('.');
            int i = 0;
            Target result;
            var local = context?.LocalVariables.SingleOrDefault(x => x.Name == parts[0]);
            if (local != null)
            {
                var info = service.ResolveVariable(thread, frame, new VariableReference {
                    Type = VariableTypes.Normal, Name = local.Name, Address = local.Address, ValueType = local.ValueObjType
                }, out object value);
                if (info.Type != VariableTypes.Normal) throw new InvalidOperationException(info.Value);
                result = new Target(value, local.ValueObjType);
                i = 1;
            }
            else
            {
                Type type = null;
                for (i = parts.Length; i > 0; i--)
                {
                    var name = string.Join(".", parts, 0, i);
                    type = service.AppDomain.GetType(name)?.ReflectionType;
                    if (type == null && imports != null)
                    {
                        foreach (var import in imports)
                        {
                            if (!string.IsNullOrEmpty(import.Alias) && import.Alias != parts[0]) continue;
                            var full = string.IsNullOrEmpty(import.Alias) ? import.Name + "." + name
                                : import.Name + name.Substring(parts[0].Length);
                            type = service.AppDomain.GetType(full)?.ReflectionType;
                            if (type != null) break;
                        }
                    }
                    if (type != null) break;
                }
                if (type != null) result = new Target { Static = true, Type = type };
                else
                {
                    if (context == null) throw new InvalidOperationException("Running eval needs a fully qualified static root: " + path);
                    var self = DebugService.GetThis(service.AppDomain.Intepreters[thread], frame, out var method);
                    result = self == null ? new Target { Static = true, Type = method.DeclearingType.ReflectionType } : new Target(self);
                    if (parts[0] == "this")
                    {
                        if (self == null) throw new InvalidOperationException("Static frame has no this.");
                        i = 1;
                    }
                }
            }
            for (; i < parts.Length; i++) result = result.Member(parts[i]);
            return result;
        }

        UsingInfo[] imports;

        internal bool Check(int threadId, StackFrameInfo topFrame, DebugExpression expression, UsingInfo[] usingInfos)
        {
            thread = threadId;
            context = topFrame;
            imports = usingInfos;
            var result = Evaluate(expression);
            if (!(result.Value is bool)) throw new InvalidOperationException("Breakpoint condition must return bool.");
            return (bool)result.Value;
        }

        void Write(BinaryWriter w, Target item)
        {
            if (item.Static) throw new InvalidOperationException("Expected a value, got a type.");
            var type = item.Type;
            w.Write(type?.FullName ?? "null");
            bool hasValue = item.Value != null;
            w.Write(hasValue);
            if (!hasValue) return;
            bool expand = !(type.IsPrimitive || type.IsEnum || item.Value is string || item.Value is decimal);
            if (!expand)
            {
                w.Write(0);
                w.Write(Convert.ToString(item.Value, CultureInfo.InvariantCulture));
                return;
            }
            if (references == null) references = new Dictionary<int, object>();
            if (references.Count >= 1024) throw new InvalidOperationException("Release object references before requesting more.");
            references.Add(checked(++next), item.Value);
            w.Write(next);
        }

        public void Execute(BinaryReader r, BinaryWriter w)
        {
            var op = (CliProtocol.Op)r.ReadByte();
            if (op == CliProtocol.Op.Eval)
            {
                bool paused = r.ReadBoolean();
                if (paused != (Frames != null)) throw new InvalidOperationException("Debug state changed.");
                if (paused)
                {
                    thread = r.ReadInt32();
                    frame = r.ReadInt32();
                    context = Frames.Single(x => x.Key == thread).Value[frame];
                }
                Write(w, Evaluate(DebugExpression.Parse(r.ReadString())));
                return;
            }
            int id = r.ReadInt32();
            if (references == null || !references.TryGetValue(id, out var entry))
                throw new InvalidOperationException("Invalid or expired object reference: " + id);
            var target = new Target(entry);
            if (op == CliProtocol.Op.Release)
            {
                references.Remove(id);
                return;
            }
            if (op != CliProtocol.Op.Children) throw new InvalidDataException("Unknown CLI operation.");
            int offset = r.ReadInt32(), limit = r.ReadInt32();
            if (offset < 0 || limit < 1) throw new ArgumentOutOfRangeException();
            if (target.Value is IList list)
            {
                int count = Math.Min(limit, list.Count - offset);
                if (count < 0) throw new ArgumentOutOfRangeException(nameof(offset));
                w.Write(list.Count);
                w.Write(count);
                for (int i = offset; i < offset + count; i++)
                {
                    w.Write("[" + i + "]");
                    Write(w, new Target(list[i]));
                }
                return;
            }
            var names = target.Type.GetFields(target.Flags).Select(f => f.Name)
                .Concat(target.Type.GetProperties(target.Flags).Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                    .Select(p => p.Name)).ToArray();
            var page = names.Skip(offset).Take(limit).ToArray();
            w.Write(names.Length);
            w.Write(page.Length);
            foreach (string name in page)
            {
                w.Write(name);
                Write(w, target.Member(name));
            }
        }
    }
}
