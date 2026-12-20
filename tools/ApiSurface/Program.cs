// ApiSurface — builds signature-only reference stubs for Bopl Battle.
//
// Bopl² is compiled WITHOUT the proprietary game assemblies. This tool scans
// publicly distributed BepInEx plugins, collects every type/member *reference*
// they make into the game assemblies (names and signatures only — no game IL is
// read, because the game assemblies are never opened), and emits C# stubs whose
// bodies all throw. The stubs are only ever used as compile-time references.
//
// Game interfaces also get the members that plugin types *implement* (a plugin
// compiled against the real game must implement every member of an interface it
// declares, or its type does not load). References alone miss a member no plugin
// calls through the interface: IPlayerIdHolder.GetPlayerMaterial was missed that
// way, so Bopl² 1.0.1 compiled without it and its abilities failed to load
// ("script could not be instantiated"). Implementations whose interface cannot be
// told apart are reported, never guessed.
//
//   dotnet run -- <dir-with-plugin-dlls> <out-dir> [overrides-file]
//
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class Program
{
    static readonly HashSet<string> GameAssemblies = new() { "Assembly-CSharp", "Assembly-CSharp-firstpass" };

    sealed class TypeInfo
    {
        public string FullName;            // Cecil full name of the *definition* (Outer/Inner`1)
        public string Scope;
        public bool ValueType;
        public bool SeenAsClass;
        public bool Interface;
        public bool Enum;
        public bool Derived;               // a plugin type derives from it
        public string Base;                // curated
        public List<string> Interfaces = new();
        public int GenericArity;
        public Dictionary<string, MemberInfo> Members = new();
        public HashSet<string> Virtuals = new();   // "name(sig)" overridden by plugin types
        public List<string> Raw = new();           // curated raw member lines
        public HashSet<string> Skip = new();
        public HashSet<string> EnumNames = new();
    }

    sealed class MemberInfo
    {
        public bool IsField;
        public string Name;
        public bool Static;
        public string ReturnOrFieldType;
        public List<(string type, bool byRef, string name)> Params = new();
        public int GenericArity;
        public string Key;
        public string Owner;
    }

    static readonly Dictionary<string, TypeInfo> Types = new();
    static readonly HashSet<string> StaticFields = new();

    /// <summary>A plugin type that implements game interfaces, with the methods that can implement them.</summary>
    sealed class ImplRecord
    {
        public string Type;
        public List<string> GameInterfaces = new();   // TypeInfo.FullName
        public List<string> OtherInterfaces = new();
        public bool HasSubtype;                         // derived from in its own module: see Scan
        public List<(MemberInfo member, string explicitInterface)> Methods = new();
    }
    static readonly List<ImplRecord> Impls = new();
    static string KeyOf(FieldReference f) => (f.DeclaringType is TypeSpecification ts ? ts.ElementType : f.DeclaringType).FullName + "::" + f.Name;

    static int Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("usage: ApiSurface <plugins-dir> <out-dir> [overrides]"); return 2; }
        var files = Directory.EnumerateFiles(args[0], "*.dll", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToList();
        int scanned = 0;
        foreach (var f in files)
        {
            try
            {
                using var asm = AssemblyDefinition.ReadAssembly(f, new ReaderParameters { ReadingMode = ReadingMode.Deferred });
                foreach (var m in asm.Modules) Scan(m);
                scanned++;
            }
            catch (BadImageFormatException) { }
            catch (Exception e) { Console.Error.WriteLine($"skip {Path.GetFileName(f)}: {e.GetType().Name}"); }
        }
        AttributeInterfaceImplementations();
        if (args.Length > 2) ApplyOverrides(args[2]);
        Directory.CreateDirectory(args[1]);
        foreach (var scope in Types.Values.Select(t => t.Scope).Distinct().OrderBy(s => s, StringComparer.Ordinal))
            File.WriteAllText(Path.Combine(args[1], scope + ".cs"), Emit(scope));
        Console.WriteLine($"scanned {scanned} assemblies, {Types.Count} game types, {Types.Values.Sum(t => t.Members.Count)} members");
        return 0;
    }

    // ---------------------------------------------------------------- scan

    static bool IsGame(TypeReference t)
    {
        if (t == null) return false;
        var s = t.Scope as AssemblyNameReference;
        return s != null && GameAssemblies.Contains(s.Name);
    }

    static TypeInfo Touch(TypeReference t)
    {
        if (t == null) return null;
        if (t is GenericParameter) return null;
        if (t is TypeSpecification spec)
        {
            if (t is GenericInstanceType git) foreach (var a in git.GenericArguments) Touch(a);
            if (t is FunctionPointerType) return null;
            return Touch(spec.ElementType);
        }
        if (!IsGame(t)) return null;
        if (t.DeclaringType != null) Touch(t.DeclaringType);
        if (!Types.TryGetValue(t.FullName, out var info))
        {
            info = new TypeInfo { FullName = t.FullName, Scope = ((AssemblyNameReference)t.Scope).Name, GenericArity = t.GenericParameters.Count };
            int tick = t.Name.IndexOf('`');
            if (tick >= 0 && int.TryParse(t.Name[(tick + 1)..], out var n)) info.GenericArity = n;
            Types[t.FullName] = info;
        }
        if (t.IsValueType) info.ValueType = true; else info.SeenAsClass = true;
        return info;
    }

    static void Scan(ModuleDefinition mod)
    {
        foreach (var tr in mod.GetTypeReferences()) Touch(tr);
        foreach (var mr in mod.GetMemberReferences())
        {
            var decl = mr.DeclaringType;
            var owner = Touch(decl);
            if (mr is FieldReference fr)
            {
                Touch(fr.FieldType);
                if (owner == null) continue;
                var key = "F:" + fr.Name;
                if (!owner.Members.ContainsKey(key))
                    owner.Members[key] = new MemberInfo { IsField = true, Name = fr.Name, ReturnOrFieldType = Cs(fr.FieldType), Key = key, Owner = owner.FullName };
            }
            else if (mr is MethodReference m)
            {
                Touch(m.ReturnType);
                foreach (var p in m.Parameters) Touch(p.ParameterType);
                if (owner == null) continue;
                AddMethod(owner, m);
            }
        }
        // Types another type of this module derives from. Roslyn marks a base class's ordinary public method
        // "virtual final newslot" when a derived class of the same compilation uses it to implement an interface the
        // base does not declare, so such a base's implicit implementations cannot be attributed by declaration.
        var hasSubtype = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in mod.GetTypes())
            if (t.BaseType != null && Elem(t.BaseType) is TypeDefinition bd && bd.Module == mod) hasSubtype.Add(bd.FullName);
        foreach (var td in mod.GetTypes())
        {
            // Field types / locals mark value-type-ness; base types mark inheritance.
            if (td.BaseType != null)
            {
                var b = Touch(td.BaseType);
                if (b != null)
                {
                    b.Derived = true;
                    foreach (var m in td.Methods)
                        if (m.IsVirtual && !m.IsNewSlot && !m.IsStatic)
                            b.Virtuals.Add(m.Name + "(" + string.Join(",", m.Parameters.Select(p => Cs(p.ParameterType))) + ")|" + Cs(m.ReturnType));
                }
            }
            foreach (var i in td.Interfaces)
            {
                var it = Touch(i.InterfaceType);
                if (it != null) it.Interface = true;
            }
            RecordImplementations(td, hasSubtype.Contains(td.FullName));
            foreach (var f in td.Fields) Touch(f.FieldType);
            foreach (var m in td.Methods)
            {
                Touch(m.ReturnType);
                foreach (var p in m.Parameters) Touch(p.ParameterType);
                if (!m.HasBody) continue;
                foreach (var v in m.Body.Variables) Touch(v.VariableType);
                foreach (var ins in m.Body.Instructions)
                {
                    if (ins.Operand is TypeReference tr) Touch(tr);
                    if (ins.Operand is FieldReference fref && IsGame(fref.DeclaringType is TypeSpecification ts ? ts.ElementType : fref.DeclaringType))
                    {
                        var code = ins.OpCode.Code;
                        if (code == Code.Ldsfld || code == Code.Stsfld || code == Code.Ldsflda) StaticFields.Add(KeyOf(fref));
                    }
                }
            }
        }
    }

    static TypeReference Elem(TypeReference t) => t is TypeSpecification ts ? Elem(ts.ElementType) : t;

    /// <summary>
    /// True when a signature type could appear in a game interface: game, Unity or base-library types (and generic
    /// parameters). Types defined by plugins cannot, so a method mentioning one is not a game interface member.
    /// </summary>
    static bool GameVisible(TypeReference t)
    {
        if (t == null || t is GenericParameter) return true;
        if (t is GenericInstanceType git && !git.GenericArguments.All(GameVisible)) return false;
        var e = Elem(t);
        if (e is GenericParameter) return true;
        if (e is FunctionPointerType) return false;
        if (!(e.Scope is AssemblyNameReference a)) return false;   // defined in the plugin's own module
        return GameAssemblies.Contains(a.Name) || a.Name == "mscorlib" || a.Name == "netstandard"
            || a.Name.StartsWith("System", StringComparison.Ordinal) || a.Name.StartsWith("UnityEngine", StringComparison.Ordinal)
            || a.Name.StartsWith("Unity.", StringComparison.Ordinal);
    }

    /// <summary>
    /// Records, for a plugin type implementing game interfaces, the methods that implement interface members:
    /// explicit implementations (.override to a game interface method), and implicit ones, which C# emits as
    /// public virtual final newslot instance methods. Methods whose signature uses the plugin's own types cannot
    /// belong to a game interface and are skipped.
    /// </summary>
    static void RecordImplementations(TypeDefinition td, bool hasSubtype)
    {
        var rec = new ImplRecord { Type = td.FullName, HasSubtype = hasSubtype };
        foreach (var i in td.Interfaces)
        {
            var e = Elem(i.InterfaceType);
            // A generic game interface is implemented with concrete type arguments, not its own type parameters:
            // its members cannot be read off the implementation, so it only counts as another candidate.
            bool generic = i.InterfaceType is GenericInstanceType;
            if (IsGame(e) && !generic) { var info = Touch(e); if (info != null && !rec.GameInterfaces.Contains(info.FullName)) rec.GameInterfaces.Add(info.FullName); }
            else rec.OtherInterfaces.Add(i.InterfaceType.FullName);
        }
        if (rec.GameInterfaces.Count == 0) return;
        foreach (var m in td.Methods)
        {
            if (m.IsStatic || m.IsConstructor) continue;
            if (!GameVisible(m.ReturnType) || !m.Parameters.All(p => GameVisible(p.ParameterType))) continue;
            string explicitIface = null;
            string explicitName = null;
            foreach (var o in m.Overrides)
            {
                var oe = Elem(o.DeclaringType);
                if (IsGame(oe) && !(o.DeclaringType is GenericInstanceType)) { explicitIface = Touch(oe)?.FullName; explicitName = o.Name; }
            }
            bool implicitImpl = m.IsPublic && m.IsVirtual && m.IsNewSlot && m.IsFinal;
            if (explicitIface == null && !implicitImpl) continue;
            var mi = MemberOf(m);
            if (explicitName != null) { mi.Name = explicitName; mi.Key = KeyOf(mi); }
            rec.Methods.Add((mi, explicitIface));
        }
        if (rec.Methods.Count > 0) Impls.Add(rec);
    }

    /// <summary>
    /// Adds implemented members to their game interface: explicit implementations always; an implicit one only when
    /// the type declares a single interface in all and no type of its module derives from it, so that it cannot
    /// implement anything else. A member already known from references is left as it is. Any other implicit
    /// implementation is reported on stderr, never guessed.
    /// </summary>
    static void AttributeInterfaceImplementations()
    {
        int added = 0;
        var unclear = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var rec in Impls)
        {
            foreach (var (mi, explicitIface) in rec.Methods)
            {
                if (explicitIface != null)
                {
                    if (Types[explicitIface].Members.TryAdd(mi.Key, Clone(mi, explicitIface))) added++;
                    continue;
                }
                var owners = rec.GameInterfaces.Where(g => Types[g].Members.ContainsKey(mi.Key)).ToList();
                if (owners.Count > 0) continue; // already known from references
                if (rec.GameInterfaces.Count == 1 && rec.OtherInterfaces.Count == 0 && !rec.HasSubtype)
                {
                    if (Types[rec.GameInterfaces[0]].Members.TryAdd(mi.Key, Clone(mi, rec.GameInterfaces[0]))) added++;
                }
                else unclear.Add($"{rec.Type}.{mi.Name}: one of {string.Join(", ", rec.GameInterfaces.Concat(rec.OtherInterfaces))}" +
                                 (rec.HasSubtype ? " or an interface of a derived type" : ""));
            }
        }
        Console.WriteLine($"interface members added from implementations: {added}");
        foreach (var u in unclear) Console.Error.WriteLine("unattributed implementation (not added): " + u);
    }

    static MemberInfo Clone(MemberInfo m, string owner) => new MemberInfo
    {
        Name = m.Name, Static = m.Static, ReturnOrFieldType = m.ReturnOrFieldType, GenericArity = m.GenericArity,
        Params = new List<(string, bool, string)>(m.Params), Key = m.Key, Owner = owner,
    };

    static string KeyOf(MemberInfo mi) =>
        "M:" + mi.Name + "`" + mi.GenericArity + "(" + string.Join(",", mi.Params.Select(p => (p.byRef ? "ref " : "") + p.type)) + ")" + (mi.Name.StartsWith("op_") ? mi.ReturnOrFieldType : "");

    static void AddMethod(TypeInfo owner, MethodReference m) => owner.Members.TryAdd(MemberOf(m).Key, MemberOf(m));

    static MemberInfo MemberOf(MethodReference m)
    {
        var def = m.GetElementMethod();
        var mi = new MemberInfo
        {
            Name = def.Name,
            Static = !def.HasThis,
            ReturnOrFieldType = Cs(def.ReturnType),
            GenericArity = def.GenericParameters.Count,
        };
        if (m is GenericInstanceMethod gim) mi.GenericArity = gim.GenericArguments.Count;
        int i = 0;
        foreach (var p in def.Parameters)
        {
            var pt = p.ParameterType;
            bool byRef = pt is ByReferenceType;
            if (byRef) pt = ((ByReferenceType)pt).ElementType;
            mi.Params.Add((Cs(pt), byRef, "a" + i++));
        }
        mi.Key = KeyOf(mi);
        return mi;
    }

    // ---------------------------------------------------------------- naming

    static string Cs(TypeReference t)
    {
        switch (t)
        {
            case GenericParameter gp:
                return (gp.Type == GenericParameterType.Method ? "M" : "T") + gp.Position;
            case ByReferenceType br: return Cs(br.ElementType);
            case ArrayType at: return Cs(at.ElementType) + "[" + new string(',', at.Rank - 1) + "]";
            case PointerType pt: return Cs(pt.ElementType) + "*";
            case RequiredModifierType rm: return Cs(rm.ElementType);
            case OptionalModifierType om: return Cs(om.ElementType);
            case PinnedType pin: return Cs(pin.ElementType);
            case GenericInstanceType git:
            {
                var args = git.GenericArguments.Select(Cs).ToList();
                return Named(git.ElementType, args);
            }
        }
        switch (t.FullName)
        {
            case "System.Void": return "void";
            case "System.Boolean": return "bool";
            case "System.Int32": return "int";
            case "System.UInt32": return "uint";
            case "System.Int64": return "long";
            case "System.UInt64": return "ulong";
            case "System.Int16": return "short";
            case "System.UInt16": return "ushort";
            case "System.Byte": return "byte";
            case "System.SByte": return "sbyte";
            case "System.Single": return "float";
            case "System.Double": return "double";
            case "System.String": return "string";
            case "System.Object": return "object";
            case "System.Char": return "char";
            case "System.Decimal": return "decimal";
        }
        return Named(t, null);
    }

    static string Named(TypeReference t, List<string> args)
    {
        // Build Outer<..>.Inner<..> consuming generic args left to right.
        var chain = new List<TypeReference>();
        for (var c = t; c != null; c = c.DeclaringType) chain.Insert(0, c);
        var sb = new StringBuilder("global::");
        int argPos = 0;
        for (int i = 0; i < chain.Count; i++)
        {
            var c = chain[i];
            if (i == 0 && !string.IsNullOrEmpty(c.Namespace)) sb.Append(c.Namespace).Append('.');
            if (i > 0) sb.Append('.');
            var name = c.Name;
            int tick = name.IndexOf('`');
            int arity = 0;
            if (tick >= 0) { arity = int.Parse(name[(tick + 1)..]); name = name[..tick]; }
            sb.Append(name);
            if (arity > 0)
            {
                sb.Append('<');
                for (int k = 0; k < arity; k++)
                {
                    if (k > 0) sb.Append(',');
                    if (args != null && argPos < args.Count) sb.Append(args[argPos]);
                    else sb.Append('T').Append(argPos);
                    argPos++;
                }
                sb.Append('>');
            }
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- overrides

    // Lines:
    //   base   <Type> <BaseCsName>
    //   iface  <Type>            (force interface)
    //   class  <Type>            (force class)
    //   struct <Type>
    //   enum   <Type> [Name=Value ...]
    //   impl   <Type> <InterfaceCsName>
    //   skip   <Type> [memberName]
    //   raw    <Type> <c# member text>
    //   add    <Type> <Scope>    (declare a type that nobody referenced)
    static void ApplyOverrides(string file)
    {
        foreach (var line0 in File.ReadAllLines(file))
        {
            var line = line0.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            var verb = parts[0]; var tn = parts[1]; var rest = parts.Length > 2 ? parts[2] : "";
            if (verb == "add")
            {
                if (!Types.ContainsKey(tn)) Types[tn] = new TypeInfo { FullName = tn, Scope = rest.Length > 0 ? rest : "Assembly-CSharp", SeenAsClass = true };
                continue;
            }
            if (!Types.TryGetValue(tn, out var t)) { Console.Error.WriteLine($"override: unknown type {tn}"); continue; }
            switch (verb)
            {
                case "base": t.Base = rest; break;
                case "iface": t.Interface = true; break;
                case "class": t.Interface = false; t.ValueType = false; t.Enum = false; break;
                case "struct": t.ValueType = true; t.Enum = false; t.Interface = false; break;
                case "enum": t.Enum = true; t.ValueType = true; foreach (var n in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries)) t.EnumNames.Add(n); break;
                case "impl": t.Interfaces.Add(rest); break;
                case "skip": if (rest.Length == 0) t.Skip.Add("*"); else t.Skip.Add(rest); break;
                case "raw": t.Raw.Add(rest); break;
                default: Console.Error.WriteLine($"override: unknown verb {verb}"); break;
            }
        }
    }

    // ---------------------------------------------------------------- emit

    static readonly Dictionary<string, string> Ops = new()
    {
        ["op_Addition"] = "+", ["op_Subtraction"] = "-", ["op_Multiply"] = "*", ["op_Division"] = "/", ["op_Modulus"] = "%",
        ["op_UnaryNegation"] = "-", ["op_UnaryPlus"] = "+", ["op_Equality"] = "==", ["op_Inequality"] = "!=",
        ["op_LessThan"] = "<", ["op_GreaterThan"] = ">", ["op_LessThanOrEqual"] = "<=", ["op_GreaterThanOrEqual"] = ">=",
        ["op_LogicalNot"] = "!", ["op_BitwiseAnd"] = "&", ["op_BitwiseOr"] = "|", ["op_ExclusiveOr"] = "^",
        ["op_LeftShift"] = "<<", ["op_RightShift"] = ">>", ["op_OnesComplement"] = "~", ["op_Increment"] = "++", ["op_Decrement"] = "--",
    };
    static readonly Dictionary<string, string> Pair = new() { ["=="] = "!=", ["!="] = "==", ["<"] = ">", [">"] = "<", ["<="] = ">=", [">="] = "<=" };

    static string Emit(string scope)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> Signature-only reference stubs generated by tools/ApiSurface.");
        sb.AppendLine("// Contains NO game code: every body throws. Compile-time reference only. </auto-generated>");
        sb.AppendLine("#pragma warning disable");
        var roots = Types.Values.Where(t => t.Scope == scope && !t.FullName.Contains('/')).OrderBy(t => t.FullName, StringComparer.Ordinal);
        foreach (var grp in roots.GroupBy(t => NamespaceOf(t.FullName)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (grp.Key.Length > 0) sb.AppendLine($"namespace {grp.Key} {{");
            foreach (var t in grp) EmitType(sb, t, "");
            if (grp.Key.Length > 0) sb.AppendLine("}");
        }
        return sb.ToString();
    }

    // Members whose signature needs assemblies we do not reference are dropped: Bopl² never touches them.
    static readonly string[] Unavailable = { "global::UnityEngine.UI.", "global::TMPro.", "global::UnityEngine.InputSystem.", "global::Steamworks.", "global::UnityEngine.EventSystems.", "global::Unity.Mathematics.", "global::UnityEngine.Networking." };
    static bool Usable(MemberInfo m) =>
        !Unavailable.Any(u => (m.ReturnOrFieldType ?? "").Contains(u) || m.Params.Any(p => p.type.Contains(u)));

    static string NamespaceOf(string full)
    {
        int i = full.LastIndexOf('.');
        return i < 0 ? "" : full[..i];
    }

    static string SimpleName(string full, out int arity)
    {
        var n = full[(Math.Max(full.LastIndexOf('/'), full.LastIndexOf('.')) + 1)..];
        arity = 0;
        int tick = n.IndexOf('`');
        if (tick >= 0) { arity = int.Parse(n[(tick + 1)..]); n = n[..tick]; }
        return n;
    }

    static void EmitType(StringBuilder sb, TypeInfo t, string indent)
    {
        if (t.Skip.Contains("*")) return;
        var name = SimpleName(t.FullName, out int arity);
        // Nested generic types repeat outer parameters in metadata arity; subtract the parent's.
        int parentArity = 0;
        int slash = t.FullName.LastIndexOf('/');
        if (slash >= 0 && Types.TryGetValue(t.FullName[..slash], out var parent)) parentArity = TotalArity(parent);
        string gen = arity > 0 ? "<" + string.Join(",", Enumerable.Range(parentArity, arity).Select(i => "T" + i)) + ">" : "";

        bool hasInstanceMembers = t.Members.Values.Any(m => !m.Static || m.Name == ".ctor");
        bool isEnum = t.Enum || (t.ValueType && !t.SeenAsClass && t.Members.Count == 0 && !t.Interface && t.Base == null && t.Raw.Count == 0);
        bool isInterface = !isEnum && t.Interface && !t.ValueType;
        bool isStruct = !isEnum && t.ValueType && !isInterface;

        if (isEnum)
        {
            sb.AppendLine($"{indent}public enum {name} {{ {string.Join(", ", t.EnumNames)} }}");
            return;
        }

        var bases = new List<string>();
        if (!isStruct && !isInterface && t.Base != null) bases.Add(t.Base);
        bases.AddRange(t.Interfaces);
        string kind = isInterface ? "interface" : isStruct ? "struct" : "class";
        bool isStatic = false;
        sb.Append($"{indent}public {(isStatic ? "static " : "")}{(isStruct || isInterface ? "" : "")}partial {kind} {name}{gen}");
        if (bases.Count > 0) sb.Append(" : " + string.Join(", ", bases));
        sb.AppendLine();
        sb.AppendLine(indent + "{");
        var inner = indent + "    ";

        foreach (var raw in t.Raw) sb.AppendLine(inner + raw);

        // fields
        foreach (var f in t.Members.Values.Where(m => m.IsField && Usable(m)).OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            if (t.Skip.Contains(f.Name)) continue;
            bool st = StaticFields.Contains(t.FullName + "::" + f.Name);
            sb.AppendLine($"{inner}public {(st ? "static " : "")}{f.ReturnOrFieldType} {Id(f.Name)};");
        }

        // properties
        var methods = t.Members.Values.Where(m => !m.IsField && !t.Skip.Contains(m.Name) && Usable(m)).ToList();
        var accessors = methods.Where(m => (m.Name.StartsWith("get_") || m.Name.StartsWith("set_")) && m.GenericArity == 0).ToList();
        foreach (var grp in accessors.GroupBy(m => (m.Name[4..], m.Static, IndexSig(m))).OrderBy(g => g.Key.Item1, StringComparer.Ordinal))
        {
            var getter = grp.FirstOrDefault(m => m.Name.StartsWith("get_"));
            var setter = grp.FirstOrDefault(m => m.Name.StartsWith("set_"));
            string type = getter != null ? getter.ReturnOrFieldType : setter.Params[^1].type;
            string pname = grp.Key.Item1;
            string mods = isInterface ? "" : "public " + (grp.Key.Static ? "static " : VirtMod(t, getter ?? setter, isStruct));
            string body;
            if (isInterface) body = "{ " + (getter != null ? "get; " : "") + (setter != null ? "set; " : "") + "}";
            else body = "{ " + (getter != null ? "get => throw null; " : "") + (setter != null ? "set => throw null; " : "") + "}";
            if (grp.Key.Item3.Length > 0) sb.AppendLine($"{inner}{mods}{type} this[{grp.Key.Item3}] {body}");
            else sb.AppendLine($"{inner}{mods}{type} {Id(pname)} {body}");
        }

        // events (add_/remove_) are rare; treat as plain methods is illegal in C#, so emit as event when both seen.
        var evNames = methods.Where(m => m.Name.StartsWith("add_") || m.Name.StartsWith("remove_")).GroupBy(m => (m.Name[(m.Name.IndexOf('_') + 1)..], m.Static));
        var evSkip = new HashSet<MemberInfo>();
        foreach (var e in evNames)
        {
            var any = e.First();
            sb.AppendLine($"{inner}{(isInterface ? "" : "public ")}{(e.Key.Static ? "static " : "")}event {any.Params[0].type} {Id(e.Key.Item1)}{(isInterface ? ";" : " { add { } remove { } }")}");
            foreach (var m in e) evSkip.Add(m);
        }

        // ctors, methods, operators
        var emittedOps = new HashSet<string>();
        bool anyCtor = false;
        foreach (var m in methods.Where(m => !accessors.Contains(m) && !evSkip.Contains(m)).OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            string ps = string.Join(", ", m.Params.Select(p => (p.byRef ? "ref " : "") + p.type + " " + p.name));
            if (m.Name == ".ctor")
            {
                if (isInterface) continue;
                if (isStruct && m.Params.Count == 0) continue;
                anyCtor = true;
                sb.AppendLine($"{inner}public {name}({ps}) {(isStruct ? ": this() " : "")}{{ throw null; }}");
            }
            else if (m.Name == ".cctor") { }
            else if (m.Name == "op_Implicit" || m.Name == "op_Explicit")
            {
                sb.AppendLine($"{inner}public static {(m.Name == "op_Implicit" ? "implicit" : "explicit")} operator {m.ReturnOrFieldType}({ps}) => throw null;");
            }
            else if (Ops.TryGetValue(m.Name, out var op))
            {
                sb.AppendLine($"{inner}public static {m.ReturnOrFieldType} operator {op}({ps}) => throw null;");
                emittedOps.Add(op + "(" + string.Join(",", m.Params.Select(p => p.type)) + ")");
                if (Pair.TryGetValue(op, out var other))
                {
                    var okey = other + "(" + string.Join(",", m.Params.Select(p => p.type)) + ")";
                    bool exists = methods.Any(x => Ops.TryGetValue(x.Name, out var xo) && xo == other && x.Params.Select(p => p.type).SequenceEqual(m.Params.Select(p => p.type)));
                    if (!exists && emittedOps.Add(okey))
                        sb.AppendLine($"{inner}public static {m.ReturnOrFieldType} operator {other}({ps}) => throw null;");
                }
            }
            else
            {
                string g = m.GenericArity > 0 ? "<" + string.Join(",", Enumerable.Range(0, m.GenericArity).Select(i => "M" + i)) + ">" : "";
                if (isInterface) sb.AppendLine($"{inner}{m.ReturnOrFieldType} {Id(m.Name)}{g}({ps});");
                else sb.AppendLine($"{inner}public {(m.Static ? "static " : VirtMod(t, m, isStruct))}{m.ReturnOrFieldType} {Id(m.Name)}{g}({ps}) => throw null;");
            }
        }
        if (!isStruct && !isInterface && anyCtor && !methods.Any(m => m.Name == ".ctor" && m.Params.Count == 0))
            sb.AppendLine($"{inner}protected {name}() {{ throw null; }}");
        if (emittedOps.Any(o => o.StartsWith("==") || o.StartsWith("!=")))
        {
            sb.AppendLine($"{inner}public override bool Equals(object o) => throw null;");
            sb.AppendLine($"{inner}public override int GetHashCode() => throw null;");
        }

        foreach (var nested in Types.Values.Where(n => n.FullName.StartsWith(t.FullName + "/") && !n.FullName[(t.FullName.Length + 1)..].Contains('/')).OrderBy(n => n.FullName, StringComparer.Ordinal))
            EmitType(sb, nested, inner);

        sb.AppendLine(indent + "}");
    }

    static int TotalArity(TypeInfo t)
    {
        SimpleName(t.FullName, out int a);
        return a;
    }

    static string IndexSig(MemberInfo m)
    {
        if (!m.Name.EndsWith("_Item")) return "";
        var ps = m.Name.StartsWith("get_") ? m.Params : m.Params.Take(m.Params.Count - 1).ToList();
        return string.Join(", ", ps.Select(p => p.type + " " + p.name));
    }

    static string VirtMod(TypeInfo t, MemberInfo m, bool isStruct)
    {
        if (isStruct || m == null) return "";
        var key = m.Name + "(" + string.Join(",", m.Params.Select(p => p.type)) + ")|" + m.ReturnOrFieldType;
        return t.Virtuals.Contains(key) ? "virtual " : "";
    }

    static readonly HashSet<string> Keywords = new() { "object", "string", "params", "ref", "out", "in", "base", "this", "event", "lock", "checked", "default", "class", "namespace", "operator", "fixed", "internal", "is", "as", "new", "null", "true", "false", "void", "int", "float", "double", "bool", "char", "long", "short", "byte", "delegate", "enum", "struct", "interface", "static", "const", "readonly", "override", "virtual", "abstract", "sealed", "public", "private", "protected" };
    static string Id(string n) => Keywords.Contains(n) ? "@" + n : n.Replace('<', '_').Replace('>', '_').Replace('|', '_');
}
