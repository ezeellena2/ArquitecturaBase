using System.CodeDom.Compiler;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ArquitecturaBase.ArchitectureTests.Support;

/// <summary>
/// Las llamadas, los tipos nombrados y los literales de texto de un ensamblado, leídos del IL con Mono.Cecil y agrupados
/// por el tipo de nivel superior que los hace. NetArchTest mira dependencias de tipos, no llamadas, y un escaneo de
/// fuentes se confunde con los comentarios. El IL tampoco está libre de ellos: un generador de código fuente puede
/// embeber la documentación XML como literales (el de OpenAPI copia la de los tipos públicos de Api, Application e
/// Infrastructure), y un <c>///</c> que nombrara un lock contaría como un lock. Por eso se saltean los tipos que emite un
/// generador.
/// </summary>
internal static class CallSites
{
    public sealed record Call(string Owner, string DeclaringType, string Method);

    /// <summary>Una llamada con la cantidad de parámetros del método que nombra: distingue las sobrecargas de un constructor.</summary>
    public sealed record SizedCall(string Owner, string DeclaringType, string Method, int Parameters);

    /// <summary>
    /// Una llamada con el tipo que devuelve y los de sus parámetros, sin argumentos genéricos
    /// (<c>FluentValidation.IRuleBuilderOptions`2</c>, <c>System.Func`2</c>): así se distinguen las sobrecargas.
    /// </summary>
    public sealed record OrderedCall(string DeclaringType, string Method, string ReturnType, IReadOnlyList<string> Parameters);

    /// <summary>Las llamadas de un método de <paramref name="Owner"/>, en el orden de su cuerpo.</summary>
    public sealed record MethodCalls(string Owner, string Method, IReadOnlyList<OrderedCall> Calls);

    public sealed record Literal(string Owner, string Value);

    /// <summary>Un tipo que nombra una instrucción de <paramref name="Owner"/>.</summary>
    public sealed record TypeUse(string Owner, string Type);

    public sealed record StaticFieldRead(string DeclaringType, string Name, string Type);

    /// <summary>Cuántas llamadas hay en el recorrido de <paramref name="Method"/>, un método público de <paramref name="Owner"/>.</summary>
    public sealed record PathCalls(string Owner, string Method, int Count);

    /// <summary>
    /// Cuántas veces llama a <paramref name="Called"/> de <paramref name="DeclaringType"/> el recorrido de <paramref name="Method"/>, un
    /// método público de <paramref name="Owner"/>; <paramref name="Signature"/> separa sus sobrecargas.
    /// </summary>
    public sealed record PathCall(string Owner, string Method, string Signature, string DeclaringType, string Called, int Count);

    public static IReadOnlyList<Call> Calls(Assembly assembly) =>
        Read<Call>(assembly, (owner, instruction) => instruction.Operand is MethodReference called
            ? [new Call(owner, called.DeclaringType.FullName, called.Name)]
            : []);

    public static IReadOnlyList<string> GenericFirstArguments(Assembly assembly, string declaringType, string method) =>
        Read<string>(assembly, (_, instruction) => GenericArgumentOf(instruction, declaringType, method, 0) is { } argument
            ? [argument.FullName]
            : []);

    public static IReadOnlyList<string> GenericArgumentTypes(Assembly assembly, string declaringType, string method, int index) =>
        Read<string>(assembly, (_, instruction) => GenericArgumentOf(instruction, declaringType, method, index) is { } argument
            ? Expand(argument)
            : []);

    private static TypeReference? GenericArgumentOf(Instruction instruction, string declaringType, string method, int index) =>
        instruction.Operand is GenericInstanceMethod called && called.DeclaringType.FullName == declaringType
        && called.Name == method && called.GenericArguments.Count > index
        && called.GenericArguments[index] is { IsGenericParameter: false } argument ? argument : null;

