using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Components;

namespace BlazorBlueprint.Tests.ApiSurface;

/// <summary>
/// Generates a deterministic text representation of the public API surface
/// for a given assembly. Used with Verify snapshot testing to detect
/// unintended breaking changes to component parameters, enums, and services.
/// </summary>
public static class ApiSurfaceGenerator
{
    /// <summary>
    /// Generates the full API surface text for the given assembly.
    /// The output is sorted deterministically so that snapshot comparisons
    /// are stable regardless of reflection ordering.
    /// </summary>
    public static string Generate(Assembly assembly)
    {
        var sb = new StringBuilder();
        var assemblyName = assembly.GetName().Name;

        sb.AppendLine(CultureInfo.InvariantCulture, $"# {assemblyName} - API Surface");
        sb.AppendLine();

        var exportedTypes = assembly.GetExportedTypes()
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

        WriteComponents(sb, exportedTypes);
        WriteEnums(sb, exportedTypes);
        WriteServiceInterfaces(sb, exportedTypes);
        WritePublicTypes(sb, exportedTypes);

        return sb.ToString().TrimEnd();
    }

    // Record-synthesized / object members that are not meaningful public API surface — excluded so
    // the snapshot tracks author-declared members only (closes the P5 MINOR-2 gap: public non-component
    // contract types like FloatingConfig / TriggerContext / the contexts were previously ungated).
    private static readonly HashSet<string> IgnoredMemberNames = new(StringComparer.Ordinal)
    {
        "ToString", "GetHashCode", "Equals", "GetType", "Deconstruct", "PrintMembers",
        "get_EqualityContract"
    };

