using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace ILRuntime.Runtime.Debugger
{
    sealed partial class DebuggerEvaluation
    {
        Target Evaluate(DebugExpression expr)
        {
            var args = expr.Args;
            string op = expr.Op;
            if (op == "literal") return new Target(expr.Value);
            if (op == "path") return Root((string)expr.Value);
            Target left = Evaluate(args[0]);
            if (left.ConditionalNull && (op == "." || op == "call" || op == "[")) return left;
            if ((op == "?." || op == "?call" || op == "?[") && left.Value == null && !left.Static)
                return new Target { ConditionalNull = true };
            switch (op)
            {
                case ".": case "?.": return left.Member((string)expr.Value);
                case "call": case "?call": return left.Call((string)expr.Value, args.Skip(1).Select(Evaluate).ToArray());
                case "[": case "?[":
                    var index = Evaluate(args[1]);
                    if (left.Value is Array array) return new Target(array.GetValue((int)index.Value));
                    if (left.Value is string text) return new Target(text[(int)index.Value]);
                    return left.Call("get_Item", new[] { index });
                case "unary": return Unary((string)expr.Value, left);
                case "??": return left.Value == null ? Evaluate(args[1]) : left;
                case "?:": return Evaluate(args[Truth(left, true) ? 1 : 2]);
                case "&&":
                case "||":
                    if (Truth(left, op == "||")) return left;
                    var right = Evaluate(args[1]);
                    if (left.Value is bool) return new Target((bool)right.Value);
                    return Binary(op == "&&" ? "&" : "|", left, right);
                default: return Binary(op, left, Evaluate(args[1]));
            }
        }

        static bool Truth(Target value, bool positive)
        {
            if (value.Value is bool flag) return flag == positive;
            var method = DebugService.GetMethod(value.Type, positive ? "op_True" : "op_False",
                BindingFlags.Public | BindingFlags.Static, true, value.Type);
            if (method == null) throw new InvalidOperationException("Expected a boolean expression.");
            return (bool)method.Invoke(null, new[] { value.Value });
        }

        static Target Unary(string op, Target target)
        {
            object value = target.Value;
            if (op == "!" && value is bool b) return new Target(!b);
            if (value is int i)
            {
                switch (op)
                {
                    case "-": return new Target(-i);
                    case "+": return target;
                    case "~": return new Target(~i);
                    default: throw new InvalidOperationException(op);
                }
            }
            if (value is long l)
            {
                switch (op)
                {
                    case "-": return new Target(-l);
                    case "+": return target;
                    case "~": return new Target(~l);
                    default: throw new InvalidOperationException(op);
                }
            }
            if (value is float f && (op == "+" || op == "-")) return new Target(op == "-" ? -f : f);
            if (value is double d && (op == "+" || op == "-")) return new Target(op == "-" ? -d : d);
            string name;
            switch (op)
            {
                case "!": name = "op_LogicalNot"; break;
                case "~": name = "op_OnesComplement"; break;
                case "-": name = "op_UnaryNegation"; break;
                case "+": name = "op_UnaryPlus"; break;
                default: throw new NotSupportedException(op);
            }
            return new Target { Type = target.Type, Static = true }.Call(name, new[] { target });
        }

        static Target Binary(string op, Target a, Target b)
        {
            object x = a.Value, y = b.Value;
            if (a.Static || b.Static) throw new InvalidOperationException("Expected values, got a type.");
            if (op == "+" && (x is string || y is string)) return new Target(string.Concat(x, y));
            if (x is bool p && y is bool q)
            {
                switch (op)
                {
                    case "&": return new Target(p & q);
                    case "|": return new Target(p | q);
                    case "^": return new Target(p ^ q);
                }
            }
            if (Numeric(x) && Numeric(y))
            {
                if (x is double || y is double || x is float || y is float)
                {
                    double m = Convert.ToDouble(x, CultureInfo.InvariantCulture);
                    double n = Convert.ToDouble(y, CultureInfo.InvariantCulture);
                    if (!(x is double || y is double)) { m = (float)m; n = (float)n; }
                    switch (op)
                    {
                        case "==": return new Target(m == n);
                        case "!=": return new Target(m != n);
                        case "<": return new Target(m < n);
                        case ">": return new Target(m > n);
                        case "<=": return new Target(m <= n);
                        case ">=": return new Target(m >= n);
                    }
                    double result;
                    switch (op)
                    {
                        case "+": result = m + n; break;
                        case "-": result = m - n; break;
                        case "*": result = m * n; break;
                        case "/": result = m / n; break;
                        case "%": result = m % n; break;
                        default: throw new InvalidOperationException(op);
                    }
                    if (x is double || y is double) return new Target(result);
                    return new Target((float)result);
                }
                long i = Convert.ToInt64(x, CultureInfo.InvariantCulture);
                long j = Convert.ToInt64(y, CultureInfo.InvariantCulture);
                switch (op)
                {
                    case "==": return new Target(i == j);
                    case "!=": return new Target(i != j);
                    case "<": return new Target(i < j);
                    case ">": return new Target(i > j);
                    case "<=": return new Target(i <= j);
                    case ">=": return new Target(i >= j);
                }
                long integer;
                switch (op)
                {
                    case "+": integer = i + j; break;
                    case "-": integer = i - j; break;
                    case "*": integer = i * j; break;
                    case "/": integer = i / j; break;
                    case "%": integer = i % j; break;
                    case "&": integer = i & j; break;
                    case "|": integer = i | j; break;
                    case "^": integer = i ^ j; break;
                    case "<<": integer = x is long ? i << (int)j : (int)i << (int)j; break;
                    case ">>": integer = x is long ? i >> (int)j : (int)i >> (int)j; break;
                    default: throw new InvalidOperationException(op);
                }
                if (x is long || y is long || x is uint || y is uint) return new Target(integer);
                return new Target(unchecked((int)integer));
            }
            string name;
            switch (op)
            {
                case "+": name = "op_Addition"; break;
                case "-": name = "op_Subtraction"; break;
                case "*": name = "op_Multiply"; break;
                case "/": name = "op_Division"; break;
                case "%": name = "op_Modulus"; break;
                case "&": name = "op_BitwiseAnd"; break;
                case "|": name = "op_BitwiseOr"; break;
                case "^": name = "op_ExclusiveOr"; break;
                case "<<": name = "op_LeftShift"; break;
                case ">>": name = "op_RightShift"; break;
                case "==": name = "op_Equality"; break;
                case "!=": name = "op_Inequality"; break;
                case "<": name = "op_LessThan"; break;
                case "<=": name = "op_LessThanOrEqual"; break;
                case ">": name = "op_GreaterThan"; break;
                case ">=": name = "op_GreaterThanOrEqual"; break;
                default: throw new NotSupportedException(op);
            }
            foreach (var type in new[] { a.Type, b.Type }.Distinct())
            {
                if (type == null || type.IsPrimitive) continue;
                var method = DebugService.GetMethod(type, name, BindingFlags.Static | BindingFlags.Public, true, a.Type, b.Type);
                if (method != null) return new Target(method.Invoke(null, new[] { x, y }), method.ReturnType);
            }
            if (op == "==") return new Target(Equals(x, y));
            if (op == "!=") return new Target(!Equals(x, y));
            throw new InvalidOperationException("Unsupported operands for " + op);
        }

        static bool Numeric(object value) => value is int || value is long || value is short || value is byte
            || value is float || value is double || value is sbyte || value is ushort || value is uint || value is char;
    }
}