    public static IReadOnlyList<StaticFieldRead> StaticFieldsReadInMethodsCalling(
        Assembly assembly, string declaringType, params string[] methods) =>
        Open<StaticFieldRead>(assembly, module =>
        [
            .. module.GetTypes().Where(type => !IsEmittedByGenerator(Outermost(type)))
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody && method.Body.Instructions.Any(instruction =>
                    instruction.Operand is MethodReference called && called.DeclaringType.FullName == declaringType
                    && methods.Contains(called.Name, StringComparer.Ordinal)))
                .SelectMany(method => method.Body.Instructions)
                .Where(instruction => instruction.OpCode == OpCodes.Ldsfld)
                .Select(instruction => (FieldReference)instruction.Operand)
                .Select(field => new StaticFieldRead(field.DeclaringType.FullName, field.Name, field.FieldType.FullName))
                .Distinct(),
        ]);

    /// <summary>
    /// Las llamadas ejecutadas o atadas como delegado, excluyendo <c>ldtoken</c>: dentro de un árbol de expresión
    /// (<c>Expression&lt;Func&lt;…&gt;&gt;</c>) el compilador carga el <c>MethodInfo</c> con <c>ldtoken</c> para que EF Core lo
    /// traduzca a SQL, sin invocar el método sincrónico en memoria.
    /// </summary>
    public static IReadOnlyList<Call> ExecutedCalls(Assembly assembly) =>
        Read<Call>(assembly, (owner, instruction) => instruction.OpCode != OpCodes.Ldtoken
            && instruction.Operand is MethodReference called
                ? [new Call(owner, called.DeclaringType.FullName, called.Name)]
                : []);

    /// <summary>
    /// Como <see cref="CallsThatCanReach"/>, pero ignorando <c>ldtoken</c> de árboles de expresión. Si <paramref name="baseType"/>
    /// es una clase concreta o abstracta y <paramref name="includeUnrelatedInterfaces"/> es <c>false</c>, una interfaz sólo cuenta
    /// cuando es <paramref name="baseType"/> o hereda de ella.
    /// </summary>
    public static IReadOnlyList<Call> ExecutedCallsThatCanReach(
        Assembly assembly,
        Type baseType,
        IReadOnlyCollection<string> methods,
        bool includeUnrelatedInterfaces = true)
    {
        ArgumentNullException.ThrowIfNull(baseType);
        ArgumentNullException.ThrowIfNull(methods);

        return Read<Call>(assembly, (owner, instruction) => instruction.OpCode != OpCodes.Ldtoken
            && instruction.Operand is MethodReference called
            && methods.Contains(called.Name, StringComparer.Ordinal)
            && CanReach(called, baseType.FullName!, includeUnrelatedInterfaces)
                ? [new Call(owner, called.DeclaringType.FullName, called.Name)]
                : []);
    }

    /// <summary>
    /// Las llamadas ejecutadas a <c>Enumerable.ToList</c> o <c>Enumerable.ToArray</c> cuyo argumento en la pila proviene de una
    /// expresión <see cref="IQueryable"/> (por ejemplo <c>dbContext.Set&lt;T&gt;().Where(...).ToList()</c>), que materializan
    /// sincrónicamente la consulta de EF Core en lugar de usar <c>ToListAsync</c> / <c>ToArrayAsync</c>.
    /// </summary>
    public static IReadOnlyList<Call> SynchronousQueryableMaterializations(Assembly assembly) =>
        Open<Call>(assembly, module =>
        {
            Dictionary<string, bool> queryableCache = new(StringComparer.Ordinal);
            return
            [
                .. module.GetTypes()
                    .Where(type => !IsEmittedByGenerator(Outermost(type)))
                    .SelectMany(type => type.Methods
                        .Where(method => method.HasBody)
                        .SelectMany(method => FindQueryableMaterializations(Outermost(type).FullName, method, queryableCache))),
            ];
        });

    /// <summary>
    /// R6: las llamadas a un método de <see cref="Enumerable"/> de <paramref name="methods"/>, o a <c>GetEnumerator</c> (lo que
    /// emite un <c>foreach</c>), cuyo origen en la pila es una expresión <see cref="IQueryable"/>: enumeran la consulta de EF Core
    /// sincrónicamente. El origen se busca bajando por la pila, así también se ve el de una sobrecarga con selectores
    /// (<c>ToDictionary(x =&gt; x.Id)</c>), que <see cref="SynchronousQueryableMaterializations"/> no mira.
    /// </summary>
    public static IReadOnlyList<Call> SynchronousQueryableEnumerations(Assembly assembly, IReadOnlyCollection<string> methods)
    {
        ArgumentNullException.ThrowIfNull(methods);

        var enumerableName = typeof(Enumerable).FullName!;
        return Open<Call>(assembly, module =>
        {
            Dictionary<string, bool> queryableCache = new(StringComparer.Ordinal);
            return
            [
                .. module.GetTypes()
                    .Where(type => !IsEmittedByGenerator(Outermost(type)))
                    .SelectMany(type => type.Methods.Where(method => method.HasBody).SelectMany(method => method.Body.Instructions
                        .Where(instruction => instruction.OpCode.Code is Code.Call or Code.Callvirt)
                        .Select(instruction => (Instruction: instruction, Called: (MethodReference)instruction.Operand))
                        .Where(call => (call.Called.DeclaringType.FullName == enumerableName && methods.Contains(call.Called.Name))
                            || (call.Called.Name == "GetEnumerator" && call.Called.HasThis
                                && call.Called.DeclaringType.GetElementType().FullName is "System.Collections.Generic.IEnumerable`1"
                                    or "System.Collections.IEnumerable"))
                        .Where(call => IsQueryableType(
                            StackProducerTypeOf(method, ArgumentProducer(call.Instruction, call.Called.Parameters.Count - (call.Called.HasThis ? 0 : 1))),
                            queryableCache))
                        .Select(call => new Call(Outermost(type).FullName, call.Called.DeclaringType.GetElementType().FullName, call.Called.Name)))),
            ];
        });
    }

    public static IReadOnlyList<SizedCall> SizedCalls(Assembly assembly) =>
        Read<SizedCall>(assembly, (owner, instruction) => instruction.Operand is MethodReference called
            ? [new SizedCall(owner, called.DeclaringType.FullName, called.Name, called.Parameters.Count)]
            : []);

    /// <summary>
    /// Las llamadas de cada método con cuerpo, separadas por método y en el orden del IL: una cadena fluida como
    /// <c>RuleFor(...).NotEmpty().WithMessage(...)</c> queda en el orden en que se escribió. Una lambda es un método aparte,
    /// así lo que llama no se mezcla con la cadena que la recibe.
    /// </summary>
    public static IReadOnlyList<MethodCalls> CallsByMethod(Assembly assembly) =>
        Open<MethodCalls>(assembly, module =>
        [
            .. module.GetTypes()
                .Where(type => !IsEmittedByGenerator(Outermost(type)))
                .SelectMany(type => type.Methods
                    .Where(method => method.HasBody)
                    .Select(method => new MethodCalls(Outermost(type).FullName, $"{type.FullName}::{method.Name}",
                    [
                        .. method.Body.Instructions
                            .Select(instruction => instruction.Operand)
                            .OfType<MethodReference>()
                            .Select(called => new OrderedCall(
                                called.DeclaringType.GetElementType().FullName,
                                called.Name,
                                called.ReturnType.GetElementType().FullName,
                                [.. called.Parameters.Select(parameter => parameter.ParameterType.GetElementType().FullName)])),
                    ]))),
        ]);

    public static IReadOnlyList<Literal> Literals(Assembly assembly) =>
        Read<Literal>(assembly, (owner, instruction) => instruction.Operand is string value ? [new Literal(owner, value)] : []);

    /// <summary>
    /// Cada tipo que nombra una instrucción: el que declara el método o el campo que usa, los de su firma, los argumentos
    /// genéricos de la llamada y del tipo, y el operando de un typeof, un cast o un new[]. Así aparece quien construye,
    /// resuelve o llama a una clase aunque la nombre solo como argumento genérico (<c>AddScoped&lt;IX, X&gt;()</c>).
    /// </summary>
    public static IReadOnlyList<TypeUse> TypeUses(Assembly assembly) =>
        Read<TypeUse>(assembly, (owner, instruction) => NamedBy(instruction.Operand)
            .Distinct(StringComparer.Ordinal)
            .Select(type => new TypeUse(owner, type)));

    /// <summary>
    /// Las llamadas a <paramref name="methods"/> que pueden terminar en un tipo que hereda de <paramref name="baseType"/>:
    /// las que Cecil resuelve a un método que declara <paramref name="baseType"/> o un tipo que hereda de él, y las que
    /// resuelve a un método de una interfaz. El nombre del tipo que figura en la llamada no alcanza: un contexto propio
    /// puede llamarse de cualquier forma y esconder o redefinir el método. Si Cecil no puede resolver una llamada
    /// candidata, lanza: la regla no puede decidir y no tiene que pasar callada.
    /// </summary>
    public static IReadOnlyList<Call> CallsThatCanReach(Assembly assembly, Type baseType, IReadOnlyCollection<string> methods)
    {
        ArgumentNullException.ThrowIfNull(baseType);
        ArgumentNullException.ThrowIfNull(methods);

        return Read<Call>(assembly, (owner, instruction) => instruction.Operand is MethodReference called
            && methods.Contains(called.Name, StringComparer.Ordinal)
            && CanReach(called, baseType.FullName!)
                ? [new Call(owner, called.DeclaringType.FullName, called.Name)]
                : []);
    }

    /// <summary>
    /// Cuántas llamadas a <paramref name="method"/> de <paramref name="declaringType"/> hay en el recorrido de cada método
    /// público de un tipo de nivel superior que la hace: su cuerpo, los métodos del mismo tipo que llama (privados,
    /// funciones locales), las lambdas que arma y la máquina de estado de un método async. Cada llamada suma, así un
    /// privado que la hace y se llama dos veces cuenta dos. Lo que se llama de otro tipo no se sigue, y una llamada dentro
    /// de un bucle o de una recursión cuenta una vez. Solo aparecen los métodos que llegan a alguna.
    /// </summary>
    public static IReadOnlyList<PathCalls> CallsOnPublicPaths(Assembly assembly, string declaringType, string method)
    {
        ArgumentNullException.ThrowIfNull(declaringType);
        ArgumentNullException.ThrowIfNull(method);

        bool IsTarget(MethodReference called) => called.Name == method && called.DeclaringType.FullName == declaringType;

        return Open<PathCalls>(assembly, module =>
        [
            .. module.Types
                .Where(type => !IsEmittedByGenerator(type) && SelfAndNested(type).Any(own => own.Methods
                    .Any(candidate => candidate.HasBody && candidate.Body.Instructions
                        .Any(instruction => instruction.Operand is MethodReference called && IsTarget(called)))))
                .SelectMany(type => type.Methods
                    .Where(candidate => candidate.IsPublic && candidate.HasBody)
                    .Select(candidate => new PathCalls(type.FullName, candidate.Name, CountOnPath(candidate, type, IsTarget, []))))
                .Where(path => path.Count > 0),
        ]);
    }

    /// <summary>
    /// Las llamadas a métodos de tipos del proyecto (los que empiezan con <c>ArquitecturaBase.</c>) en el recorrido de cada método
    /// público, contadas como en <see cref="CallsOnPublicPaths"/> y con una sola lectura del ensamblado: quien las usa elige cuáles
    /// cuentan, y puede volver a elegir sin leerlo otra vez.
    /// </summary>
    public static IReadOnlyList<PathCall> ProjectCallsOnPublicPaths(Assembly assembly) =>
        Open<PathCall>(assembly, module =>
        [
            .. module.Types
                .Where(type => !IsEmittedByGenerator(type))
                .SelectMany(type => type.Methods
                    .Where(candidate => candidate.IsPublic && candidate.HasBody)
                    .SelectMany(candidate =>
                    {
                        Dictionary<(string DeclaringType, string Called), int> counts = [];
                        CollectOnPath(candidate, type, counts, []);

                        return counts.Select(pair => new PathCall(
                            type.FullName, candidate.Name, candidate.FullName, pair.Key.DeclaringType, pair.Key.Called, pair.Value));
                    })),
        ]);

    /// <summary>
    /// Lo que lee el recorrido de cada método público de cada tipo de nivel superior, como en <see cref="CallsOnPublicPaths"/>:
    /// <paramref name="select"/> recibe cada operando (un campo, un método que llama, también el getter de una propiedad, o un
    /// texto literal, que es como queda una constante) y devuelve lo que cuenta, o null.
    /// </summary>
    public static IReadOnlyList<MemberRead> MembersReadOnPublicPaths(Assembly assembly, Func<object, string?> select)
    {
        ArgumentNullException.ThrowIfNull(select);

        return Open<MemberRead>(assembly, module =>
        [
            .. module.Types
                .Where(type => !IsEmittedByGenerator(type))
                .SelectMany(type => type.Methods
                    .Where(candidate => candidate.IsPublic && candidate.HasBody)
                    .SelectMany(candidate =>
                    {
                        HashSet<string> members = new(StringComparer.Ordinal);
                        CollectMembersOnPath(candidate, type, select, members, []);
                        return members.Select(member => new MemberRead(type.FullName, candidate.Name, member));
                    })),
        ]);
    }

    /// <summary>Un miembro que lee el recorrido de <paramref name="Method"/>, un método público de <paramref name="Owner"/>.</summary>
    public sealed record MemberRead(string Owner, string Method, string Member);

    private static void CollectMembersOnPath(
        MethodDefinition method,
        TypeDefinition owner,
        Func<object, string?> select,
        HashSet<string> members,
        HashSet<MethodDefinition> path)
    {
        if (!path.Add(method))
        {
            return;
        }

        foreach (var operand in method.Body.Instructions.Select(instruction => instruction.Operand).Where(operand => operand is not null))
        {
            if (operand is MethodReference called && OwnMethod(called, owner) is { HasBody: true } own)
            {
                CollectMembersOnPath(own, owner, select, members, path);
            }
            else if (select(operand) is { } member)
            {
                members.Add(member);
            }
        }

        if (StateMachine(method) is { } moveNext)
        {
            CollectMembersOnPath(moveNext, owner, select, members, path);
        }

        path.Remove(method);
    }

    private static List<T> Read<T>(Assembly assembly, Func<string, Instruction, IEnumerable<T>> select) =>
        Open<T>(assembly, module =>
        [
            .. module.GetTypes()
                .Where(type => !IsEmittedByGenerator(Outermost(type)))
                .SelectMany(type => type.Methods
                    .Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions
                        .SelectMany(instruction => select(Outermost(type).FullName, instruction)))),
        ]);

    // Se pasa todo a texto antes de soltar el módulo: Cecil lee algunas cosas recién cuando se las pide, y resuelve las
    // referencias con el resolver, que busca las dependencias (EF Core, Identity) al lado del ensamblado.
    private static List<T> Open<T>(Assembly assembly, Func<ModuleDefinition, List<T>> read)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(assembly.Location));
        using var module = ModuleDefinition.ReadModule(assembly.Location, new ReaderParameters { AssemblyResolver = resolver });

        return read(module);
    }

    // Las llamadas a la buscada en el cuerpo de un método, más las de los métodos de owner que nombra (un call, o el ldftn
    // de una lambda o de un grupo de métodos) y las de su máquina de estado. Un método que ya está en el camino suma cero:
    // así una recursión no da vueltas para siempre.
    private static int CountOnPath(
        MethodDefinition method,
        TypeDefinition owner,
        Func<MethodReference, bool> isTarget,
        HashSet<MethodDefinition> path)
    {
        if (!path.Add(method))
        {
            return 0;
        }

        var count = method.Body.Instructions
            .Select(instruction => instruction.Operand)
            .OfType<MethodReference>()
            .Sum(called => isTarget(called) ? 1
                : OwnMethod(called, owner) is { HasBody: true } own ? CountOnPath(own, owner, isTarget, path)
                : 0);

        if (StateMachine(method) is { } moveNext)
        {
            count += CountOnPath(moveNext, owner, isTarget, path);
        }

        path.Remove(method);

        return count;
    }

    // Como CountOnPath, pero junta cada llamada a un tipo del proyecto en lugar de contar sólo las buscadas: un método de owner se
    // sigue (y no cuenta) y uno que ya está en el camino no suma nada.
    private static void CollectOnPath(
        MethodDefinition method,
        TypeDefinition owner,
        Dictionary<(string DeclaringType, string Called), int> counts,
        HashSet<MethodDefinition> path)
    {
        if (!path.Add(method))
        {
            return;
        }

        foreach (var called in method.Body.Instructions.Select(instruction => instruction.Operand).OfType<MethodReference>())
        {
            if (OwnMethod(called, owner) is { HasBody: true } own)
            {
                CollectOnPath(own, owner, counts, path);
            }
            else if (called.DeclaringType.FullName.StartsWith("ArquitecturaBase.", StringComparison.Ordinal))
            {
                var key = (called.DeclaringType.FullName, called.Name);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        if (StateMachine(method) is { } moveNext)
        {
            CollectOnPath(moveNext, owner, counts, path);
        }

        path.Remove(method);
    }

    // Un método de owner o de uno de sus tipos anidados, que es donde el compilador deja las lambdas, las funciones locales
    // y las máquinas de estado. Vive en el mismo módulo, así que Cecil lo resuelve sin buscar otros ensamblados.
    private static MethodDefinition? OwnMethod(MethodReference called, TypeDefinition owner)
    {
        for (var type = called.DeclaringType.GetElementType(); type is not null; type = type.DeclaringType)
        {
            if (type.FullName == owner.FullName)
            {
                return called.Resolve() ?? throw new InvalidOperationException($"Cecil could not resolve {called.FullName}.");
            }
        }

        return null;
    }

    // El cuerpo de un método async o iterador vive en el MoveNext del tipo que nombra su atributo: el método solo arma la
    // máquina y la arranca.
    private static MethodDefinition? StateMachine(MethodDefinition method) =>
        method.CustomAttributes
            .Where(attribute => attribute.AttributeType.Namespace == typeof(StateMachineAttribute).Namespace
                && attribute.AttributeType.Name.EndsWith(nameof(StateMachineAttribute), StringComparison.Ordinal))
            .Select(attribute => ((TypeReference)attribute.ConstructorArguments[0].Value).Resolve()
                ?? throw new InvalidOperationException($"Cecil could not resolve the state machine of {method.FullName}."))
            .Select(machine => machine.Methods.Single(candidate => candidate.Name == nameof(IAsyncStateMachine.MoveNext)))
            .SingleOrDefault();

    private static IEnumerable<TypeDefinition> SelfAndNested(TypeDefinition type) =>
        [type, .. type.NestedTypes.SelectMany(SelfAndNested)];

    private static IEnumerable<string> NamedBy(object? operand) => operand switch
    {
        MethodReference method =>
        [
            .. Expand(method.DeclaringType),
            .. Expand(method.ReturnType),
            .. method.Parameters.SelectMany(parameter => Expand(parameter.ParameterType)),
            .. method is GenericInstanceMethod generic ? generic.GenericArguments.SelectMany(Expand) : [],
        ],
        FieldReference field => [.. Expand(field.DeclaringType), .. Expand(field.FieldType)],
        TypeReference type => Expand(type),
        _ => [],
    };

    // Un tipo y lo que lleva adentro: los argumentos de un genérico y el elemento de un arreglo o de una referencia. Un
    // parámetro genérico (T, !0) no nombra ningún tipo.
    private static IEnumerable<string> Expand(TypeReference type) => type switch
    {
        GenericInstanceType generic => [generic.ElementType.FullName, .. generic.GenericArguments.SelectMany(Expand)],
        TypeSpecification specification => Expand(specification.ElementType),
        GenericParameter => [],
        _ => [type.FullName],
    };

    // El método que de verdad se llama (si la llamada nombra un tipo derivado que no lo redefine, Cecil sube por la
    // herencia hasta encontrarlo) y la cadena de tipos base de quien lo declara. Un método de una interfaz cuenta siempre
    // cuando includeUnrelatedInterfaces es true: un tipo que hereda de baseType la puede implementar con el método heredado,
    // sin que su IL tenga una llamada que ver, y quien la implementa puede vivir en otro ensamblado o ser el propio EF
    // (IStateManager.SaveChanges guarda sin pasar por DbContext). La cadena de una interfaz no tiene tipos base que recorrer.
    private static bool CanReach(MethodReference called, string baseType, bool includeUnrelatedInterfaces = true)
    {
        var method = called.Resolve() ?? throw new InvalidOperationException($"Cecil could not resolve {called.FullName}.");

        if (method.DeclaringType.IsInterface)
        {
            return includeUnrelatedInterfaces || ImplementsOrEqualsInterface(method.DeclaringType, baseType);
        }

        for (var type = method.DeclaringType; type is not null; type = BaseOf(type))
        {
            if (type.FullName == baseType || ImplementsAnyInterface(type, baseType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ImplementsOrEqualsInterface(TypeDefinition type, string interfaceFullName) =>
        type.FullName == interfaceFullName || ImplementsAnyInterface(type, interfaceFullName);

    private static bool ImplementsAnyInterface(TypeDefinition type, string interfaceFullName) =>
        type.Interfaces.Any(implemented =>
        {
            var iface = implemented.InterfaceType.GetElementType();
            if (iface.FullName == interfaceFullName)
            {
                return true;
            }

            var resolved = iface.Resolve();
            return resolved is not null && ImplementsAnyInterface(resolved, interfaceFullName);
        });

    private static IEnumerable<Call> FindQueryableMaterializations(
        string owner,
        MethodDefinition method,
        Dictionary<string, bool> queryableCache)
    {
        var enumerableName = typeof(Enumerable).FullName!;
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.OpCode == OpCodes.Ldtoken
                || instruction.Operand is not MethodReference { Name: "ToList" or "ToArray" } called
                || called.DeclaringType.FullName != enumerableName)
            {
                continue;
            }

            var sourceType = StackProducerTypeOf(method, instruction.Previous);
            if (IsQueryableType(sourceType, queryableCache))
            {
                yield return new Call(owner, typeof(Queryable).FullName!, called.Name);
            }
        }
    }

    // La instrucción que dejó en la pila lo que, al llegar a call, está depth lugares debajo del tope: se baja sumando lo que
    // cada instrucción saca y restando lo que pone. Un código lineal, como una cadena de LINQ y el delegado en caché que el
    // compilador arma antes de la llamada, sale bien; un salto que junte dos pilas distintas no aparece ahí.
    private static Instruction? ArgumentProducer(Instruction call, int depth)
    {
        for (var instruction = call.Previous; instruction is not null; instruction = instruction.Previous)
        {
            if (instruction.OpCode.StackBehaviourPop == StackBehaviour.PopAll)
            {
                return null;
            }

            var pushes = Pushes(instruction);
            if (depth < pushes)
            {
                return instruction;
            }

            depth += Pops(instruction) - pushes;
        }

        return null;
    }

    private static int Pushes(Instruction instruction) => instruction.OpCode.StackBehaviourPush switch
    {
        StackBehaviour.Push0 => 0,
        StackBehaviour.Push1_push1 => 2,
        StackBehaviour.Varpush => instruction.Operand is MethodReference called
            && (instruction.OpCode.Code == Code.Newobj || called.ReturnType.FullName != typeof(void).FullName) ? 1 : 0,
        _ => 1,
    };

    private static int Pops(Instruction instruction) => instruction.OpCode.StackBehaviourPop switch
    {
        StackBehaviour.Pop0 => 0,
        StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
        StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8
            or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
        StackBehaviour.Varpop => instruction.Operand is MethodReference called
            ? called.Parameters.Count + (called.HasThis && instruction.OpCode.Code != Code.Newobj ? 1 : 0)
            : 0,
        _ => 3,
    };

    private static TypeReference? StackProducerTypeOf(MethodDefinition method, Instruction? instruction)
    {
        while (instruction is not null
            && instruction.OpCode.Code is Code.Nop or Code.Castclass or Code.Unbox_Any or Code.Box)
        {
            instruction = instruction.Previous;
        }

        if (instruction is null)
        {
            return null;
        }

        return instruction.OpCode.Code switch
        {
            Code.Call or Code.Callvirt or Code.Newobj when instruction.Operand is MethodReference producer => producer.ReturnType,
            Code.Ldfld or Code.Ldsfld when instruction.Operand is FieldReference field => field.FieldType,
            Code.Ldloc or Code.Ldloc_S when instruction.Operand is VariableDefinition variable => variable.VariableType,
            Code.Ldloc_0 => method.Body.Variables[0].VariableType,
            Code.Ldloc_1 => method.Body.Variables[1].VariableType,
            Code.Ldloc_2 => method.Body.Variables[2].VariableType,
            Code.Ldloc_3 => method.Body.Variables[3].VariableType,
            Code.Ldarg or Code.Ldarg_S when instruction.Operand is ParameterDefinition parameter => parameter.ParameterType,
            Code.Ldarg_0 => ArgumentAt(method, 0),
            Code.Ldarg_1 => ArgumentAt(method, 1),
            Code.Ldarg_2 => ArgumentAt(method, 2),
            Code.Ldarg_3 => ArgumentAt(method, 3),
            _ => null,
        };
    }

    private static TypeReference? ArgumentAt(MethodDefinition method, int opcodeIndex)
    {
        if (method.HasThis)
        {
            return opcodeIndex == 0 ? method.DeclaringType : method.Parameters[opcodeIndex - 1].ParameterType;
        }

        return method.Parameters[opcodeIndex].ParameterType;
    }

    private static bool IsQueryableType(TypeReference? type, Dictionary<string, bool> cache)
    {
        if (type is null or GenericParameter)
        {
            return false;
        }

        var element = type.GetElementType();
        if (cache.TryGetValue(element.FullName, out var cached))
        {
            return cached;
        }

        if (element.FullName is "System.Linq.IQueryable"
            or "System.Linq.IQueryable`1"
            or "System.Linq.IOrderedQueryable"
            or "System.Linq.IOrderedQueryable`1")
        {
            cache[element.FullName] = true;
            return true;
        }

        if (element.FullName == typeof(object).FullName || element.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) == true)
        {
            cache[element.FullName] = false;
            return false;
        }

        var resolved = element.Resolve();
        if (resolved is null)
        {
            cache[element.FullName] = false;
            return false;
        }

        for (var current = resolved; current is not null; current = BaseOf(current))
        {
            if (ImplementsOrEqualsInterface(current, "System.Linq.IQueryable"))
            {
                cache[element.FullName] = true;
                return true;
            }
        }

        cache[element.FullName] = false;
        return false;
    }

    // System.Object no se resuelve: es el final de toda cadena y vive en el runtime, fuera de la carpeta del ensamblado.
    private static TypeDefinition? BaseOf(TypeDefinition type) =>
        type.BaseType is not { } baseType || baseType.FullName == typeof(object).FullName
            ? null
            : baseType.Resolve() ?? throw new InvalidOperationException($"Cecil could not resolve {baseType.FullName}.");

    // El cuerpo de un método async o de una lambda vive en un tipo anidado que genera el compilador: cuenta como de su
    // dueño.
    private static TypeDefinition Outermost(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    // Un generador marca así los tipos propios que emite. Lo que agrega a un tipo parcial del proyecto ([LoggerMessage],
    // [GeneratedRegex]) lleva la marca en el miembro, no en el tipo, y se sigue leyendo como de ese tipo.
    private static bool IsEmittedByGenerator(TypeDefinition type) =>
        type.CustomAttributes.Any(attribute =>
            attribute.AttributeType.FullName == typeof(GeneratedCodeAttribute).FullName);
}