    private static void WritePublicTypes(StringBuilder sb, List<Type> types)
    {
        var publicTypes = types
            .Where(t => (t.IsClass || (t.IsValueType && !t.IsEnum))
                && !typeof(ComponentBase).IsAssignableFrom(t)
                && !typeof(Delegate).IsAssignableFrom(t)
                && !typeof(Attribute).IsAssignableFrom(t)
                && !t.IsInterface
                && !t.Name.StartsWith('_')
                && !t.Name.Contains('<', StringComparison.Ordinal))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

        if (publicTypes.Count == 0)
        {
            return;
        }

        sb.AppendLine("## Types");
        sb.AppendLine();

        foreach (var type in publicTypes)
        {
            var kind = type.IsValueType ? "struct" : (IsRecord(type) ? "record" : "class");
            var abstractMark = type.IsAbstract && !type.IsSealed && type.IsClass ? "abstract " : "";
            sb.AppendLine(CultureInfo.InvariantCulture, $"### {abstractMark}{kind} {type.Name} ({type.Namespace})");

            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(p => !IgnoredMemberNames.Contains(p.Name) && p.GetIndexParameters().Length == 0)
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList();

            foreach (var prop in properties)
            {
                var accessors = new List<string>();
                if (prop.GetMethod != null && prop.GetMethod.IsPublic)
                {
                    accessors.Add("get");
                }

                if (prop.SetMethod != null && prop.SetMethod.IsPublic)
                {
                    accessors.Add(IsInitOnly(prop.SetMethod) ? "init" : "set");
                }

                var accessorStr = accessors.Count > 0 ? $" {{ {string.Join("; ", accessors)}; }}" : "";
                var staticMark = (prop.GetMethod ?? prop.SetMethod)!.IsStatic ? "static " : "";
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {staticMark}{prop.Name} : {FormatTypeName(prop.PropertyType)}{accessorStr}");
            }

            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && !IgnoredMemberNames.Contains(m.Name)
                    && !m.Name.Contains('<', StringComparison.Ordinal) // compiler-synthesized, e.g. record <Clone>$
                    && m.DeclaringType != typeof(object))
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ThenBy(m => m.GetParameters().Length)
                // Full parameter-type signature as final tiebreaker so same-name/same-arity overloads
                // (e.g. the ToValue(enum) family) have a TOTAL order — reflection's method order is not
                // CLR-guaranteed, so without this a source reorder or runtime change could churn the snapshot.
                .ThenBy(m => string.Join(",", m.GetParameters().Select(p => p.ParameterType.FullName)), StringComparer.Ordinal)
                .ToList();

            foreach (var method in methods)
            {
                var paramList = string.Join(", ", method.GetParameters()
                    .Select(p => $"{FormatTypeName(p.ParameterType)} {p.Name}"));
                var staticMark = method.IsStatic ? "static " : "";
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {staticMark}{method.Name}({paramList}) : {FormatTypeName(method.ReturnType)}");
            }

            sb.AppendLine();
        }
    }

    private static bool IsRecord(Type type) =>
        type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) != null
        || type.GetProperty("EqualityContract", BindingFlags.NonPublic | BindingFlags.Instance) != null;

    private static bool IsInitOnly(MethodInfo setMethod) =>
        setMethod.ReturnParameter.GetRequiredCustomModifiers()
            .Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit");

    private static void WriteComponents(StringBuilder sb, List<Type> types)
    {
        var componentTypes = types
            .Where(t => typeof(ComponentBase).IsAssignableFrom(t) && !t.IsAbstract)
            // Exclude Razor build-convention types (_Imports.razor compiles into a
            // public ComponentBase-derived class but is not a real API surface).
            .Where(t => !t.Name.StartsWith('_'))
            .ToList();

        if (componentTypes.Count == 0)
        {
            return;
        }

        sb.AppendLine("## Components");
        sb.AppendLine();

        foreach (var type in componentTypes)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"### {type.Name} ({type.Namespace})");

            var parameters = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetCustomAttribute<ParameterAttribute>() != null)
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList();

            if (parameters.Count > 0)
            {
                foreach (var prop in parameters)
                {
                    var paramAttr = prop.GetCustomAttribute<ParameterAttribute>()!;
                    var suffixes = new List<string>();
                    if (paramAttr.CaptureUnmatchedValues)
                    {
                        suffixes.Add("[CaptureUnmatchedValues]");
                    }

                    if (prop.GetCustomAttribute<EditorRequiredAttribute>() != null)
                    {
                        suffixes.Add("[EditorRequired]");
                    }

                    var suffix = suffixes.Count > 0 ? " " + string.Join(" ", suffixes) : "";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  - {prop.Name} : {FormatTypeName(prop.PropertyType)}{suffix}");
                }
            }

            var cascadingParams = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(p => p.GetCustomAttribute<CascadingParameterAttribute>() != null && p.DeclaringType == type)
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList();

            if (cascadingParams.Count > 0)
            {
                foreach (var prop in cascadingParams)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  - {prop.Name} : {FormatTypeName(prop.PropertyType)} [CascadingParameter]");
                }
            }

            sb.AppendLine();
        }
    }

    private static void WriteEnums(StringBuilder sb, List<Type> types)
    {
        var enumTypes = types
            .Where(t => t.IsEnum)
            .ToList();

        if (enumTypes.Count == 0)
        {
            return;
        }

        sb.AppendLine("## Enums");
        sb.AppendLine();

        foreach (var type in enumTypes)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"### {type.Name} ({type.Namespace})");

            foreach (var name in Enum.GetNames(type))
            {
                var value = Convert.ToInt32(Enum.Parse(type, name), CultureInfo.InvariantCulture);
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {name} = {value}");
            }

            sb.AppendLine();
        }
    }

    private static void WriteServiceInterfaces(StringBuilder sb, List<Type> types)
    {
        var interfaces = types
            .Where(t => t.IsInterface)
            .ToList();

        if (interfaces.Count == 0)
        {
            return;
        }

        sb.AppendLine("## Interfaces");
        sb.AppendLine();

        foreach (var type in interfaces)
        {
            var displayName = type.IsGenericType
                ? FormatTypeName(type)
                : type.Name;

            sb.AppendLine(CultureInfo.InvariantCulture, $"### {displayName} ({type.Namespace})");

            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList();

            foreach (var prop in properties)
            {
                var accessors = new List<string>();
                if (prop.GetMethod != null)
                {
                    accessors.Add("get");
                }

                if (prop.SetMethod != null)
                {
                    accessors.Add("set");
                }

                var accessorStr = accessors.Count > 0 ? $" {{ {string.Join("; ", accessors)}; }}" : "";
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {prop.Name} : {FormatTypeName(prop.PropertyType)}{accessorStr}");
            }

            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => !m.IsSpecialName) // Exclude property getters/setters
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ThenBy(m => m.GetParameters().Length)
                .ToList();

            foreach (var method in methods)
            {
                var paramList = string.Join(", ", method.GetParameters()
                    .Select(p => $"{FormatTypeName(p.ParameterType)} {p.Name}"));
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {method.Name}({paramList}) : {FormatTypeName(method.ReturnType)}");
            }

            sb.AppendLine();
        }
    }

    /// <summary>
    /// Formats a type name into a readable string representation.
    /// Handles generics, nullables, and nested generic types.
    /// </summary>
    public static string FormatTypeName(Type type)
    {
        // Handle nullable value types: Nullable<bool> -> Boolean?
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying != null)
        {
            return FormatTypeName(underlying) + "?";
        }

        // Handle generic types: EventCallback<MouseEventArgs>, Dictionary<String, Object>, etc.
        if (type.IsGenericType)
        {
            var name = type.Name.Split('`')[0];
            var args = string.Join(", ", type.GetGenericArguments().Select(FormatTypeName));
            return $"{name}<{args}>";
        }

        // Handle arrays
        if (type.IsArray)
        {
            var elementType = type.GetElementType()!;
            return FormatTypeName(elementType) + "[]";
        }

        // Handle by-ref types (out/ref parameters)
        if (type.IsByRef)
        {
            var elementType = type.GetElementType()!;
            return FormatTypeName(elementType);
        }

        // Use the CLR type name (String, Boolean, Int32, etc.)
        return type.Name;
    }
}
