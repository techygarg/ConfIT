using System.Reflection;
using System.Runtime.CompilerServices;

namespace ConfIT.UnitTest.Support;

/// <summary>
///     Describes what a consumer of an assembly can see: every public type (marked static, sealed or abstract), and its
///     public and protected members (marked static, virtual or abstract), one line each, in a stable order. Members the compiler
///     generated are left out. It reads types by reflection, so it does not see nullability.
/// </summary>
internal static class PublicApiDescriber
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    internal static IReadOnlyList<string> Describe(Assembly assembly)
    {
        var lines = new List<string>();
        foreach (var type in assembly.GetExportedTypes().OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            lines.Add(DescribeType(type));
            lines.AddRange(DescribeMembers(type).Select(member => "  " + member).OrderBy(line => line, StringComparer.Ordinal));
        }

        return lines;
    }

    /// <summary>
    ///     Puts the type line in front of each member line, so the same member line under two types is two entries, and
    ///     a difference names its type. A type line stays as it is.
    /// </summary>
    internal static IReadOnlyList<string> WithTypes(IEnumerable<string> lines)
    {
        var result = new List<string>();
        var type   = string.Empty;
        foreach (var line in lines)
        {
            if (line.StartsWith(' ')) result.Add($"{type}  ::  {line.Trim()}");
            else
            {
                type = line;
                result.Add(line);
            }
        }

        return result;
    }

    /// <returns>The entries only in <paramref name="approved" />, and those only in <paramref name="actual" />, each with its type.</returns>
    internal static (IReadOnlyList<string> Removed, IReadOnlyList<string> Added) Difference(
        IEnumerable<string> approved, IEnumerable<string> actual)
    {
        var approvedEntries = WithTypes(approved);
        var actualEntries   = WithTypes(actual);
        return (approvedEntries.Except(actualEntries).ToList(), actualEntries.Except(approvedEntries).ToList());
    }

    private static string DescribeType(Type type)
    {
        var kind = type switch
        {
            { IsEnum: true }                      => "enum",
            { IsInterface: true }                 => "interface",
            { IsValueType: true }                 => "struct",
            { IsSealed: true, IsAbstract: true }  => "static class",
            { IsSealed: true }                    => "sealed class",
            { IsAbstract: true }                  => "abstract class",
            _                                     => "class"
        };
        var parents = new List<string>();
        if (type.BaseType is { } baseType && baseType != typeof(object) && baseType != typeof(ValueType) && baseType != typeof(Enum))
            parents.Add(Name(baseType));
        parents.AddRange(type.GetInterfaces().Select(Name).OrderBy(name => name, StringComparer.Ordinal));

        return $"{kind} {Name(type)}" + (parents.Count > 0 ? " : " + string.Join(", ", parents) : string.Empty);
    }

    private static IEnumerable<string> DescribeMembers(Type type)
    {
        foreach (var member in type.GetMembers(Declared))
        {
            if (member.IsDefined(typeof(CompilerGeneratedAttribute), false) || member.Name.Contains('<')) continue;

            switch (member)
            {
                case ConstructorInfo { IsStatic: false } constructor when IsVisible(constructor.IsPublic, constructor.IsFamily, constructor.IsFamilyOrAssembly):
                    yield return $"{Access(constructor.IsPublic)} ctor({Parameters(constructor)})";
                    break;
                case MethodInfo { IsSpecialName: false } method when IsVisible(method.IsPublic, method.IsFamily, method.IsFamilyOrAssembly):
                    yield return $"{Access(method.IsPublic)} {Modifiers(method)}{Name(method.ReturnType)} {method.Name}{Generic(method)}({Parameters(method)})";
                    break;
                case PropertyInfo property:
                    var accessors = new[] { property.GetMethod, property.SetMethod }.Where(accessor => accessor is not null && IsVisible(accessor.IsPublic, accessor.IsFamily, accessor.IsFamilyOrAssembly)).ToList();
                    if (accessors.Count == 0) break;

                    var first    = accessors[0]!;
                    var braces   = string.Join(" ", new[] { property.GetMethod, property.SetMethod }
                        .Where(accessor => accessor is not null && IsVisible(accessor.IsPublic, accessor.IsFamily, accessor.IsFamilyOrAssembly))
                        .Select(accessor => accessor == property.GetMethod ? "get;" : IsInit(accessor!) ? "init;" : "set;"));
                    yield return $"{Access(first.IsPublic)} {Modifiers(first)}{Name(property.PropertyType)} {property.Name} {{ {braces} }}";
                    break;
                case FieldInfo { IsSpecialName: false } field when IsVisible(field.IsPublic, field.IsFamily, field.IsFamilyOrAssembly):
                    var storage = field.IsLiteral ? "const " : field.IsStatic ? "static " : string.Empty;
                    yield return $"{Access(field.IsPublic)} {storage}{(field.IsInitOnly ? "readonly " : string.Empty)}{Name(field.FieldType)} {field.Name}";
                    break;
                case EventInfo @event when @event.AddMethod is { } add && IsVisible(add.IsPublic, add.IsFamily, add.IsFamilyOrAssembly):
                    yield return $"{Access(add.IsPublic)} {Modifiers(add)}event {Name(@event.EventHandlerType!)} {@event.Name}";
                    break;
            }
        }
    }

    private static bool IsVisible(bool isPublic, bool isFamily, bool isFamilyOrAssembly) => isPublic || isFamily || isFamilyOrAssembly;

    private static string Access(bool isPublic) => isPublic ? "public" : "protected";

    private static string Modifiers(MethodInfo method) =>
        (method.IsStatic ? "static " : string.Empty) +
        (method.IsAbstract ? "abstract " : method.IsVirtual && !method.IsFinal ? "virtual " : string.Empty);

    private static bool IsInit(MethodInfo setter) =>
        setter.ReturnParameter.GetRequiredCustomModifiers().Any(modifier => modifier.FullName == "System.Runtime.CompilerServices.IsExternalInit");

    private static string Parameters(MethodBase method) =>
        string.Join(", ", method.GetParameters().Select(parameter =>
            $"{Name(parameter.ParameterType)} {parameter.Name}" + (parameter.HasDefaultValue ? " = " + (parameter.DefaultValue ?? "null") : string.Empty)));

    private static string Generic(MethodInfo method) =>
        method.IsGenericMethodDefinition ? "<" + string.Join(", ", method.GetGenericArguments().Select(argument => argument.Name)) + ">" : string.Empty;

    private static string Name(Type type)
    {
        if (type.IsGenericParameter) return type.Name;
        if (type.IsArray) return Name(type.GetElementType()!) + "[]";
        if (type.IsByRef) return "ref " + Name(type.GetElementType()!);

        var name = type.IsNested ? Name(type.DeclaringType!) + "." + type.Name : type.Namespace + "." + type.Name;
        if (!type.IsGenericType) return name;

        var arguments = type.GetGenericArguments();
        return name[..name.IndexOf('`')] + "<" + string.Join(", ", arguments.Select(Name)) + ">";
    }
}
